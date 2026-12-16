param(
    [string]$Reference='.build/renodx-ref',
    [string]$Sdk='.build/reshade-sdk',
    [string]$Dxc='.build/dxc/bin/x64/dxc.exe',
    [string]$Compiler='.build/llvm/llvm-mingw-20261215-ucrt-x86_64/bin/clang++.exe',
    [switch]$ShadersOnly
)
# Build only. This script never installs into a game or changes ReShade settings.
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    if((git -C $Reference rev-parse HEAD) -ne 'bfdb52d3c75a943690ab8eb9e6716bc2ed509492') {throw 'Unexpected Cyberpunk reference revision'}
    if((git -C $Sdk rev-parse HEAD) -ne '18deaa52de0c425a78b329e9cb3c497281cd00ec') {throw 'Expected ReShade 6.8.0 SDK'}
    $out='.build/advanced'
    $source='src/AnyHDR.Cyberpunk'
    $game=Join-Path $Reference 'src/games/cp2077'
    New-Item -ItemType Directory -Force $out | Out-Null
    # Adapt the pinned MIT game LUT interface, exposure and scene grading in the
    # build tree. No extra root constants, no dependency on RenoDX at runtime.
    $header=Get-Content -Raw -LiteralPath "$game/cp2077.h"
    $header=$header.Replace('../../shaders/renodx.hlsl','renodx.hlsl')
    $header=$header -replace '(?s)cbuffer injectedBuffer.*?;\s*\}',@'
static const ShaderInjectData injectedData = {
  3, PEAK, WHITE, 0,0,0,0, 1,1,1,1,0, 0,0,0,0, 1,1,1,1,1,1,1,0,0,1, 1
};
'@
    if($header.Contains('cbuffer injectedBuffer')){throw 'Unexpected shader parameter layout'}
    Set-Content "$out/cp2077.h" $header -Encoding utf8NoBOM
    Copy-Item -LiteralPath "$game/aces_cdpr.hlsl","$game/injectedBuffer.hlsl","$source/Scene.hlsl" -Destination $out -Force
    $base=Get-Content -Raw -LiteralPath "$game/tonemapper.hlsl"
    $index=$base.IndexOf('    float minNits = cb6[27u].x;', $base.IndexOf('float4 tonemap('))
    if($index -lt 0){throw 'Unexpected scene transform'}
    $base='#include "Scene.hlsl"'+[Environment]::NewLine+$base.Substring(0,$index)+@'
    float3 scene = max(0, outputRGB * exposure);
    if(!all(isfinite(scene))) scene = 0;
    float limit = clamp(cb6[27u].y, WHITE, PEAK);
    float3 mapped = SceneMap(scene, WHITE, limit);
    if (asuint(cb6[42u]).y == 0u && _69.x != 0u)
      mapped = ApplyAfterToneMapLUTs(mapped);
    // Game's linear HDR path uses 100-nit units before the final output transform.
    float3 nits = max(0, mapped * WHITE);
    float high = max(nits.x,max(nits.y,nits.z));
    outputRGB = nits * (min(1, limit / max(high, .00001)) / 100);
  }
  return float4(outputRGB, 0);
}
'@
    Set-Content "$out/tonemapper.hlsl" $base -Encoding utf8NoBOM
    $table=@()
    foreach($variant in '71F27445','97CA5A85'){
        $entry=Get-ChildItem -Path "$game/*0x$variant.cs_6_0.hlsl"
        Copy-Item -LiteralPath $entry.FullName -Destination "$out/entry.hlsl" -Force
        foreach($white in 160,200){
            foreach($peak in 450,600,1000){
                $name="cs_${variant}_${white}_$peak"
                & $Dxc -T cs_6_0 -E main -O3 -Qstrip_debug -I "$Reference/src/shaders" -D "WHITE=$white.0" -D "PEAK=$peak.0" "$out/entry.hlsl" -Fo "$out/$name.dxil" -Fh "$out/$name.h" -Vn $name
                if($LASTEXITCODE){throw "DXC failed for $name"}
                $table+="#include ""$name.h"""
            }
        }
    }
    foreach($variant in '71F27445','97CA5A85'){
        $table+="constexpr Shader lut_$variant[] = {"
        foreach($white in 160,200){foreach($peak in 450,600,1000){
            $name="cs_${variant}_${white}_$peak"
            $table+="{ $name, sizeof($name) },"
        }}
        $table+='};'
    }
    Set-Content "$out/shaders.h" $table -Encoding utf8NoBOM
    if(!$ShadersOnly){
        & $Compiler -std=c++20 -O2 -shared -static -fms-extensions -Wno-ignored-attributes -I "$Sdk/include" -I $out "$source/Addon.cpp" -o "$out/AnyHDR.Cyberpunk.addon64" -lbcrypt
        if($LASTEXITCODE){throw 'Native add-on build failed'}
        $package='artifacts/AnyHDR-Cyberpunk'
        New-Item -ItemType Directory -Force $package | Out-Null
        Copy-Item -LiteralPath "$out/AnyHDR.Cyberpunk.addon64","licenses/RenoDX-MIT.txt","licenses/ReShade-BSD.txt","docs/CYBERPUNK.md" -Destination $package -Force
    }
} finally { Pop-Location }
