# Builds the setup for Windows out of the folder of the window that was tested before:
#   packaging/windows/build.ps1 preview <folder of the window> <folder for the setup>
# The form follows from the version, because the program itself keeps its settings apart as long as it is a preview (3.99).
# Inno Setup is loaded from its makers and checked, so this runs only on machines of GitHub that are thrown away afterwards.
param([Parameter(Mandatory)][ValidateSet('preview', 'real')][string]$Form, [Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Target)
$ErrorActionPreference = 'Stop'
if (-not $env:CI -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }

$inno = '6.7.4'
$checksum = 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c'

# 3.0.2 went out without its main program.
$App = (Resolve-Path $App).Path
foreach ($file in 'OnionHopV3.exe', 'OnionHopHelper.exe', 'vpn/sing-box.exe', 'tor/tor.exe', 'tor/pluggable_transports/lyrebird.exe', 'tor/geoip', 'licences/tor.txt', 'licences/lyrebird.txt', 'licences/sing-box.txt', 'licences/wintun.txt') {
    if (-not (Test-Path "$App/$file") -or (Get-Item "$App/$file").Length -eq 0) { throw "$file is missing." }
}
$version = [version](Get-Item "$App/OnionHopV3.exe").VersionInfo.FileVersion
if (($version.Major -lt 4) -ne ($Form -eq 'preview')) { throw "Version $version cannot be the $Form form." }
$version = $version.ToString(3)

$compiler = "$env:RUNNER_TEMP/inno-$inno/ISCC.exe"
if (-not (Test-Path $compiler)) {
    $file = "$env:RUNNER_TEMP/innosetup-$inno.exe"
    Invoke-WebRequest "https://github.com/jrsoftware/issrc/releases/download/is-$($inno -replace '\.', '_')/innosetup-$inno.exe" -OutFile $file
    if ((Get-FileHash $file).Hash -ne $checksum) { throw 'Inno Setup has another checksum.' }
    Start-Process $file '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', '/CURRENTUSER', "/DIR=$env:RUNNER_TEMP\inno-$inno" -Wait
}

New-Item -ItemType Directory -Force $Target | Out-Null
$options = @("/DApp=$App", "/DVersion=$version", "/O$((Resolve-Path $Target).Path)")
if ($Form -eq 'preview') { $options += '/DPreview' }
& $compiler /Qp @options "$PSScriptRoot/OnionHop.iss"
if ($LASTEXITCODE -ne 0) { throw "Inno Setup ended with $LASTEXITCODE." }

$setup = Get-ChildItem $Target -Filter *.exe | Sort-Object LastWriteTime | Select-Object -Last 1
"$((Get-FileHash $setup).Hash.ToLowerInvariant())  $($setup.Name)" | Set-Content "$($setup.FullName).sha256.txt"
Get-Content "$($setup.FullName).sha256.txt"
