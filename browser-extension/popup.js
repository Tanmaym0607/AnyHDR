function showStatus(status){
  document.getElementById("status").textContent=status?.Message?`${status.Message} Transfer hint: ${status.StreamStatus}.`:"Open AnyHDR and install its native host.";
  document.getElementById("recover").disabled=!status?.HdrActive;
}
const storage=chrome.storage.session||chrome.storage.local;
storage.get("status").then(({status})=>showStatus(status));
chrome.storage.onChanged?.addListener(changes=>{
  if(changes.status)showStatus(changes.status.newValue);
});

if(chrome.scripting?.registerContentScripts){
  const button=document.createElement("button");
  const id="anyhdr-auto-video";
  const matches=["https://*/*","http://*/*"];
  const refresh=async()=>{
    const scripts=await chrome.scripting.getRegisteredContentScripts({ids:[id]});
    button.dataset.enabled=String(scripts.length>0);
    button.textContent=scripts.length?"Stop automatic detection on other sites":"Allow automatic detection on all sites";
  };
  button.style.marginTop="10px";
  button.onclick=async()=>{
    try{
      if(button.dataset.enabled==="true"){
        await chrome.scripting.unregisterContentScripts({ids:[id]});
        await chrome.permissions.remove({origins:matches});
      }else{
        if(!await chrome.permissions.request({origins:matches}))return;
        await chrome.scripting.registerContentScripts([{id,matches,excludeMatches:["*://www.youtube.com/*"],js:["watch.js"]}]);
      }
      await refresh();
      document.getElementById("status").textContent="Updated. Reload any already open video pages.";
    }catch(error){document.getElementById("status").textContent=error.message;}
  };
  refresh().then(()=>document.body.append(button));
}

document.getElementById("watch").addEventListener("click",async()=>{
  const status=document.getElementById("status");
  try{
    const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
    if(!/^https?:/.test(tab.url))throw new Error();
    if(new URL(tab.url).hostname==="www.youtube.com"){
      let result;
      try{result=await chrome.tabs.sendMessage(tab.id,{type:"detectVideo"},{frameId:0});}
      catch{
        status.textContent="AnyHDR can't reach this YouTube tab. Reload it once, then try again.";
        return;
      }
      status.textContent=result?.accepted
        ?result.playing?"Playback reported. Check Video in AnyHDR for HDR status.":"No active YouTube video. Start playback and try again."
        :"Open the video's watch page and try again once it finishes loading.";
      return;
    }
    if(chrome.scripting)await chrome.scripting.executeScript({target:{tabId:tab.id},files:["watch.js"]});
    else await chrome.tabs.executeScript(tab.id,{file:"watch.js"});
    status.textContent="Watching video on this page. Reload it to stop.";
  }catch{status.textContent="This page cannot report playback. Try a regular video page.";}
});
document.getElementById("recover").addEventListener("click",async()=>{
  const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  try {await chrome.tabs.sendMessage(tab.id,{type:"recover"});window.close();}catch{document.getElementById("status").textContent="Open a YouTube video first.";}
});
document.getElementById("skip").addEventListener("click",async()=>{
  const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
  try {const answer=await chrome.tabs.sendMessage(tab.id,{type:"skip"});document.getElementById("status").textContent=answer.skip?"Video request paused until navigation. Other HDR owners still apply.":"Video request restored.";}
  catch{document.getElementById("status").textContent="Open a YouTube video first.";}
});
