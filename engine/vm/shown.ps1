if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# turn.py starts this with full rights, once for each script that needs the desktop, with its name in the place below. It runs the script there with the normal rights of a person, by a task of Windows' own PowerShell.
# A program that is copied into the VM for this would be simpler. Defender took the one that we had for a trojan as soon as it had its newest signatures, and deleted it.
$name = 'NAME'; $task = "Shown $name"; $file = "$PSScriptRoot\$name"; $said = "$file.said"; $ended = "$file.ended"; $end = (Get-Date).AddSeconds(255)
# later.ps1 runs for hours. What its parts wrote since the last call is told here.
$long = $name -like 'later*'; $report = 'C:\Trial\Out\report.txt'; $told = "$file.told"
if ($long -and !(Test-Path $told)) { Set-Content $told $(if (Test-Path $report) { @(Get-Content $report).Count } else { 0 }) }
function Is-Running { (Get-ScheduledTask $task -ErrorAction SilentlyContinue).State -eq 'Running' }
# A task needs a moment to end after its last file.
while ((Test-Path $ended) -and (Is-Running)) { Start-Sleep -Milliseconds 200 }
# After a lost connection the script may run still. Then this call waits for it, and nothing starts twice.
if (!(Is-Running)) {
    Remove-Item $said, $ended -ErrorAction SilentlyContinue
    # The script has a PowerShell of its own, so its number at the end is the one that it gave. The file with that number comes last.
    @'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
& powershell.exe -NoLogo -NoProfile -STA -ExecutionPolicy Bypass -File "$PSScriptRoot\NAME" 2>&1 | Out-File "$PSScriptRoot\NAME.said" -Encoding UTF8 -Width 4000
Set-Content "$PSScriptRoot\NAME.last" $LASTEXITCODE; Move-Item "$PSScriptRoot\NAME.last" "$PSScriptRoot\NAME.ended" -Force
'@ | Set-Content "$PSScriptRoot\run-$name" -Encoding ASCII
    $null = Register-ScheduledTask -TaskName $task -Force -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File `"$PSScriptRoot\run-$name`"" -WorkingDirectory $PSScriptRoot) `
        -Principal (New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().User.Value) -LogonType Interactive -RunLevel Limited) `
        -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Minutes $(if ($long) { 2880 } else { 10 })))
    Start-ScheduledTask $task
}
while ((Get-Date) -lt $end -and !(Test-Path $ended)) { Start-Sleep -Milliseconds 500 }
if ($long -and (Test-Path $report)) {
    $lines = @(Get-Content $report -Encoding UTF8); $from = [int](Get-Content $told); $to = [Math]::Min($lines.Count, $from + 60)
    for ($i = $from; $i -lt $to; $i++) { $lines[$i].Substring(0, [Math]::Min(300, $lines[$i].Length)) }; Set-Content $told $to
}
if ((Test-Path $said) -and (!$long -or (Test-Path $ended))) { Get-Content $said -Encoding UTF8 }
# turn.py fetches what a part left as soon as the part has ended.
if ($long) { Get-ChildItem "$PSScriptRoot\part-*.zip" | ForEach-Object { "READY $($_.Name)" } }
if (!(Test-Path $ended)) { "$name has no end yet, its task is $((Get-ScheduledTask $task).State)"; 'GOING ON'; exit 3 }
exit [int](Get-Content $ended)
