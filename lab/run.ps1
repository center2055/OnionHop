# Throwaway experiment E4 (Windows). Only on GitHub's machines.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { Write-Host 'Not a disposable machine, stopping.'; exit 0 }
$ProgressPreference = 'SilentlyContinue'
New-Item -ItemType Directory -Force out | Out-Null
$env:PYTHONUTF8 = '1'
$python = Get-ChildItem 'C:\hostedtoolcache\windows\Python\3.1[2-9]*\x64\python.exe' -ErrorAction SilentlyContinue | Sort-Object { [version]$_.Directory.Parent.Name } | Select-Object -First 1 -ExpandProperty FullName
if (-not $python) { $python = (Get-Command python).Source }
Write-Host "Python: $python"
$p = Start-Process -FilePath $python -ArgumentList '-u', 'lab/e4.py' -NoNewWindow -PassThru
$null = $p.Handle
if (-not $p.WaitForExit(1500 * 1000)) { Write-Host 'time limit, stopping'; $p.Kill() }
Write-Host "script ended with code $($p.ExitCode)"
exit 0
