# Tries the helper on a real Windows: powershell -File ci/helper-lab.ps1 <folder with the helper> <folder with the programs>
# It makes users, starts a tunnel and ends programs by force, so it runs only on machines of GitHub that are thrown away
# afterwards. The tests are RealHelperTests.cs. They run as a normal user, and this script is the administrator that they
# ask by files (AdminSide.cs) for what only an administrator can do. The result stands in artifacts/helper.txt.
param([Parameter(Mandatory)][string]$Helper, [Parameter(Mandatory)][string]$Programs, [int]$Minutes = 12)
if ($env:ONIONHOP_DISPOSABLE_MACHINE -ne '1' -or $env:GITHUB_ACTIONS -ne 'true') { Write-Host 'This is not a machine that is thrown away. Nothing was done.'; exit 0 }
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$Desktop = Split-Path $PSScriptRoot
$Lab = 'C:\lab'
$Talk = "$Lab\talk"
$Result = "$Desktop\artifacts\helper.txt"
$Core = "$env:ProgramFiles\OnionHop\core"
$Data = "$env:ProgramFiles\OnionHop\helper"
$Helpers = @{}
function Say([string]$text) { Write-Host ('{0:HH:mm:ss} {1}' -f (Get-Date), $text) }

# ---- the users --------------------------------------------------------------------------------------------------------
function New-NormalUser([string]$name) {
    $bytes = New-Object byte[] 18
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $password = ConvertTo-SecureString ('Aa1!' + [Convert]::ToBase64String($bytes)) -AsPlainText -Force
    New-LocalUser -Name $name -Password $password -PasswordNeverExpires | Out-Null
    Add-LocalGroupMember -SID 'S-1-5-32-545' -Member $name -ErrorAction SilentlyContinue
    return New-Object Management.Automation.PSCredential ".\$name", $password
}

# Neither user has a profile or a folder for temporary files of its own, so a file says where that is.
function Start-AsUser($user, [string]$name, [string[]]$lines) {
    $file = "$Lab\$name.cmd"
    New-Item -ItemType Directory -Force "$Lab\temp-$name" | Out-Null
    & icacls.exe "$Lab\temp-$name" /grant '*S-1-5-32-545:(OI)(CI)M' /Q | Out-Null
    [IO.File]::WriteAllLines($file, @('@echo off', "set TEMP=$Lab\temp-$name", "set TMP=$Lab\temp-$name", 'set DOTNET_CLI_HOME=%TEMP%') + $lines)
    return Start-Process "$env:SystemRoot\System32\cmd.exe" "/c $file" -Credential $user -WorkingDirectory $Lab -WindowStyle Hidden -PassThru
}

