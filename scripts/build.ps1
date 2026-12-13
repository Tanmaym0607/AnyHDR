param([switch]$Publish,[switch]$PackageOnly)
$ErrorActionPreference='Stop'
Push-Location (Split-Path $PSScriptRoot)
try {
    $env:DOTNET_CLI_HOME=Join-Path $PWD '.build/dotnet'
    $env:NUGET_PACKAGES=Join-Path $PWD '.build/packages'
    $env:MSBuildEnableWorkloadResolver='false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    New-Item -ItemType Directory -Force .build/temp | Out-Null
    $env:TEMP=Join-Path $PWD '.build/temp'
    $env:TMP=$env:TEMP
    if($Publish){
        foreach($project in @('src/LumaForge.App/LumaForge.App.csproj','src/LumaForge.BrowserHost/LumaForge.BrowserHost.csproj','tests/LumaForge.Tests/LumaForge.Tests.csproj')){
            dotnet restore $project --force
            if($LASTEXITCODE){throw "Restore failed: $project"}
        }
    }
    if(!$PackageOnly){
    dotnet build src/LumaForge.App/LumaForge.App.csproj -c Release -m:1 -nr:false
    if($LASTEXITCODE){throw 'Build failed'}
    dotnet build src/LumaForge.BrowserHost/LumaForge.BrowserHost.csproj -c Release -m:1 -nr:false
    if($LASTEXITCODE){throw 'Browser host build failed'}
    dotnet run --project tests/LumaForge.Tests -c Release
    if($LASTEXITCODE){throw 'Numerical/policy tests failed'}
    }
    if($Publish){
        $releaseRoot=[IO.Path]::GetFullPath((Join-Path $PWD 'artifacts'))
        $staging=Join-Path $releaseRoot ('staging-'+[Guid]::NewGuid().ToString('N'))
        dotnet publish src/LumaForge.App/LumaForge.App.csproj -c Release -r win-x64 --self-contained true -o $staging -m:1 -nr:false
        if($LASTEXITCODE){throw 'Publish failed'}
        dotnet publish src/LumaForge.BrowserHost/LumaForge.BrowserHost.csproj -c Release -r win-x64 --self-contained true -o (Join-Path $staging 'BrowserHost') -m:1 -nr:false
        if($LASTEXITCODE){throw 'Browser host publish failed'}
        & "$PSScriptRoot/package-companion.ps1" -Destination $staging
        # The self-contained host has a different System.Text.Json dependency graph.
        # Keep its runtime isolated; never publish both apps into the same directory.
        Copy-Item -LiteralPath LICENSE,THIRD_PARTY_NOTICES.md,TRADEMARK.md -Destination $staging
        if(!$PackageOnly){
            $smoke=Start-Process -FilePath (Join-Path $staging 'AnyHDR.exe') -ArgumentList '--smoke' -WindowStyle Hidden -PassThru -Wait
            if($smoke.ExitCode){throw "Published executable startup failed: $($smoke.ExitCode)"}
        }
        $destination=Join-Path $releaseRoot 'AnyHDR'
        $registeredHost=Join-Path $destination 'BrowserHost/com.lumaforge.hdr.json'
        if(Test-Path -LiteralPath $registeredHost){
            Copy-Item -LiteralPath $registeredHost -Destination (Join-Path $staging 'BrowserHost/com.lumaforge.hdr.json')
        }
        $firefox=Join-Path $destination 'BrowserHost/com.lumaforge.hdr.firefox.json'
        if(Test-Path -LiteralPath $firefox){Copy-Item -LiteralPath $firefox -Destination (Join-Path $staging 'BrowserHost')}
        $backup=Join-Path $releaseRoot ('previous-'+[Guid]::NewGuid().ToString('N'))
        # Check all absolute directory targets before moving a package tree. Keep the previous build recoverable.
        foreach($path in @($staging,$destination,$backup)){
            if(![IO.Path]::GetFullPath($path).StartsWith($releaseRoot+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){throw 'Package path escaped artifacts'}
        }
        # Move-Item may fall back to moving individual files when a native host locks the directory.
        # A same-volume directory rename must either succeed as a unit or leave the live tree intact.
        if(Test-Path -LiteralPath $destination){[IO.Directory]::Move($destination,$backup)}
        try { [IO.Directory]::Move($staging,$destination) }
        catch {
            if(!(Test-Path -LiteralPath $destination) -and (Test-Path -LiteralPath $backup)){
                [IO.Directory]::Move($backup,$destination)
            }
            throw
        }
        Write-Output 'Published AnyHDR.'
    }
} finally {Pop-Location}

