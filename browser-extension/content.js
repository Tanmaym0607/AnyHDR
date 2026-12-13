(()=>{
if(globalThis.anyHdrReport){
  globalThis.anyHdrReport();
  return;
}
// Opaque per-tab token survives one reload. No video identifier goes to the host.
function probeToken(){
  try{
    const id=new URL(location.href).searchParams.get("v");
    if(location.pathname!=="/watch"||!id||document.querySelector(".ad-showing"))return;
    const key="anyhdr-probe-"+id;
    let token=sessionStorage.getItem(key);
    if(!token){
      token=Array.from(crypto.getRandomValues(new Uint8Array(16)),b=>b.toString(16).padStart(2,"0")).join("");
      sessionStorage.setItem(key,token);
    }
    if(/^[0-9a-f]{32}$/.test(token))return token;
  }catch{}
}
const recoveryKey="lumaforge-recovery";
function restorePlayback() {
  let saved;
  try {saved=JSON.parse(sessionStorage.getItem(recoveryKey)||"null");}catch{return;}
  if(!saved)return;
  if(saved.url!==location.href||Date.now()-saved.at>120000){sessionStorage.removeItem(recoveryKey);return;}
  const video=document.querySelector("video");
  if(!video||video.readyState<1)return;
  sessionStorage.removeItem(recoveryKey);
  video.currentTime=saved.time;video.volume=saved.volume;video.muted=saved.muted;
  if(saved.paused)video.pause();else video.play().catch(()=>{});
}
const lifetime=new AbortController();
const listenerOptions={capture:true,signal:lifetime.signal};
document.addEventListener("loadedmetadata",restorePlayback,listenerOptions);
restorePlayback();
chrome.runtime.onMessage.addListener((message,sender,reply)=>{
  const probe=message.type==="probeHdr";
  if(!probe&&message.type!=="recover"&&message.type!=="refreshNative")return;
  if(probe||message.type==="refreshNative"){
    const url=new URL(location.href);
    const id=url.searchParams.get("v")||/^\/(?:shorts|live)\/([^/]+)/.exec(url.pathname)?.[1];
    if(skip||!id||message.key!==id||(probe?(!message.token||probeToken()!==message.token):!nativeAvailable())||sessionStorage.getItem("anyhdr-refreshed-"+id))return;
    const current=document.querySelector("video");
    if(!current||current.paused||current.ended||document.querySelector(".ad-showing")||current.readyState<2||current.mediaKeys||!Number.isFinite(current.duration))return;
    if(!probe)try{const frame=new VideoFrame(current);try{if(!["bt709","iec61966-2-1","smpte170m"].includes(frame.colorSpace.transfer))return;}finally{frame.close();}}catch{return;}
    sessionStorage.setItem("anyhdr-refreshed-"+id,"1");
  }
  const video=document.querySelector("video");
  if(!video){reply({ok:false,message:"No video found"});return;}
  sessionStorage.setItem(recoveryKey,JSON.stringify({url:location.href,time:video.currentTime,volume:video.volume,muted:video.muted,paused:video.paused,at:Date.now()}));
  reply({ok:true});location.reload();
});
// Expose only coarse state. VideoFrame color metadata may be unavailable on protected media.
let skip=false;
document.addEventListener("yt-navigate-start",()=>{skip=false;},listenerOptions);
chrome.runtime.onMessage.addListener((m,s,reply)=>{
  if(m.type==="skip"){skip=!skip;reportVideo();reply({skip});}
  if(m.type==="detectVideo"){reportVideo().then(reply,()=>reply(null));return true;}
});
function nativeAvailable(){
  if(!document.documentElement||!/^\/(watch|shorts\/|live\/)/.test(location.pathname))return false;
  const marker=document.createElement("span");
  marker.hidden=true;
  document.documentElement.append(marker);
  try{marker.dispatchEvent(new Event("lumaforge-formats",{bubbles:true}));return marker.dataset.hdr==="available";}
  finally{marker.remove();}
}
let retry,heartbeat;
function stopReporting(){
  delete globalThis.anyHdrReport;
  lifetime.abort();
  clearInterval(heartbeat);
  clearTimeout(retry);
}
async function reportVideo() {
  if(lifetime.signal.aborted)return null;
  try{
    if(!chrome.runtime?.id){stopReporting();return null;}
    return await collectVideo();
  }catch(error){
    // Reloading an unpacked extension can invalidate a tab before sendMessage returns a promise.
    if(/context invalidated/i.test(error.message))stopReporting();
    return null;
  }
}
function collectVideo() {
  const url=new URL(location.href);
  const key=url.pathname==="/watch"?url.searchParams.get("v"):/^\/(?:shorts|live)\/([^/]+)/.exec(url.pathname)?.[1];
  if(!key)return Promise.resolve(null);
  const hasPicture=v=>v?.videoWidth>0&&v.videoHeight>0;
  const main=document.querySelector("#movie_player video.html5-main-video");
  const v=hasPicture(main)&&!main.paused&&!main.ended?main:[...document.querySelectorAll("video")].filter(hasPicture)
    .sort((a,b)=>Number(a.paused||a.ended)-Number(b.paused||b.ended))[0];
  let transfer="unknown";
  if(v && v.readyState>=2 && !v.mediaKeys && typeof VideoFrame!=="undefined") {
    try {
      const frame=new VideoFrame(v);
      try {const t=frame.colorSpace.transfer;
        if(t==="pq"||t==="hlg")transfer=t;
        else if(["bt709","iec61966-2-1","smpte170m"].includes(t))transfer="sdr";
      } finally {frame.close();}
    } catch {}
  }
  return chrome.runtime.sendMessage({type:"video",key,probeId:probeToken(),skip,nativeHdrAvailable:nativeAvailable(),playing:!!v&&!v.paused&&!v.ended&&v.readyState>=1,paused:!!v&&v.paused&&!v.ended&&v.currentTime>0,visible:!document.hidden,fullscreen:!!document.fullscreenElement,transfer});
}
function onVideoEvent(e){
  reportVideo();
  if(!lifetime.signal.aborted&&(e.type==="playing"||e.type==="yt-navigate-finish")){
    clearTimeout(retry);retry=setTimeout(reportVideo,1100);
  }
}
for(const event of ["play","loadedmetadata","playing","pause","ended","emptied","loadeddata","visibilitychange","fullscreenchange","yt-navigate-finish"])document.addEventListener(event,onVideoEvent,listenerOptions);
window.addEventListener("pageshow",reportVideo,listenerOptions);
heartbeat=setInterval(reportVideo,20000);
globalThis.anyHdrReport=reportVideo;
reportVideo();
})();
