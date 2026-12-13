// Read only colour metadata already exposed by the current player.
document.addEventListener("lumaforge-formats",event=>{
  const marker=event.target;
  if(!(marker instanceof HTMLElement))return;
  try{
    const url=new URL(location.href);
    const id=url.searchParams.get("v")||/^\/(?:shorts|live)\/([^/]+)/.exec(url.pathname)?.[1];
    if(!id)return;
    const player=document.getElementById("movie_player");
    if(player?.classList?.contains("ad-showing"))return;
    try{
      if(player?.getVideoData?.()?.video_id===id&&player.getAvailableQualityData?.()?.some(q=>
        /\bHDR\b/i.test(q.qualityLabel||q.label||"")||q.isHdr===true)){
        marker.setAttribute("data-hdr","available");return;
      }
    }catch{}
    const responses=[window.ytInitialPlayerResponse];
    try{responses.unshift(player?.getPlayerResponse?.());}catch{ /* initial metadata may still be valid */ }
    for(const response of responses){
      if(response?.videoDetails?.videoId!==id)continue;
      const {adaptiveFormats=[],formats:direct=[]}=response.streamingData||{};
      const formats=[...adaptiveFormats,...direct];
      if(Array.isArray(formats)&&formats.some(format=>
        /\bHDR\b/i.test(format?.qualityLabel||"")||["COLOR_TRANSFER_CHAR_SMPTEST2084","COLOR_TRANSFER_CHAR_ARIB_STD_B67"]
          .includes(format?.colorInfo?.transferCharacteristics))){
        marker.setAttribute("data-hdr","available");
        break;
      }
    }
  }catch{} // Undocumented player interfaces may be absent.
});
