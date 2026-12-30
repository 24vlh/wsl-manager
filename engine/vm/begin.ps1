if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# Starts work.ps1 as a task of the person who is logged on, with normal rights. It goes on when this script ends.
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot
Expand-Archive -LiteralPath (Join-Path $here 'cli.zip') -DestinationPath 'C:\Trial\App' -Force
# Ubuntu and CentOS came with the other files, named by their SHA-256. The engine finds them where it would put them itself, and checks them again. Debian it loads itself.
$null = New-Item -ItemType Directory -Force 'C:\Trial\App\Data\Images'
Get-ChildItem $here -Filter *.wsl | Move-Item -Destination 'C:\Trial\App\Data\Images'
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$here\work.ps1`"" -WorkingDirectory $here
$who = New-ScheduledTaskPrincipal -UserId "$env:USERDOMAIN\$env:USERNAME" -LogonType Interactive -RunLevel Limited
$how = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 1)
$null = Register-ScheduledTask -TaskName 'EngineTry' -Action $action -Principal $who -Settings $how -Force
Start-ScheduledTask -TaskName 'EngineTry'
Start-Sleep 5
(Get-ScheduledTask 'EngineTry').State
Get-Content (Join-Path $here 'work.txt') -ErrorAction SilentlyContinue
