param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference='Stop'
$source=Join-Path (Split-Path $PSScriptRoot) 'browser-extension'
Copy-Item -LiteralPath $source -Destination (Join-Path $Destination 'browser-extension') -Recurse
Copy-Item -LiteralPath "$PSScriptRoot/AnyHDR.user.js" -Destination $Destination
# MV2 Chromium uses callbacks. Firefox provides the promise-based browser API.
$wrapper=@'
((chrome)=>{
'@
$end=@'
})(globalThis.browser || (()=>{
  const api=globalThis.chrome;
  const call=(obj,name)=>(...args)=>new Promise((resolve,reject)=>{
    obj[name](...args,value=>api.runtime.lastError?reject(new Error(api.runtime.lastError.message)):resolve(value));
  });
  const local=api.storage?.local;
  return {runtime:{onMessage:api.runtime.onMessage,onStartup:api.runtime.onStartup,onInstalled:api.runtime.onInstalled,
      get id(){return api.runtime.id;},get lastError(){return api.runtime.lastError;},connectNative:name=>api.runtime.connectNative(name),sendMessage:call(api.runtime,"sendMessage")},
    tabs:api.tabs&&{query:call(api.tabs,"query"),executeScript:call(api.tabs,"executeScript"),sendMessage:call(api.tabs,"sendMessage"),
      onRemoved:api.tabs.onRemoved,onUpdated:api.tabs.onUpdated},
    storage:local&&{local:{get:call(local,"get"),set:call(local,"set")}},
    browserAction:api.browserAction,alarms:api.alarms,webNavigation:api.webNavigation};
})());
'@
foreach($platform in 'mv2','firefox'){
    $dir=Join-Path $Destination "browser-extension-$platform"
    Copy-Item -LiteralPath $source -Destination $dir -Recurse
    $manifest=Get-Content "$dir/manifest.json" -Raw | ConvertFrom-Json -AsHashtable
    $manifest.manifest_version=2
    $manifest.browser_action=$manifest.action
    $manifest.Remove('action')
    $manifest.permissions=@($manifest.permissions|Where-Object {$_ -ne 'scripting'})+$manifest.host_permissions
    $manifest.Remove('host_permissions')
    $manifest.Remove('optional_host_permissions')
    $manifest.background=@{scripts=@('background.js');persistent=$false}
    $manifest.content_scripts=@($manifest.content_scripts[1])
    $manifest.web_accessible_resources=@('formats.js')
    if($platform -eq 'firefox'){
        $manifest.Remove('key')
        $manifest.browser_specific_settings=@{gecko=@{id='anyhdr@anyhdr.local';strict_min_version='115.0'}}
    }
    $manifest | ConvertTo-Json -Depth 12 | Set-Content "$dir/manifest.json" -Encoding utf8NoBOM
    foreach($file in 'background.js','popup.js','watch.js','content.js'){
        $body=Get-Content "$source/$file" -Raw
        if($file -eq 'content.js'){
            $body=@'
function loadFormats(){
  const script=document.createElement("script");
  script.src=globalThis.chrome.runtime.getURL("formats.js");
  script.onload=()=>{script.remove();reportVideo();};
  document.documentElement.append(script);
}
if(document.documentElement)loadFormats();else document.addEventListener("DOMContentLoaded",loadFormats,{once:true});
'@ + [Environment]::NewLine + $body
        }
        @($wrapper,$body,$end) | Set-Content "$dir/$file" -Encoding utf8NoBOM
    }
}
