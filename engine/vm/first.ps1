if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# As administrator on a Windows that never had WSL. The real window installs the first Linux with the normal rights of a person. So Windows asks for permission, and this script answers.
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $trial = 'C:\Trial'; $end = (Get-Date).AddSeconds(215)
if (!(Test-Path "$trial\App")) {
    $null = New-Item -ItemType Directory -Force "$trial\Out"; Add-Type -AssemblyName System.IO.Compression.FileSystem
    # The archive as a person gets it, with its one folder.
    [IO.Compression.ZipFile]::ExtractToDirectory("$here\app.zip", "$trial\Got"); Move-Item "$trial\Got\wsl-manager" "$trial\App"
    Copy-Item "$here\drive.ps1", "$here\broken.ps1", "$here\app.zip" $trial; if (Test-Path "$here\earlier.zip") { Copy-Item "$here\earlier.zip" $trial }
    # Another account without the rights of an administrator, with a folder of the app of its own. Its password is made here and known nowhere else.
    $secret = 'Aa1-' + [guid]::NewGuid(); Set-Content "$trial\ana.txt" $secret; $null = New-LocalUser 'Ana' -Password (ConvertTo-SecureString $secret -AsPlainText -Force); Add-LocalGroupMember -SID 'S-1-5-32-545' -Member 'Ana'
    [IO.Compression.ZipFile]::ExtractToDirectory("$here\app.zip", "$trial\Ana"); $null = & icacls.exe "$trial\Ana" /grant 'Ana:(OI)(CI)M'
    $person = (Get-CimInstance Win32_ComputerSystem).UserName; $null = & icacls.exe $trial /grant "${person}:(OI)(CI)F"
    $null = Register-ScheduledTask -TaskName 'Drive' -Force -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File $trial\drive.ps1 before") `
        -Principal (New-ScheduledTaskPrincipal -UserId $person -LogonType Interactive -RunLevel Limited) -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 1))
    # A second drive: a partition of its own. WSL refuses every disk that lies on a virtual one.
    $c = Get-Partition -DriveLetter C; Set-Content "$trial\make.txt" "select disk $($c.DiskNumber)`r`nselect partition $($c.PartitionNumber)`r`nshrink desired=44000 minimum=30000" -Encoding ASCII; $null = & diskpart.exe /s "$trial\make.txt"
    # A drive for discs can have this letter. It moves away, and one on D: stays, because many a PC has it.
    Get-CimInstance Win32_Volume -Filter "DriveLetter='E:' and DriveType=5" | Set-CimInstance -Property @{ DriveLetter = 'Y:' }
    # A partition for the stick. It has no letter before allow.ps1 plugs it in.
    $stick = New-Partition -DiskNumber $c.DiskNumber -Size 6GB -DriveLetter S; $null = $stick | Format-Volume -FileSystem NTFS -NewFileSystemLabel 'STICK' -Force -Confirm:$false; $null = & icacls.exe 'S:\' /grant "${person}:(OI)(CI)F"; $stick | Remove-PartitionAccessPath -AccessPath 'S:\'
    $null = New-Partition -DiskNumber $c.DiskNumber -Size ([math]::Floor((Get-Disk $c.DiskNumber).LargestFreeExtent / 1MB - 2) * 1MB) -DriveLetter E | Format-Volume -FileSystem NTFS -NewFileSystemLabel 'Second' -Force -Confirm:$false
    $null = & icacls.exe 'E:\' /grant "${person}:(OI)(CI)F"
    "second drive: $(Test-Path 'E:\'), {0:0} GB" -f ((Get-PSDrive E).Free / 1GB)
    # With full rights, after the restart: while a file is there it gives the permission without the question, or lets Windows protect the folder with the backups.
    Copy-Item "$here\allow.ps1" $trial
    $null = Register-ScheduledTask -TaskName 'Allow' -Force -Action (New-ScheduledTaskAction -Execute 'powershell.exe' -Argument "-NoLogo -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File $trial\allow.ps1") -Trigger (New-ScheduledTaskTrigger -AtStartup) `
        -Principal (New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest) -Settings (New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit (New-TimeSpan -Hours 6))
    # From the first start on Windows writes down which program writes which file. The number names this kind of entry in every language.
    $null = & auditpol.exe /set '/subcategory:{0CCE921D-69AE-11D9-BED3-505054503030}' /success:enable; $null = & wevtutil.exe sl Security /ms:536870912
    New-Item -ItemType File "$trial\Out\watch" | Out-Null; Start-ScheduledTask -TaskName 'Allow'
    for ($i = 0; $i -lt 90 -and !(Test-Path "$trial\Out\watch.on"); $i++) { Start-Sleep 1 }; "files are watched: $(Get-Content "$trial\Out\watch.on" -ErrorAction SilentlyContinue)"; Remove-Item "$trial\Out\watch"
    Start-ScheduledTask -TaskName 'Drive'
}
# The question is on a screen of its own that no program can press. A No is its end with the number for "cancelled by the person", the same that Escape gives.
# For the Yes Windows gives the permission without the question. The window has normal rights all the same, and what it starts gets the full ones.
Add-Type -Namespace Trial -Name Question -MemberDefinition '[DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint rights, bool inherit, int id); [DllImport("kernel32.dll")] public static extern bool TerminateProcess(IntPtr process, uint code); [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);'
$rules = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System'
function Answer-Windows {
    if ((Test-Path "$trial\Out\say-no") -and !(Test-Path "$trial\Out\said-no")) {
        [Diagnostics.Process]::EnterDebugMode()
        foreach ($question in @(Get-Process consent -ErrorAction SilentlyContinue)) { $one = [Trial.Question]::OpenProcess(1, $false, $question.Id); if ($one -ne [IntPtr]::Zero) { $null = [Trial.Question]::TerminateProcess($one, 1223); $null = [Trial.Question]::CloseHandle($one); New-Item -ItemType File "$trial\Out\said-no" -Force | Out-Null } }
    }
    if ((Test-Path "$trial\Out\say-yes") -and !(Test-Path "$trial\Out\said-yes")) {
        Set-Content "$trial\Out\usual.txt" (Get-ItemProperty $rules).ConsentPromptBehaviorAdmin; Set-ItemProperty $rules ConsentPromptBehaviorAdmin 0; New-Item -ItemType File "$trial\Out\said-yes" -Force | Out-Null
    }
    if ((Test-Path "$trial\Out\no-net") -and !(Test-Path "$trial\Out\net-off")) { Get-NetAdapter | Where-Object Status -eq 'Up' | Disable-NetAdapter -Confirm:$false; Start-Sleep 3; New-Item -ItemType File "$trial\Out\net-off" -Force | Out-Null }
    if ((Test-Path "$trial\Out\net") -and !(Test-Path "$trial\Out\net-on")) {
        Get-NetAdapter | Enable-NetAdapter -Confirm:$false
        for ($i = 0; $i -lt 60 -and !(Resolve-DnsName github.com -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }; New-Item -ItemType File "$trial\Out\net-on" -Force | Out-Null
    }
    # From the restart on Windows asks again as usual.
    if ((Test-Path "$trial\Out\before.done") -and (Test-Path "$trial\Out\usual.txt")) { Set-ItemProperty $rules ConsentPromptBehaviorAdmin ([int](Get-Content "$trial\Out\usual.txt")); Remove-Item "$trial\Out\usual.txt" }
}
while ((Get-Date) -lt $end -and !(Test-Path "$trial\Out\before.done") -and (Get-ScheduledTask 'Drive').State -eq 'Running') { Answer-Windows; Start-Sleep 1 }
Answer-Windows
Get-Content "$trial\Out\report.txt" -Encoding UTF8 -ErrorAction SilentlyContinue
# A fault that did not stop it is written down, and the rest is tried all the same.
if (Test-Path "$trial\Out\before.done") { New-Item -ItemType File "$trial\Out\press" -Force | Out-Null; 'WINDOWS RESTARTS'; exit }
if ((Get-ScheduledTask 'Drive').State -eq 'Running') { 'GOING ON'; exit }
# Without the first step everything behind it only repeats the same fault.
Copy-Item "$trial\App\Data" "$trial\Out\data" -Recurse -Force -Exclude '*.wsl', '*.lock' -ErrorAction SilentlyContinue
Compress-Archive (Get-ChildItem "$trial\Out").FullName "$here\result.zip" -Force
Get-Content "$trial\App\Data\log.txt" -Encoding UTF8 -Tail 30 -ErrorAction SilentlyContinue
'STOPPED BEFORE THE RESTART'
