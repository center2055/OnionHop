# Builds the window and out of it the setups, into folders of artifacts/setup: pwsh ci/setup-build.ps1
#   preview    the one for people who try it, with its checksum and the text for the page of the download
#   next       the same as a later version, so that an update can be tried
#   real       the one that takes the place of an OnionHop 3. It belongs to version 4.
#   portable   the preview without a setup, as ci/window-archive.sh packs it
param([string[]]$Only = @("preview", "next", "real"))
Set-Location (Join-Path $PSScriptRoot "..")
if (-not $env:CI -or $env:ONIONHOP_DISPOSABLE_MACHINE -ne "1") { "This is not a machine that is thrown away. Nothing was done."; exit 0 }

$shots = "$PWD/artifacts/setup-pictures"
$result = "$PWD/artifacts/setup-result.txt"
New-Item -ItemType Directory -Force $shots, artifacts/setup | Out-Null
Set-Content $result ""
$versions = @{ preview = $null; next = "3.99.1"; real = "4.0.0" }

foreach ($name in $Only) {
  $folder = "$env:RUNNER_TEMP/window-$name"
  $app = "$folder/OnionHopV3.exe"
  $target = "artifacts/setup/$name"
  . "$PSScriptRoot/app-window.ps1"
  Build $versions[$name]
  try {
    packaging/windows/build.ps1 $(if ($name -eq "real") { "real" } else { "preview" }) $folder $target *>&1 | ForEach-Object { Say "      $_" }
    $setup = Get-Item "$target/*.exe"
    if ($name -eq "preview") {
      if (-not (Select-String -SimpleMatch $setup.Name packaging/windows/README-setup.txt -Quiet)) { throw "README-setup.txt names another file than $($setup.Name)." }
      (Get-Content packaging/windows/README-setup.txt) -join "`r`n" | Set-Content "$target/README.txt"
      Copy-Item -Recurse $folder artifacts/setup/portable
    }
    Say "ok    ${name}: $($setup.Name), $([int]($setup.Length / 1MB)) MB"
  } catch { Say "WRONG ${name}: the setup is not built: $_" }
}
