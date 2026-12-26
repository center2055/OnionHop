# Builds, signs and installs a small store-like package twice (version 1.0.0.0, then 1.1.0.0), as an update from
# the store would do. The certificate is made here and trusted on this throwaway machine only.
param([string]$Program, [string]$Work)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { exit 0 }
$ErrorActionPreference = 'Stop'
function Step([string]$Text) { if (Test-Path C:\e5r\trace) { Add-Content C:\e5r\trace\package.txt ((Get-Date).ToUniversalTime().ToString('HH:mm:ss.f ') + $Text) } }
Step 'certificate'
$tools = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.*\x64\makeappx.exe' | Sort-Object FullName | Select-Object -Last 1 | ForEach-Object { $_.DirectoryName }
$certificate = New-SelfSignedCertificate -Type Custom -KeyUsage DigitalSignature -Subject 'CN=OnionHop Lab' -FriendlyName 'OnionHop Lab' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Export-Certificate -Cert $certificate -FilePath "$Work\lab.cer" | Out-Null
Import-Certificate -FilePath "$Work\lab.cer" -CertStoreLocation 'Cert:\LocalMachine\TrustedPeople' | Out-Null
Add-Type -AssemblyName System.Drawing
$result = @{}
foreach ($version in '1.0.0.0', '1.1.0.0') {
    $folder = "$Work\package-$version"
    New-Item -ItemType Directory -Force $folder | Out-Null
    Copy-Item $Program "$folder\Store Program.exe"
    $picture = New-Object System.Drawing.Bitmap 150, 150
    $picture.Save("$folder\logo.png")
    @"
<?xml version="1.0" encoding="utf-8"?>
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10" xmlns:uap3="http://schemas.microsoft.com/appx/manifest/uap/windows10/3" xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10" xmlns:rescap="http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities" IgnorableNamespaces="uap uap3 desktop rescap">
  <Identity Name="OnionHopLab.StoreProgram" Publisher="CN=OnionHop Lab" Version="$version" ProcessorArchitecture="x64" />
  <Properties><DisplayName>OnionHop Lab Store Program</DisplayName><PublisherDisplayName>OnionHop Lab</PublisherDisplayName><Logo>logo.png</Logo></Properties>
  <Dependencies><TargetDeviceFamily Name="Windows.Desktop" MinVersion="10.0.17763.0" MaxVersionTested="10.0.26100.0" /></Dependencies>
  <Resources><Resource Language="en-us" /></Resources>
  <Applications>
    <Application Id="App" Executable="Store Program.exe" EntryPoint="Windows.FullTrustApplication">
      <uap:VisualElements DisplayName="OnionHop Lab Store Program" Description="Test" BackgroundColor="transparent" Square150x150Logo="logo.png" Square44x44Logo="logo.png" />
      <Extensions><uap3:Extension Category="windows.appExecutionAlias" Executable="Store Program.exe" EntryPoint="Windows.FullTrustApplication"><uap3:AppExecutionAlias><desktop:ExecutionAlias Alias="onionhoplabstore.exe" /></uap3:AppExecutionAlias></uap3:Extension></Extensions>
    </Application>
  </Applications>
  <Capabilities><rescap:Capability Name="runFullTrust" /></Capabilities>
</Package>
"@ | Out-File -Encoding utf8 "$folder\AppxManifest.xml"
    $package = "$Work\lab-$version.msix"
    & "$tools\makeappx.exe" pack /o /d $folder /p $package | Select-Object -Last 2 | Out-Host
    & "$tools\signtool.exe" sign /fd SHA256 /sha1 $certificate.Thumbprint $package | Out-Host
    Step "package $version is installed now"
    Add-AppxPackage -Path $package
    Step "package $version is installed"
    $installed = Get-AppxPackage -Name 'OnionHopLab.StoreProgram'
    $result[$version] = $installed.InstallLocation
    $result['family'] = $installed.PackageFamilyName
}
$result['alias'] = "$env:LOCALAPPDATA\Microsoft\WindowsApps\onionhoplabstore.exe"
$result | ConvertTo-Json | Out-File -Encoding utf8 "$Work\package.json"
