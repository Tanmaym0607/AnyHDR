// Local, mocked MV3 browser. No network, game or display required.
const fs=require("node:fs"), vm=require("node:vm"), assert=require("node:assert/strict");
const script=file=>fs.readFileSync(require("node:path").join(__dirname,"../browser-extension",file),"utf8");
const event=()=>({addListener(fn){this.fire=fn;}});
const sent=[],port={postMessage(m){sent.push(m);},onDisconnect:event(),onMessage:event()};
const chrome={runtime:{onMessage:event(),onStartup:event(),onInstalled:event(),connectNative:()=>port},
 tabs:{query:async()=>[],onRemoved:event(),onUpdated:event()},alarms:{onAlarm:event(),create(){}},
 webNavigation:{onHistoryStateUpdated:event(),onBeforeNavigate:event()}};
const turn=()=>new Promise(resolve=>setImmediate(resolve));
(async()=>{
  vm.runInNewContext(script("background.js"),{chrome,URL});
  await turn();
  const sender={tab:{id:22},frameId:0,url:"https://example.com/stream"};
  const media={videoWidth:1920,videoHeight:1080,readyState:3,paused:false,ended:false};
  const listeners={};
  const mock={runtime:{onMessage:event(),sendMessage:async message=>chrome.runtime.onMessage.fire(message,sender,()=>{})}};
  const doc={querySelectorAll:()=>[media],addEventListener:(key,fn)=>listeners[key]=fn};
  class VideoFrame{colorSpace={transfer:"pq"};close(){}}
  vm.runInNewContext(script("watch.js"),{chrome:mock,location:new URL(sender.url),document:doc,VideoFrame,AbortController,setInterval(){}});
  await turn();
  let posted=sent.at(-1);
  assert.equal(posted.site,"video");assert.equal(posted.items[0].transfer,"pq");assert.equal(posted.items[0].playing,true);
  assert(!JSON.stringify(posted).includes("example.com"));
  media.paused=true;listeners.pause();await turn();assert.equal(sent.at(-1).items.length,0);
  media.paused=false;media.videoWidth=0;listeners.playing();await turn();assert.equal(sent.at(-1).items.length,0);
  chrome.tabs.onUpdated.fire(22,{status:"loading"});await turn();assert.equal(sent.at(-1).items.length,0);
  const url="https://www.youtube.com/watch?v=sample";
  chrome.tabs.query=async()=>[{id:22,url}];
  const injected=[];
  chrome.tabs.sendMessage=async()=>{throw new Error("Missing listener");};
  chrome.scripting={executeScript:async options=>injected.push(options.files[0])};
  await chrome.runtime.onInstalled.fire();
  assert.deepEqual(injected,["formats.js","content.js"]);
  const searchUrl="https://www.youtube.com/results?search_query=hdr";
  chrome.webNavigation.onHistoryStateUpdated.fire({frameId:0,tabId:22,url});
  // In-page navigation can leave the sender document URL at the search page.
  const youtubeSender={tab:{id:22,url},frameId:0,url:searchUrl};
  chrome.runtime.onMessage.fire({type:"video",key:"sample",nativeHdrAvailable:true,transfer:"sdr",playing:true},youtubeSender,()=>{});
  await turn();assert.equal(sent.at(-1).items[0].nativeHdrAvailable,true);assert.equal(sent.at(-1).site,"youtube.com");
  const token="a".repeat(32);
  chrome.runtime.onMessage.fire({type:"video",key:"sample",probeId:token,transfer:"unknown",playing:true},youtubeSender,()=>{});
  await turn();assert.equal(sent.at(-1).items[0].probeId,token);
  chrome.runtime.onMessage.fire({type:"video",key:"old-video",transfer:"pq",playing:true},youtubeSender,()=>{});
  await turn();assert.equal(sent.at(-1).items[0].probeId,token);
  const commands=[];
  chrome.tabs.sendMessage=async(id,m)=>commands.push([id,m.type,m.token]);
  chrome.action={setBadgeText(){}};
  chrome.storage={session:{set(){}}};
  await port.onMessage.fire({ProbeTokens:[token,"stale"]});
  assert.deepEqual(commands,[[22,"probeHdr",token]]);
  let handler;
  class HTMLElement{setAttribute(k,v){this[k]=v;}}
  let id="sample",quality="1080p HDR",transfer;
  const player={getVideoData:()=>({video_id:id}),getAvailableQualityData:()=>[{qualityLabel:quality}],
    getPlayerResponse:()=>({videoDetails:{videoId:id},streamingData:{adaptiveFormats:[{colorInfo:{transferCharacteristics:transfer}}]}})};
  vm.runInNewContext(script("formats.js"),{window:{},location:{href:url},HTMLElement,URL,
    document:{getElementById:()=>player,addEventListener:(key,fn)=>handler=fn}});
  function available(){const target=new HTMLElement();handler({target});return target["data-hdr"]==="available";}
  assert(available());id="previous";assert(!available());id="sample";quality="4K";assert(!available());
  for(transfer of ["COLOR_TRANSFER_CHAR_SMPTEST2084","COLOR_TRANSFER_CHAR_ARIB_STD_B67"])assert(available());
  transfer="COLOR_TRANSFER_CHAR_BT709";assert(!available());
  chrome.tabs.query=async()=>[];chrome.tabs.onRemoved.fire(22);await turn();
  assert.equal(sent.at(-1).tabs,0);
  for(const asyncFailure of [false,true]){
    let attempts=0,stopped=false,tick;
    const runtime={id:"test",onMessage:event(),sendMessage(){
      attempts++;
      const error=new Error("Extension context invalidated.");
      if(asyncFailure)return Promise.reject(error);
      throw error;
    }};
    vm.runInNewContext(script("content.js"),{chrome:{runtime},URL,location:new URL(url),
      AbortController,window:{addEventListener(){}},document:{...doc,querySelector:()=>null},
      setInterval(fn){tick=fn;return 1;},clearInterval(){stopped=true;},clearTimeout});
    await turn();
    assert(stopped);
    await tick();
    assert.equal(attempts,1);
  }
  console.log("PASS companion messages, no site URL, PQ, pause, audio exclusion, navigation, YouTube and close");
})().catch(e=>{console.error(e);process.exitCode=1;});
