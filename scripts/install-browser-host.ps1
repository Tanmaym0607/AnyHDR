param([ValidatePattern('^[a-p]{32}$')][string]$ExtensionId='nkhanmaligjpihoflagacomnfcpnodlh',[string]$Executable=(Join-Path (Split-Path $PSScriptRoot) 'artifacts/AnyHDR/BrowserHost/LumaForge.BrowserHost.exe'),[switch]$Uninstall,[switch]$BraveOnly,[switch]$Firefox,[ValidatePattern('^[a-zA-Z0-9 _.-]+(\\[a-zA-Z0-9 _.-]+)*$')][string]$ChromiumVendor)
$ErrorActionPreference='Stop'
$keys=@('HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.lumaforge.hdr','HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.lumaforge.hdr','HKCU:\Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\com.lumaforge.hdr')
if($BraveOnly){
    # Brave on Windows may use the shared Chrome host lookup.
    Write-Warning 'Brave requires the shared Chrome registration on some builds. Both host keys will be used.'
    $keys=@($keys[0],$keys[-1])
}
if($ChromiumVendor){$keys=@("HKCU:\Software\$ChromiumVendor\NativeMessagingHosts\com.lumaforge.hdr")}
if($Firefox){$keys=@('HKCU:\Software\Mozilla\NativeMessagingHosts\com.lumaforge.hdr')}
if($Uninstall){foreach($key in $keys){if(Test-Path -LiteralPath $key){Remove-Item -LiteralPath $key}};return}
$resolved=(Resolve-Path -LiteralPath $Executable).Path
$manifest=Join-Path (Split-Path $resolved) 'com.lumaforge.hdr.json'
$config=@{name='com.lumaforge.hdr';description='AnyHDR local HDR companion';path=$resolved;type='stdio';allowed_origins=@("chrome-extension://$ExtensionId/")}
if($Firefox){
    $manifest=Join-Path (Split-Path $resolved) "com.lumaforge.hdr.firefox.json"
    $config.Remove("allowed_origins")
    $config.allowed_extensions=@("anyhdr@anyhdr.local")
}
$config | ConvertTo-Json | Set-Content -LiteralPath $manifest -Encoding utf8NoBOM
foreach($key in $keys){New-Item -Path $key -Force | Out-Null;Set-Item -LiteralPath $key -Value $manifest}
Write-Output 'Native host registered for the specified extension only. Restart the extension and open AnyHDR.'
