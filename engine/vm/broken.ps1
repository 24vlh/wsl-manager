if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# To learn how a Linux really fails. Each cause gets its own copy of Debian, so one doesn't hide another. Nothing here is good or wrong, it is only written down.
$ErrorActionPreference = 'Continue'; $trial = 'C:\Trial'; $out = "$trial\Out"; $env:WSL_UTF8 = '1'; $clock = [Diagnostics.Stopwatch]::StartNew()
# Somebody may read this file meanwhile. Add-Content fails then, see Note in drive.ps1.
function Say($text) {
    $line = '{0,6:0.0} {1}' -f $clock.Elapsed.TotalSeconds, $text
    for ($try = 1; ; $try++) {
        try {
            $to = New-Object IO.StreamWriter((New-Object IO.FileStream "$out\broken.txt", 'Append', 'Write', 'ReadWrite'), (New-Object Text.UTF8Encoding $false))
            try { $to.WriteLine($line) } finally { $to.Dispose() }
            return
        } catch { if ($try -ge 50) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
function Try-Wsl($words, $limit = 60) {
    $info = New-Object Diagnostics.ProcessStartInfo 'wsl.exe', $words; $info.UseShellExecute = $false; $info.CreateNoWindow = $true; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true
    $info.RedirectStandardInput = $true; $info.StandardOutputEncoding = [Text.Encoding]::UTF8; $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    $began = $clock.Elapsed.TotalSeconds; $p = [Diagnostics.Process]::Start($info); $p.StandardInput.Close(); $good = $p.StandardOutput.ReadToEndAsync(); $bad = $p.StandardError.ReadToEndAsync()
    $ended = $p.WaitForExit($limit * 1000); if (!$ended) { $p.Kill() }; $null = $p.WaitForExit(3000)
    $said = { param($task) if ($task.Wait(3000)) { ($task.Result.Trim() -replace '\s*\r?\n\s*', ' / ') } else { '(open)' } }
    Say ("    {0,-46} {1,5:0.0} s  exit {2}  out: {3}  err: {4}" -f $words, ($clock.Elapsed.TotalSeconds - $began), $(if ($ended) { $p.ExitCode } else { 'NO END' }), (& $said $good), (& $said $bad))
}
function Root($name, $script) { Set-Content "$trial\break.sh" ($script -replace "`r", '') -NoNewline -Encoding ASCII; Get-Content "$trial\break.sh" -Raw | & wsl.exe -d $name -u root --cd / --exec sh 2>&1 | ForEach-Object { Say "    did: $_" } }
$entry = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object DistributionName -eq 'Debian'
$disk = Join-Path ($entry.BasePath -replace '^\\\\\?\\', '') 'ext4.vhdx'; Say "Debian lies in $disk"
$who = (& wsl.exe -d Debian --exec id -un | Out-String).Trim(); Say "login $who"
$causes = [ordered]@{
    'nothing'      = "true"
    'login-gone'   = "sed -i 's/^default *=.*/default=ghost/' /etc/wsl.conf; grep default /etc/wsl.conf"
    'conf-garbage' = "printf '[user\n default = = \n%%%%%%\n[boot]\nsystemd=perhaps\n' >/etc/wsl.conf"
    'shell-gone'   = "sed -i 's|^\($who`:.*\):[^:]*`$|\1:/usr/bin/zsh|' /etc/passwd; grep '^$who' /etc/passwd"
    'no-sh'        = "rm -f /bin/sh /usr/bin/sh"
    'no-systemd'   = "mv /usr/lib/systemd/systemd /usr/lib/systemd/away"
    'fstab'        = "echo 'UUID=0000-nope /data ext4 defaults 0 0' >>/etc/fstab"
    'full'         = "fallocate -l `$(( `$(df -PB1 / | awk 'NR==2 {print `$4}') )) /home/fill; dd if=/dev/zero of=/home/rest bs=4k 2>/dev/null; df -P / | tail -1"
    'head-damaged' = "d=`$(findmnt -no SOURCE /); echo `$d; sync; dd if=/dev/zero of=`$d bs=1024 seek=1 count=1 conv=fsync 2>&1 | tail -1"
    'files-damaged' = "d=`$(findmnt -no SOURCE /); sync; dd if=/dev/urandom of=`$d bs=4096 seek=1100 count=2000 conv=fsync 2>&1 | tail -1"
}
$null = & wsl.exe --terminate Debian; Start-Sleep 3
foreach ($cause in $causes.Keys) {
    if (Test-Path "$out\broken-$cause.done") { continue }
    Say "== $cause"; $name = "Broken-$cause"; $folder = "$trial\Broken\$cause"
    $null = New-Item -ItemType Directory -Force $folder; Copy-Item $disk "$folder\ext4.vhdx"
    $null = & wsl.exe --import-in-place $name "$folder\ext4.vhdx" 2>&1
    Root $name $causes[$cause]; $null = & wsl.exe --terminate $name; Start-Sleep 2
    Try-Wsl "-d $name --exec true"; Try-Wsl "-d $name -- echo hello"; Try-Wsl "-d $name -u root --exec /usr/bin/id -un"
    Try-Wsl "-d $name -u root --exec sh -c `"mount | grep ' / '; systemctl is-system-running; touch /root/try && echo writes`""
    Say "    running: $((& wsl.exe --list --running --quiet 2>&1) -join ', ')"
    if ($cause -like '*damaged') { Try-Wsl "--system -u root --exec sh -c `"which e2fsck fsck.ext4 debugfs; dmesg | grep -i ext4 | tail -4`"" }
    $null = & wsl.exe --terminate $name; $null = & wsl.exe --unregister $name; New-Item -ItemType File "$out\broken-$cause.done" | Out-Null
}
Say '== the settings of WSL itself'
foreach ($line in 'memory=much', 'kernel=C:\\nope\\kernel', 'memory=200GB') {
    Set-Content "$env:USERPROFILE\.wslconfig" "[wsl2]`r`n$line`r`n" -Encoding ASCII; $null = & wsl.exe --shutdown; Start-Sleep 9
    Say "  $line"; Try-Wsl '-d Debian --exec true'
}
Remove-Item "$env:USERPROFILE\.wslconfig"; $null = & wsl.exe --shutdown; Start-Sleep 9; Try-Wsl '-d Debian --exec true'
New-Item -ItemType File "$out\broken.ended" -Force | Out-Null
