if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# As administrator, between the test of the window and the test of the engine: everything of the first goes, WSL itself stays.
$here = $PSScriptRoot; $env:WSL_UTF8 = '1'; $ErrorActionPreference = 'Continue'
Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force
Get-ScheduledTask -TaskPath '\' | Where-Object { $_.TaskName -like 'WSL Manager*' -or $_.TaskName -in 'Drive', 'Second' } | Unregister-ScheduledTask -Confirm:$false
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\RunOnce' -Name 'WSL Manager*' -ErrorAction SilentlyContinue
foreach ($name in @(& wsl.exe --list --quiet) | Where-Object { $_ }) { $null = & wsl.exe --unregister $name }
$null = & wsl.exe --shutdown; Start-Sleep 5
Get-Partition -DriveLetter E -ErrorAction SilentlyContinue | Where-Object { (Get-Volume -Partition $_).FileSystemLabel -eq 'Second' } | Remove-Partition -Confirm:$false
Get-Volume | Where-Object FileSystemLabel -eq 'STICK' | Get-Partition | Remove-Partition -Confirm:$false
Remove-LocalUser 'Ana' -ErrorAction SilentlyContinue
Start-Sleep 2; Remove-Item 'C:\Trial', 'C:\Linux' -Recurse -Force -ErrorAction SilentlyContinue
"left: $((Get-ChildItem 'C:\' -Name) -join ', '); WSL $((& wsl.exe --version | Select-Object -First 1)); Linux: $((& wsl.exe --list --quiet 2>&1) -join ', ')"
$null = Register-ScheduledTask -TaskName 'Stick' -Force -Principal (New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest) `
    -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 3)) `
    -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$here\stick.ps1`"")
Start-ScheduledTask -TaskName 'Stick'
exit 0
