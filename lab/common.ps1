# Shared parts of the scripts of experiment E2 (Windows). Only for GitHub's throwaway machines.
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1') { Write-Host 'This only runs on throwaway test machines.'; exit 0 }

$ErrorActionPreference = 'Continue'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$env:WSL_UTF8 = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

$Source = $PSScriptRoot
$Repo = Split-Path $PSScriptRoot
$Out = Join-Path $Repo 'out'
$Lab = 'C:\onionhop-lab'
New-Item -ItemType Directory -Force $Out, $Lab, "$Lab\logs", "$Lab\get" | Out-Null
$Started = Get-Date

function Say([string]$text) {
    $line = '{0,6:F1}s {1}' -f ((Get-Date) - $Started).TotalSeconds, $text
    Write-Host $line
    Add-Content -Path "$Out\run.log" -Value $line -Encoding UTF8
}

function Now { return ([DateTime]::UtcNow - [DateTime]'1970-01-01').TotalSeconds }

# Runs a program with a time limit and gives back its output and exit code. Never throws.
function Run([string]$file, [string]$arguments, [int]$seconds = 60) {
    $info = New-Object Diagnostics.ProcessStartInfo $file, $arguments
    $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.CreateNoWindow = $true
    try { $process = [Diagnostics.Process]::Start($info) } catch { return @{ Code = -1; Text = "did not start: $($_.Exception.Message)" } }
    $stdout = $process.StandardOutput.ReadToEndAsync(); $stderr = $process.StandardError.ReadToEndAsync()
    if (-not $process.WaitForExit($seconds * 1000)) {
        & taskkill.exe /T /F /PID $process.Id 2>$null | Out-Null
        return @{ Code = -2; Text = "still running after $seconds s, ended" }
    }
    [void]$stdout.Wait(3000); [void]$stderr.Wait(3000)
    return @{ Code = $process.ExitCode; Text = ("$($stdout.Result)$($stderr.Result)").Trim() }
}

# A downloaded file counts only with the right SHA-256.
function Get-Checked([string[]]$urls, [string]$sha256, [string]$file) {
    foreach ($url in $urls) {
        for ($try = 1; $try -le 3; $try++) {
            & curl.exe -fsSL --retry 3 --max-time 180 -o $file $url
            if ($LASTEXITCODE -eq 0 -and (Get-FileHash $file -Algorithm SHA256).Hash -eq $sha256) { return $true }
        }
    }
    Say "download or checksum failed: $(Split-Path $file -Leaf)"
    return $false
}

# ---- the block program ----
$Block = "$Lab\block\block.exe"
function Block([string]$arguments) {
    $result = Run $Block $arguments 30
    Say "block $($arguments -replace '--lab-program "[^"]*" ?', '' -replace '\s+$', '') -> $($result.Code): $($result.Text -replace "`r?`n", ' | ')"
    return $result
}

# ---- programs of the test machine that must keep their connection, ONLY for the experiment ----
function Find-RunnerPrograms {
    $names = 'Runner\.Listener|Runner\.Worker|provjobd|provisioner|hosted-compute-agent|WaAppAgent|WindowsAzureGuestAgent|WaSecAgentProv'
    return @(Get-CimInstance Win32_Process | Where-Object { $_.ExecutablePath -and $_.Name -match $names } | ForEach-Object ExecutablePath | Sort-Object -Unique)
}

# ---- the normal user ----
$script:UserMode = ''
function New-LabUser {
    $script:UserName = 'labuser'
    $bytes = New-Object byte[] 18; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $script:UserPassword = 'Aa1!' + [Convert]::ToBase64String($bytes)
    $secure = ConvertTo-SecureString $script:UserPassword -AsPlainText -Force
    New-LocalUser -Name $script:UserName -Password $secure -PasswordNeverExpires -ErrorAction Stop | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $script:UserName -ErrorAction SilentlyContinue
    $script:UserCredential = New-Object Management.Automation.PSCredential ".\$($script:UserName)", $secure
    & icacls.exe $Lab /grant '*S-1-5-32-545:(OI)(CI)M' /Q | Out-Null
}

# Starts a program as the normal user. Nothing is redirected: every program here writes its own files.
function Start-AsUser([string]$file, [string]$arguments) {
    if ($script:UserMode -ne 'task') {
        try {
            $process = Start-Process -FilePath $file -ArgumentList $arguments -Credential $script:UserCredential -WorkingDirectory $Lab -WindowStyle Hidden -PassThru -ErrorAction Stop
            return $process
        } catch { Say "start as user failed: $($_.Exception.Message)" }
    }
    return $null
}

function Quote([string]$text) { return '"' + $text + '"' }
