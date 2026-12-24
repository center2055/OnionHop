# Experiment E5 on Windows. Only for a throwaway machine of GitHub: it starts a tunnel for test addresses,
# installs a small test package and changes nothing else. It always ends with 0; the outcome is in out/result.md.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') {
    Write-Host 'This only runs on a throwaway machine (ONIONHOP_DISPOSABLE_MACHINE=1).'
    exit 0
}
$ErrorActionPreference = 'Continue'
Set-Location (Split-Path $PSScriptRoot -Parent)
New-Item -ItemType Directory -Force out | Out-Null
$env:PYTHONUTF8 = '1'
$python = (Get-Command python.exe).Source
$job = Start-Process -FilePath $python -ArgumentList 'lab\win.py' -NoNewWindow -PassThru -RedirectStandardOutput out\run.log -RedirectStandardError out\run.err
if (-not $job.WaitForExit(1200 * 1000)) {
    Add-Content out\run.log 'win.py took too long and was stopped'
    & taskkill.exe /F /T /PID $job.Id | Out-Null
}
Get-Process -Name 'sing-box', 'tor' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Get-Content out\run.log -Tail 150
Get-Content out\run.err -Tail 40
exit 0
