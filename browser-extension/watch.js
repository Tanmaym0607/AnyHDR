// Injected into the current page only on the user's explicit toolbar action.
(()=>{
  if(location.hostname==="www.youtube.com")return;
  if(globalThis.anyHdrTab){globalThis.anyHdrTab();return;}
  let skip=false,wasPlaying=false;
  const lifetime=new AbortController();
  const report=async()=>{
    if(lifetime.signal.aborted)return;
    const video=[...document.querySelectorAll("video")].find(v=>v.videoWidth&&v.videoHeight&&!v.paused&&!v.ended&&v.readyState>=2);
    if(!video&&!wasPlaying)return;
    wasPlaying=!!video;
    let transfer="unknown";
    if(video&&!video.mediaKeys){
      try{
        const frame=new VideoFrame(video);
        try{
          const t=frame.colorSpace.transfer;
          if(t==="pq"||t==="hlg")transfer=t;
          else if(["bt709","iec61966-2-1","smpte170m"].includes(t))transfer="sdr";
        }finally{frame.close();}
      }catch{} // Cross-origin and protected surfaces may have no readable transfer.
    }
    try{
      await chrome.runtime.sendMessage({type:"tabVideo",skip,playing:!!video,visible:!document.hidden,
        fullscreen:!!document.fullscreenElement,transfer});
    }catch(error){
      if(!/context invalidated/i.test(error.message)&&chrome.runtime?.id)return;
      lifetime.abort();
      clearInterval(heartbeat);
      delete globalThis.anyHdrTab;
    }
  };
  globalThis.anyHdrTab=report;
  chrome.runtime.onMessage.addListener((m,_,reply)=>{
    if(m.type==="skip"){skip=!skip;report();reply({skip});}
  });
  for(const event of ["playing","pause","ended","emptied","visibilitychange","fullscreenchange"])
    document.addEventListener(event,report,{capture:true,signal:lifetime.signal});
  const heartbeat=setInterval(()=>{if(wasPlaying)report();},20000);
  report();
})();
