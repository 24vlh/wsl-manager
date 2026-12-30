if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# Waits up to four minutes for the end of work.ps1, then packs what is there.
$here = $PSScriptRoot; $end = (Get-Date).AddSeconds(230)
while ((Get-Date) -lt $end -and !(Test-Path "$here\finished.txt") -and (Get-ScheduledTask 'EngineTry').State -eq 'Running') { Start-Sleep 3 }
$state = (Get-ScheduledTask 'EngineTry').State
# Only the files of work.ps1. What this script itself says lies in the same folder and is still being written.
Compress-Archive -Path (Get-ChildItem $here -Filter *.txt | Where-Object Name -Match '^(work|finished|part-\d+)\.txt$').FullName -DestinationPath "$here\result.zip" -Force
Get-Content "$here\work.txt" -Encoding UTF8 -Tail 14
if (Test-Path "$here\finished.txt") { 'FINISHED' } elseif ($state -ne 'Running') { "ENDED WITHOUT RESULT, task $state" } else { 'GOING ON' }