# ---- what the tests ask for --------------------------------------------------------------------------------------------
function Get-TunnelPrograms { return @(Get-Process sing-box -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$Core\*" }) }

# With those that are gone: the names of all adapters of this kind that Windows still has a device for.
function Get-KnownAdapters {
    $networks = 'HKLM:\SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}'
    $names = foreach ($network in Get-ChildItem $networks -ErrorAction SilentlyContinue) {
        $connection = Get-ItemProperty "$($network.PSPath)\Connection" -ErrorAction SilentlyContinue
        if ($connection.Name -like 'OnionHop*' -and (Test-Path "HKLM:\SYSTEM\CurrentControlSet\Enum\$($connection.PnpInstanceID)")) { $connection.Name }
    }
    return ($names | Sort-Object) -join ' '
}

function Look {
    $rules = @(& "$env:SystemRoot\System32\netsh.exe" advfirewall firewall show rule 'name=OnionHop tunnel' | Select-String 'OnionHop tunnel').Count
    $routes = @(& "$env:SystemRoot\System32\route.exe" print | Select-String '198\.1[89]\.|fdfe:dcba|fd6f:6e69').Count
    $adapters = @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() | Where-Object { $_.Name -like 'OnionHop*' }).Count
    $files = @(Get-ChildItem $Data -Directory -ErrorAction SilentlyContinue).Count
    $journal = if (Test-Path "$Data\journal.txt") { ([IO.File]::ReadAllLines("$Data\journal.txt")) -join '+' } else { 'none' }
    return "programs=$((Get-TunnelPrograms).Count) adapters=$adapters routes=$routes rules=$rules files=$files journal=$journal"
}

function Answer([string]$question) {
    $word, $rest = $question -split ' ', 2
    switch -Wildcard ($question) {
        'helper *' {
            $process = Start-Process "$Lab\app\OnionHopHelper.exe" $rest -PassThru
            [void]$process.Handle
            $Helpers[$process.Id] = $process
            return $process.Id
        }
        'look' { return Look }
        'end tunnel' { Get-TunnelPrograms | Stop-Process -Force; return 'done' }
        'end helper' { $Helpers.Values | Where-Object { -not $_.HasExited } | ForEach-Object { $_.Kill() }; return 'done' }
        'change core' {
            $good = "$Lab\app\vpn\sing-box.exe"
            Remove-Item "$Core\*\sing-box.exe" -Force -ErrorAction SilentlyContinue
            [IO.File]::AppendAllText($good, 'x')
            return 'done'
        }
        'restore core' { Copy-Item "$Programs\vpn\sing-box.exe" "$Lab\app\vpn\sing-box.exe" -Force; return 'done' }
        'add old versions' {
            foreach ($version in '3.1.0', '3.2.0') {
                New-Item -ItemType Directory -Force "$Core\$version" | Out-Null
                Copy-Item "$env:SystemRoot\System32\ping.exe" "$Core\$version\old.exe"
            }
            $script:Old = Start-Process "$Core\3.2.0\old.exe" '-t 127.0.0.1' -WindowStyle Hidden -PassThru
            return 'done'
        }
        'known adapters' { return Get-KnownAdapters }
        'add old adapter' {
            [IO.File]::WriteAllText("$Lab\old.json", '{"inbounds":[{"type":"tun","interface_name":"OnionHopab12","address":["192.0.2.1/30"],"auto_route":false}]}')
            $old = Start-Process "$Programs\vpn\sing-box.exe" "run -c $Lab\old.json" -WindowStyle Hidden -PassThru
            for ($i = 0; $i -lt 100 -and (Get-KnownAdapters) -notlike '*OnionHopab12*'; $i++) { Start-Sleep -Milliseconds 100 }
            Start-Sleep -Seconds 1
            $old.Kill()
            Start-Sleep -Seconds 2
            return Get-KnownAdapters
        }
        'start another sing-box' {
            New-Item -ItemType Directory -Force "$Lab\other" | Out-Null
            Copy-Item "$Programs\vpn\sing-box.exe" "$Lab\other"
            [IO.File]::WriteAllText("$Lab\other.json", '{"inbounds":[{"type":"socks","listen":"127.0.0.1","listen_port":20801}]}')
            $script:OtherBox = Start-Process "$Lab\other\sing-box.exe" "run -c $Lab\other.json" -WindowStyle Hidden -PassThru
            return 'done'
        }
        'other sing-box' { return $(if ($script:OtherBox.HasExited) { 'ended' } else { 'runs' }) }
        'versions' { return (Get-ChildItem $Core -Directory | Sort-Object Name | ForEach-Object Name) -join ' ' }
        'other user *' {
            $pipe = $rest.Substring('user '.Length)
            $process = Start-AsUser $Other 'other' "powershell -NoProfile -ExecutionPolicy Bypass -File $Lab\visit.ps1 $pipe"
            if (-not $process.WaitForExit(30000)) { $process.Kill() }
            return [IO.File]::ReadAllText("$Lab\temp-other\visit.txt").Trim()
        }
        'clean up' {
            if ($script:OtherBox) { $script:OtherBox | Stop-Process -Force -ErrorAction SilentlyContinue; $script:OtherBox = $null }
            if ($script:Old) { $script:Old | Stop-Process -Force -ErrorAction SilentlyContinue; $script:Old = $null }
            $open = @($Helpers.Values | Where-Object { -not $_.HasExited -and -not $_.WaitForExit(5000) })
            $seen = Look
            $open | ForEach-Object { $_.Kill() }
            Get-TunnelPrograms | Stop-Process -Force
            return "$seen, helpers still running: $($open.Count)"
        }
        default { return "unknown question: $question" }
    }
}

try {
    New-Item -ItemType Directory -Force (Split-Path $Result) | Out-Null
    Remove-Item $Result -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force $Lab, $Talk, "$Lab\app\vpn", "$Lab\curl", "$Lab\lists" | Out-Null
    & icacls.exe $Talk /grant '*S-1-5-32-545:(OI)(CI)M' /Q | Out-Null
    Copy-Item "$Helper\OnionHopHelper.exe" "$Lab\app"
    Copy-Item "$Programs\vpn\sing-box.exe" "$Lab\app\vpn"
    Copy-Item "$Desktop\artifacts\bin\OnionHop.Tests\release" "$Lab\tests" -Recurse
    Copy-Item "$env:SystemRoot\System32\curl.exe" "$Lab\curl\TorCurl.exe"

    # Two good site lists and a broken one. The address and the name belong to nobody.
    [IO.File]::WriteAllText("$Lab\lists\address.json", '{"version":3,"rules":[{"ip_cidr":["192.0.2.0/24"]}]}')
    [IO.File]::WriteAllText("$Lab\lists\name.json", '{"version":3,"rules":[{"domain_suffix":["site.example"]}]}')
    & "$Programs\vpn\sing-box.exe" rule-set compile "$Lab\lists\address.json" -o "$Lab\lists\geoip-good.srs"
    & "$Programs\vpn\sing-box.exe" rule-set compile "$Lab\lists\name.json" -o "$Lab\lists\geosite-good.srs"
    [IO.File]::WriteAllBytes("$Lab\lists\geoip-broken.srs", [byte[]](1..200))
    [IO.File]::WriteAllText("$Lab\visit.ps1", @'
$pipe = New-Object IO.Pipes.NamedPipeClientStream '.', $args[0], 'InOut'
$seen = try { $pipe.Connect(3000); 'connected' } catch { $_.Exception.GetBaseException().GetType().Name }
[IO.File]::WriteAllText("$env:TEMP\visit.txt", $seen)
'@)

    $App = New-NormalUser 'appuser'
    $Other = New-NormalUser 'otheruser'
    Say "administrator: $([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')), before: $(Look)"
    $tests = Start-AsUser $App 'app' @(
        'set GITHUB_ACTIONS=true', 'set ONIONHOP_DISPOSABLE_MACHINE=1', "set ONIONHOP_HELPER_LAB=$Lab",
        "$Lab\tests\OnionHop.Tests.exe -noLogo -noColor -showLiveOutput -method `"*RealHelperTests*`" > $Talk\tests.txt 2>&1")
    [void]$tests.Handle
    $end = (Get-Date).AddMinutes($Minutes)
    while (-not $tests.HasExited -and (Get-Date) -lt $end) {
        foreach ($id in @($Helpers.Keys)) {
            if ($Helpers[$id].HasExited) {
                [IO.File]::WriteAllText("$Talk\$id.tmp", "$($Helpers[$id].ExitCode)")
                Move-Item "$Talk\$id.tmp" "$Talk\$id.exit" -Force
                $Helpers.Remove($id)
            }
        }
        foreach ($file in Get-ChildItem $Talk -Filter *.ask) {
            $question = [IO.File]::ReadAllText($file.FullName)
            Remove-Item $file.FullName
            $answer = try { Answer $question } catch { "failed: $($_.Exception.Message)" }
            [IO.File]::WriteAllText("$Talk\answer.tmp", "$answer")
            Move-Item "$Talk\answer.tmp" "$Talk\$($file.BaseName).answer"
        }
        Start-Sleep -Milliseconds 20
    }
    if (-not $tests.HasExited) { Say 'The time is up.'; & "$env:SystemRoot\System32\taskkill.exe" /T /F /PID $tests.Id | Out-Null }
    Say "after: $(Look)"
    Get-Content "$Talk\tests.txt" -Encoding UTF8 | Set-Content $Result -Encoding UTF8
} catch {
    "The script did not reach its end: $($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" | Add-Content $Result -Encoding UTF8
}

# ---- the result --------------------------------------------------------------------------------------------------------
# One test is always skipped here: the victim, which another one starts. Without the total nothing was proved.
$lines = @(Get-Content $Result -Encoding UTF8)
$total = $lines | Select-String 'Total: .*Not Run: \d+' | Select-Object -Last 1 | ForEach-Object { $_.Matches[0].Value }
$built = @(Get-Content "$Desktop\artifacts\publish.txt" -ErrorAction SilentlyContinue)
$warnings = @($built | Select-String 'warning (IL|AOT)\d+' | Sort-Object -Unique)
$color = if ($total -match 'Errors: 0, Failed: 0, Skipped: 1,' -and $built -and -not $warnings) { 'GREEN' } else { 'RED' }
$summary = @("## $color, the helper on Windows", "$(if ($total) { $total } else { 'The tests did not run.' }) Warnings of Native AOT: $($warnings.Count).", '```') +
    @($warnings) + @($lines | Where-Object { $_.Trim() -and $_ -notmatch '^\s+(Discover|Starting|Finished)' }) + '```'
$summary
if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content $env:GITHUB_STEP_SUMMARY -Encoding UTF8 }
exit 0
