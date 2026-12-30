if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# As administrator in the test VM: WSL itself, without a distribution. Then Windows restarts.
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
$here = $PSScriptRoot; $log = Join-Path $here 'prepare.txt'
function Say($text) { $line = '{0:HH:mm:ss} {1}' -f (Get-Date), $text; Add-Content -LiteralPath $log -Value $line -Encoding UTF8; Write-Output $line }
$cpu = Get-CimInstance Win32_Processor | Select-Object -First 1; $pc = Get-CimInstance Win32_ComputerSystem
Say "Windows $([Environment]::OSVersion.Version), $($cpu.NumberOfLogicalProcessors) processors, $([math]::Round($pc.TotalPhysicalMemory/1GB,1)) GB, virtualisation $($cpu.VirtualizationFirmwareEnabled), hypervisor $($pc.HypervisorPresent)"
$clock = [Diagnostics.Stopwatch]::StartNew()
# It came with the other files of this turn, so a slow connection costs no VM. Windows checks who signed it.
$msi = Join-Path $here 'wsl.msi'
$sign = Get-AuthenticodeSignature $msi
Say "wsl.3.0.5.0.x64.msi, $([math]::Round((Get-Item $msi).Length/1MB)) MB, signature $($sign.Status), $($sign.SignerCertificate.Subject)"
if ($sign.Status -ne 'Valid' -or $sign.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') { Say 'STOP: not signed by Microsoft'; exit 1 }
$clock.Restart()
$dism = Start-Process dism.exe '/online /enable-feature /featurename:VirtualMachinePlatform /all /norestart /quiet' -Wait -PassThru -WindowStyle Hidden
Say "Windows component: exit $($dism.ExitCode) after $([math]::Round($clock.Elapsed.TotalSeconds)) s"
$clock.Restart()
$install = Start-Process msiexec.exe "/i `"$msi`" /qn /norestart" -Wait -PassThru
Say "WSL: exit $($install.ExitCode) after $([math]::Round($clock.Elapsed.TotalSeconds)) s"
if ($install.ExitCode -notin 0, 3010) { exit 1 }
# The sticks of the test, from the next start of Windows on.
$null = Register-ScheduledTask -TaskName 'Stick' -Force -Trigger (New-ScheduledTaskTrigger -AtStartup) -Principal (New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest) `
    -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 3)) `
    -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$here\stick.ps1`"")
exit 0
