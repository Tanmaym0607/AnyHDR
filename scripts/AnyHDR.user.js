// ==UserScript==
// @name         AnyHDR playback marker
// @version      1.1
// @match        https://*/*
// @noframes
// @grant        none
// ==/UserScript==
(()=>{
  const prefix=/^\[AnyHDR:(?:pq|hlg|video|available):\d+\] /;
  function youtubeHdrAvailable(){
    if(location.hostname!=="www.youtube.com")return false;
    try{
      const player=document.getElementById("movie_player");
      const id=new URL(location.href).searchParams.get("v")||/^\/(?:shorts|live)\/([^/]+)/.exec(location.pathname)?.[1];
      if(!id||!player||player.classList.contains("ad-showing"))return false;
      const info=player.getPlayerResponse?.()||window.ytInitialPlayerResponse;
      if(info?.videoDetails?.videoId!==id)return false;
      return info.streamingData?.adaptiveFormats?.some(f=>
        ["COLOR_TRANSFER_CHAR_SMPTEST2084","COLOR_TRANSFER_CHAR_ARIB_STD_B67"].includes(f.colorInfo?.transferCharacteristics)||
        /\bHDR\b/i.test(f.qualityLabel||""))===true;
    }catch{return false;}
  }
  let timer;
  function update(){
    clearTimeout(timer);
    let tag="";
    const video=!document.hidden&&[...document.querySelectorAll("video")].find(v=>v.videoWidth&&v.videoHeight&&v.readyState>=2&&!v.paused&&!v.ended);
    if(video){
      let type="video";
      if(!video.mediaKeys)try{
        const frame=new VideoFrame(video);
        try{if(["pq","hlg"].includes(frame.colorSpace.transfer))type=frame.colorSpace.transfer;}
        finally{frame.close();}
      }catch{}
      if(type==="video"&&youtubeHdrAvailable())type="available";
      tag="[AnyHDR:"+type+":"+Math.floor(Date.now()/1000)+"] ";
      timer=setTimeout(update,5000);
    }
    const next=tag+document.title.replace(prefix,"");
    if(next!==document.title)document.title=next;
  }
  for(const name of ["playing","pause","ended","emptied","visibilitychange"])document.addEventListener(name,update,true);
  update();
})();
