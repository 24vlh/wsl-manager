if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# As the system, from the restart on. What drive.ps1 can't do with the rights of a person it asks for with a file, and NAME.on says that it is so.
# written: which files the programs of programs.txt wrote, from the log of Windows, into written.txt. watch: Windows writes that down for new folders too. end: the app of the other account ends.
# allow: Windows gives a permission without its question. guard: it protects the folders with the backups. That of a Linux lies on the other drive. stick: the stick S: is in. quiet: Narrator ends.
$out = 'C:\Trial\Out'; $rules = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
function Watch {
    # Windows writes down who makes or fills a file in these folders. It has the rule for what is there now and for what comes.
    foreach ($folder in @('C:\Trial', 'C:\ProgramData', 'C:\Windows\Temp') + @(Get-ChildItem 'C:\Users' -Directory | Where-Object Name -NotIn 'Public', 'Default').FullName) {
        $rule = Get-Acl $folder -Audit; $rule.AddAuditRule((New-Object Security.AccessControl.FileSystemAuditRule((New-Object Security.Principal.SecurityIdentifier 'S-1-1-0'), 'CreateFiles, AppendData', 'ContainerInherit, ObjectInherit', 'None', 'Success'))); Set-Acl $folder $rule
    }
}
function Written {
    foreach ($program in Get-Content "$out\programs.txt" -Encoding UTF8) {
        Get-WinEvent -LogName Security -FilterXPath "*[System[EventID=4663] and EventData[Data[@Name='ProcessName']='$program']]" -ErrorAction SilentlyContinue |
            ForEach-Object { (([xml]$_.ToXml()).Event.EventData.Data | Where-Object Name -eq 'ObjectName').'#text' }
    }
}
while ($true) {
    if ((Test-Path "$out\watch") -and !(Test-Path "$out\watch.on")) { try { Watch; Set-Content "$out\watch.on" 1 } catch { Set-Content "$out\watch.on" "$_" } }
    if (!(Test-Path "$out\watch") -and (Test-Path "$out\watch.on")) { Remove-Item "$out\watch.on" }
    if ((Test-Path "$out\written") -and !(Test-Path "$out\written.on")) { Set-Content "$out\written.txt" @(Written | Sort-Object -Unique) -Encoding UTF8; Set-Content "$out\written.on" 1 }
    if (!(Test-Path "$out\written") -and (Test-Path "$out\written.on")) { Remove-Item "$out\written.on" }
    if ((Test-Path "$out\end") -and !(Test-Path "$out\end.on")) { Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2; Set-Content "$out\end.on" 1 }
    if (!(Test-Path "$out\end") -and (Test-Path "$out\end.on")) { Remove-Item "$out\end.on" }
    if ((Test-Path "$out\allow") -and !(Test-Path "$out\allow.on")) { $usual = (Get-ItemProperty $rules).ConsentPromptBehaviorAdmin; Set-ItemProperty $rules ConsentPromptBehaviorAdmin 0; Set-Content "$out\allow.on" $usual }
    if (!(Test-Path "$out\allow") -and (Test-Path "$out\allow.on")) { Set-ItemProperty $rules ConsentPromptBehaviorAdmin ([int](Get-Content "$out\allow.on")); Remove-Item "$out\allow.on" }
    if ((Test-Path "$out\guard") -and !(Test-Path "$out\guard.on")) { Set-MpPreference -EnableControlledFolderAccess Enabled; Add-MpPreference -ControlledFolderAccessProtectedFolders 'C:\Linux', 'E:\Linux'; Start-Sleep 5; Set-Content "$out\guard.on" ((Get-MpPreference).EnableControlledFolderAccess) }
    if (!(Test-Path "$out\guard") -and (Test-Path "$out\guard.on")) { Set-MpPreference -EnableControlledFolderAccess Disabled; Start-Sleep 5; Remove-Item "$out\guard.on" }
    if ((Test-Path "$out\stick") -and !(Test-Path "$out\stick.on")) { Get-Volume | Where-Object FileSystemLabel -eq 'STICK' | Get-Partition | Set-Partition -NewDriveLetter S; Start-Sleep 1; Set-Content "$out\stick.on" 1 }
    if (!(Test-Path "$out\stick") -and (Test-Path "$out\stick.on")) { Get-Partition -DriveLetter S | Remove-PartitionAccessPath -AccessPath 'S:\'; Start-Sleep 1; Remove-Item "$out\stick.on" }
    if ((Test-Path "$out\quiet") -and !(Test-Path "$out\quiet.on")) { Get-Process Narrator -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2; Set-Content "$out\quiet.on" 1 }
    if (!(Test-Path "$out\quiet") -and (Test-Path "$out\quiet.on")) { Remove-Item "$out\quiet.on" }
    Start-Sleep 1
}
