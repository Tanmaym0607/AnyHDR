let port;
function videoKey(url) {
  try {
    const page=new URL(url);
    if (page.origin!=="https://www.youtube.com") return null;
    if (page.pathname==="/watch") return page.searchParams.get("v");
    return /^\/(?:shorts|live)\/([^/]+)/.exec(page.pathname)?.[1] ?? null;
  } catch {return null;}
}
function connect() {
  if (port) return port;
  port = chrome.runtime.connectNative("com.lumaforge.hdr");
  port.onMessage.addListener(async reply => {
    for(const token of reply.ProbeTokens||[]){
      for(const [id,state] of videos)if(state.probeId===token&&state.playing&&!state.skip)
        chrome.tabs.sendMessage(id,{type:"probeHdr",key:state.key,token}).catch(()=>{});
    }
    for(const id of reply.RefreshTabs||[]){
      const state=videos.get(id);
      if(state?.nativeHdrAvailable&&state.transfer==="sdr"&&!state.skip)
        chrome.tabs.sendMessage(id,{type:"refreshNative",key:state.key}).catch(()=>{});
    }
    await (chrome.storage.session||chrome.storage.local).set({status:reply});
    (chrome.action||chrome.browserAction).setBadgeText({text:reply.HdrActive ? "HDR" : ""});
  });
  port.onDisconnect.addListener(() => {
    const error=chrome.runtime.lastError;
    const message=error?.message||"Disconnected";
    port=undefined;
    (chrome.storage.session||chrome.storage.local).set({status:{HdrActive:false,StreamStatus:"Unknown",Message:/host not found/i.test(message)?message+" In AnyHDR → Video, select your browser, click Install extension and reload the companion.":message}});
    (chrome.action||chrome.browserAction).setBadgeText({text:""});
  });
  return port;
}
const videos=new Map();
const extra=new Map();
const navigating=new Map();
let signalVersion=0;
async function signal() {
  const version=++signalVersion;
  const tabs=await chrome.tabs.query({url:"https://www.youtube.com/*"});
  if(version!==signalVersion)return;
  const pages=new Map(tabs.map(tab=>[tab.id,videoKey(tab.url)]).filter(([,key])=>key));
  const now=Date.now();
  for(const [id,pending] of navigating) {
    if(now>=pending.until||pages.get(id)===pending.key)navigating.delete(id);
    else if(pending.key)pages.set(id,pending.key);
    else pages.delete(id);
  }
  for(const [id,state] of videos) {
    if(pages.get(id)!==state.key)videos.delete(id);
    else if(state.skip)pages.delete(id);
    else if(now-state.at>65000)videos.delete(id);
  }
  for(const [id,v] of extra)if(now-v.at>65000)extra.delete(id);
  const selected=[...videos.values(),...extra.values()]
    .sort((a,b)=>Number(b.playing)-Number(a.playing)||Number(b.visible)-Number(a.visible)||b.at-a.at)
    .slice(0,12).map(({tab,playing,paused,visible,fullscreen,transfer,nativeHdrAvailable,skip,probeId})=>({tab,playing,paused,visible,fullscreen,transfer,nativeHdrAvailable,skip,probeId}));
  const count=Math.min(200,pages.size+extra.size);
  try {connect().postMessage({site:extra.size?"video":"youtube.com",tabs:count,items:selected});} catch {}
}
const youtubeNavigation={url:[{hostEquals:"www.youtube.com",schemes:["https"]}]};
function prepare(tab,key) {
  if(videos.get(tab)?.key!==key)videos.delete(tab);
  navigating.set(tab,{key,until:Date.now()+10000});
  signal();
}
chrome.webNavigation.onBeforeNavigate.addListener(d=>{
  if(d.frameId!==0)return;
  videos.delete(d.tabId);
  prepare(d.tabId,videoKey(d.url));
},youtubeNavigation);
chrome.webNavigation.onHistoryStateUpdated.addListener(d=>{
  if(d.frameId===0)prepare(d.tabId,videoKey(d.url));
},youtubeNavigation);
chrome.tabs.onRemoved.addListener(id=>{extra.delete(id);navigating.delete(id);videos.delete(id);signal();});
chrome.tabs.onUpdated.addListener((id,change)=>{
  if(change.url&&!videoKey(change.url)){navigating.delete(id);videos.delete(id);}
  if(change.status==="loading"&&extra.delete(id))signal();
  else if(change.url||change.status==="complete")signal();
});
// Existing tabs can outlive the extension context. Reattach without reloading the video.
async function reconnectYouTube(){
  const tabs=await chrome.tabs.query({url:"https://www.youtube.com/*"});
  await Promise.allSettled(tabs.filter(tab=>!tab.discarded).map(async tab=>{
    const target={tabId:tab.id};
    try{
      await chrome.tabs.sendMessage(tab.id,{type:"detectVideo"},{frameId:0});
    }catch{
      if(chrome.scripting){
        await chrome.scripting.executeScript({target,world:"MAIN",files:["formats.js"]}).catch(()=>{});
        await chrome.scripting.executeScript({target,files:["content.js"]});
      }else await chrome.tabs.executeScript(tab.id,{file:"content.js"});
    }
  }));
  await signal();
}
chrome.runtime.onStartup.addListener(reconnectYouTube);
chrome.runtime.onInstalled.addListener(()=>{chrome.alarms.create("heartbeat",{periodInMinutes:.5});return reconnectYouTube();});
chrome.alarms.onAlarm.addListener(a=>{if(a.name==="heartbeat")signal();});
chrome.runtime.onMessage.addListener((message,sender,reply)=>{
  if(message.type==="tabVideo"&&sender.tab&&sender.frameId===0&&/^https?:/.test(sender.url)){
    const tab=sender.tab.id;
    if(!message.playing){
      extra.delete(tab);
      signal();
      reply({accepted:true});
      return;
    }
    extra.set(tab,{tab,at:Date.now(),nativeHdrAvailable:false,skip:!!message.skip,playing:!!message.playing,
      paused:false,visible:!!message.visible,fullscreen:!!message.fullscreen,transfer:message.transfer});
    signal();reply({accepted:true});return;
  }
  if(message.type!=="video"||!sender.tab||sender.frameId!==0||!sender.url?.startsWith("https://www.youtube.com/"))return;
  const id=sender.tab.id;
  // The sender document can predate YouTube's in-page navigation. Match the
  // content report against the browser's current navigation, not that document URL.
  const key=message.key;
  const pending=navigating.get(id);
  const expected=videoKey(sender.tab.url)||pending?.key||videoKey(sender.url);
  if(key&&key===expected){
    videos.set(id,{tab:id,key,probeId:message.probeId,nativeHdrAvailable:message.nativeHdrAvailable===true,skip:message.skip===true,at:Date.now(),playing:message.playing,paused:message.paused,visible:message.visible,fullscreen:message.fullscreen,transfer:message.transfer});
    signal();
    reply({accepted:true,playing:!!message.playing});
  }
});
chrome.alarms.create("heartbeat",{periodInMinutes:.5});
reconnectYouTube().catch(()=>signal());
