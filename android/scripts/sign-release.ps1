<#
Signs the release APKs that GitHub has built. It runs on the PC of the person who owns the key, asks for the password
once and tells it to nobody but apksigner. The key and the password never leave the PC.

  powershell -ExecutionPolicy Bypass -File sign-release.ps1 -Apks <folder with the unsigned APKs> -Key <keystore> -Out <folder>
#>
param(
    [Parameter(Mandatory)] [string] $Apks,
    [Parameter(Mandatory)] [string] $Key,
    [Parameter(Mandatory)] [string] $Out,
    [string] $Alias = "onionhop",
    [string] $BuildTools = "$env:ANDROID_HOME\build-tools\37.0.0",
    [string] $JavaHome = $env:JAVA_HOME
)
$ErrorActionPreference = "Stop"

$java = Join-Path $JavaHome "bin\java.exe"
$apksigner = Join-Path $BuildTools "lib\apksigner.jar"
$zipalign = Join-Path $BuildTools "zipalign.exe"
$aapt = Join-Path $BuildTools "aapt2.exe"
foreach ($file in $java, $apksigner, $zipalign, $aapt, $Key) {
    if (-not (Test-Path -LiteralPath $file)) { throw "Not found: $file" }
}
$unsigned = @(Get-ChildItem -LiteralPath $Apks -Filter "app-*-release-unsigned.apk" | Sort-Object Name)
if ($unsigned.Count -ne 4) { throw "Expected 4 unsigned APKs in $Apks, but found $($unsigned.Count)" }
if ((Test-Path -LiteralPath $Out) -and (Get-ChildItem -LiteralPath $Out)) { throw "Not empty: $Out" }
New-Item -ItemType Directory -Force $Out | Out-Null

$secret = Read-Host "Password of the key" -AsSecureString
$env:ONIONHOP_SIGNING_PASSWORD = (New-Object System.Net.NetworkCredential("", $secret)).Password
$signers = @()
try {
    foreach ($apk in $unsigned) {
        $badging = & $aapt dump badging $apk.FullName
        $package = [regex]::Match($badging -join "`n", "package: name='([^']+)' versionCode='\d+' versionName='([^']+)'")
        if ($package.Groups[1].Value -ne "io.github.center2055.onionhop") { throw "Not the release app: $($apk.Name)" }
        & $zipalign -c -P 16 4 $apk.FullName | Out-Null
        if ($LASTEXITCODE) { throw "Not aligned: $($apk.Name)" }

        $device = $apk.Name -replace "^app-" -replace "-release-unsigned\.apk$"
        $signed = Join-Path $Out "OnionHop-Android-$($package.Groups[2].Value)-$device.apk"
        & $java --enable-native-access=ALL-UNNAMED -jar $apksigner sign --ks $Key --ks-key-alias $Alias --ks-pass env:ONIONHOP_SIGNING_PASSWORD `
            --v4-signing-enabled false --out $signed $apk.FullName
        if ($LASTEXITCODE) { throw "Could not sign $($apk.Name). Is the password right?" }

        $report = & $java --enable-native-access=ALL-UNNAMED -jar $apksigner verify --print-certs $signed
        if ($LASTEXITCODE) { throw "The signature is wrong: $signed" }
        $signers += [regex]::Match($report -join "`n", "certificate SHA-256 digest: ([0-9a-f]{64})").Groups[1].Value
        Write-Host "Signed: $(Split-Path $signed -Leaf)"
    }
} finally {
    Remove-Item Env:\ONIONHOP_SIGNING_PASSWORD -ErrorAction SilentlyContinue
}
if (@($signers | Select-Object -Unique).Count -ne 1) { throw "The APKs do not all have the same signer" }

$sums = Get-ChildItem -LiteralPath $Out -Filter *.apk | Sort-Object Name | ForEach-Object {
    "$((Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)"
}
[IO.File]::WriteAllText((Join-Path (Resolve-Path $Out) "SHA256SUMS.txt"), ($sums -join "`n") + "`n")
Write-Host "Done. The signer's certificate (SHA-256, not a secret):"
Write-Host $signers[0]
