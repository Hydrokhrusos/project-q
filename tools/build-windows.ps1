$ErrorActionPreference = "Stop"

$Root = Resolve-Path (Join-Path $PSScriptRoot "..")
$Game = Join-Path $Root "game"
$Tools = Join-Path $Root ".tools"
$Downloads = Join-Path $Tools "downloads"
$Build = Join-Path $Root "build"
$DotnetDir = Join-Path $Tools "dotnet"
$GodotDir = Join-Path $Tools "godot"
$WebRtcZip = Join-Path $Downloads "godot-extension-webrtc.zip"
$GodotZip = Join-Path $Downloads "Godot_v4.6.2-stable_mono_win64.zip"
$TemplatesTpz = Join-Path $Downloads "Godot_v4.6.2-stable_mono_export_templates.tpz"
$DotnetInstall = Join-Path $Downloads "dotnet-install.ps1"

New-Item -ItemType Directory -Force -Path $Downloads, $Build, $DotnetDir, $GodotDir | Out-Null

function Download-File($Uri, $OutFile) {
    if (Test-Path $OutFile) {
        Write-Host "Using cached $OutFile"
        return
    }
    Write-Host "Downloading $Uri"
    Invoke-WebRequest -Uri $Uri -OutFile $OutFile
}

Download-File "https://dot.net/v1/dotnet-install.ps1" $DotnetInstall
& powershell -NoProfile -ExecutionPolicy Bypass -File $DotnetInstall -Channel 8.0 -InstallDir $DotnetDir -NoPath

$env:DOTNET_ROOT = $DotnetDir
$env:PATH = "$DotnetDir;$env:PATH"
$env:NUGET_PACKAGES = Join-Path $Tools "nuget"
$env:DOTNET_CLI_HOME = Join-Path $Tools "dotnet-home"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
New-Item -ItemType Directory -Force -Path $env:DOTNET_CLI_HOME | Out-Null

Download-File "https://github.com/godotengine/godot-builds/releases/download/4.6.2-stable/Godot_v4.6.2-stable_mono_win64.zip" $GodotZip
if (-not (Get-ChildItem -Path $GodotDir -Recurse -Filter "Godot_v4.6.2-stable_mono_win64.exe" -ErrorAction SilentlyContinue | Select-Object -First 1)) {
    Write-Host "Extracting Godot"
    Expand-Archive -Path $GodotZip -DestinationPath $GodotDir -Force
}
$GodotExe = (Get-ChildItem -Path $GodotDir -Recurse -Filter "Godot_v4.6.2-stable_mono_win64.exe" | Select-Object -First 1).FullName
if (-not $GodotExe) {
    throw "Godot executable was not found after extraction."
}

Download-File "https://github.com/godotengine/webrtc-native/releases/download/1.1.0-stable/godot-extension-webrtc.zip" $WebRtcZip
Write-Host "Installing WebRTC native extension into game project"
Expand-Archive -Path $WebRtcZip -DestinationPath $Game -Force

Download-File "https://github.com/godotengine/godot-builds/releases/download/4.6.2-stable/Godot_v4.6.2-stable_mono_export_templates.tpz" $TemplatesTpz
$TemplateDir = Join-Path $env:APPDATA "Godot\export_templates\4.6.2.stable.mono"
if (-not (Test-Path (Join-Path $TemplateDir "windows_release_x86_64.exe"))) {
    $TempTemplates = Join-Path $Tools "templates-extract"
    if (Test-Path $TempTemplates) {
        Remove-Item -LiteralPath $TempTemplates -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $TempTemplates | Out-Null
    $TemplatesZip = Join-Path $Downloads "Godot_v4.6.2-stable_mono_export_templates.zip"
    Copy-Item -LiteralPath $TemplatesTpz -Destination $TemplatesZip -Force
    Write-Host "Extracting export templates"
    Expand-Archive -Path $TemplatesZip -DestinationPath $TempTemplates -Force
    New-Item -ItemType Directory -Force -Path $TemplateDir | Out-Null
    Copy-Item -Path (Join-Path $TempTemplates "templates\*") -Destination $TemplateDir -Recurse -Force
}

Write-Host "Tool versions"
& (Join-Path $DotnetDir "dotnet.exe") --version
& $GodotExe --version

Write-Host "Building C# project"
Push-Location $Game
try {
    if (-not (Test-Path (Join-Path $Game "ProjectQ.sln"))) {
        & (Join-Path $DotnetDir "dotnet.exe") new sln -n ProjectQ --force
        & (Join-Path $DotnetDir "dotnet.exe") sln ProjectQ.sln add ProjectQ.csproj
    }
    & (Join-Path $DotnetDir "dotnet.exe") restore "ProjectQ.csproj"
    & (Join-Path $DotnetDir "dotnet.exe") build "ProjectQ.csproj" -c Debug --no-restore
}
finally {
    Pop-Location
}

Write-Host "Exporting Windows build"
$ExportPath = Join-Path $Build "ProjectQ.exe"
& $GodotExe --headless --path $Game --export-debug "Windows Desktop" $ExportPath

Write-Host "Build complete: $ExportPath"
