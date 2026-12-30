if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# As administrator on a Windows that never had WSL. The engine installs Debian for the person who is logged on. Their task has the full rights already, so Windows has no question that nobody could answer.
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $trial = 'C:\Trial'; $app = "$trial\App\wsl-manager.exe"; $end = (Get-Date).AddSeconds(215)
function Say($text) { Add-Content "$here\fresh.txt" $text -Encoding UTF8; $text }
function Look($when) {
    $services = 'vmcompute', 'HNS', 'vfpext', 'WSLService' | ForEach-Object { "$_ $(if ($s = Get-Service $_ -ErrorAction SilentlyContinue) { $s.Status } else { 'none' })" }
    $said = & cmd.exe /c 'set WSL_UTF8=1&& wsl.exe --version 2>&1'; $code = $LASTEXITCODE
    Say "${when}: $($services -join ', '); feature $((Get-WindowsOptionalFeature -Online -FeatureName VirtualMachinePlatform).State); wsl --version exit $code $(($said | Select-Object -First 1))"
}
if (!(Test-Path $app)) {
    $null = New-Item -ItemType Directory -Force $trial; Expand-Archive "$here\cli.zip" "$trial\App" -Force
    $person = (Get-CimInstance Win32_ComputerSystem).UserName; Say "Windows $([Environment]::OSVersion.Version), logged on $person"
    Look 'before'
    $null = & icacls.exe $trial /grant "${person}:(OI)(CI)F"
    Set-Content "$trial\install.cmd" "@echo off`r`n`"$app`" install debian Debian --folder=$trial\Debian --user=alex --sudo=free --log > `"$trial\install.txt`" 2>&1`r`necho exit %errorlevel% > `"$trial\install.done`"" -Encoding ASCII
    $null = Register-ScheduledTask -TaskName 'Fresh' -Force -Action (New-ScheduledTaskAction -Execute 'cmd.exe' -Argument "/c $trial\install.cmd") -Principal (New-ScheduledTaskPrincipal -UserId $person -LogonType Interactive -RunLevel Highest) `
        -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 1))
    Start-ScheduledTask -TaskName 'Fresh'
}
while ((Get-Date) -lt $end -and !(Test-Path "$trial\install.done")) { Start-Sleep 2 }
if (!(Test-Path "$trial\install.done")) { Get-Content "$trial\install.txt" -Tail 3 -ErrorAction SilentlyContinue; 'GOING ON'; exit 3 }
Say "the installation ended: $(Get-Content "$trial\install.done")"
Say ((Get-Content "$trial\install.txt" -Encoding UTF8 | Select-Object -Last 14) -join "`n")
Look 'before the restart'
$sid = (New-Object Security.Principal.NTAccount((Get-CimInstance Win32_ComputerSystem).UserName)).Translate([Security.Principal.SecurityIdentifier]).Value
$once = Get-ItemProperty "Registry::HKEY_USERS\$sid\Software\Microsoft\Windows\CurrentVersion\RunOnce" -ErrorAction SilentlyContinue
$mine = @($once.PSObject.Properties | Where-Object Name -Like 'WSL Manager*')
Say "$(if ($mine.Count -eq 1) { '  good  ' } else { '  WRONG ' }) Windows opens it at the next login: $($mine.Value)"
'FRESH DONE'
