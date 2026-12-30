if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# The real engine on the real WSL, with normal rights. Every result goes to work.txt, every command of the engine to a file of its own.
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
$env:WSL_UTF8 = '1'; [Console]::OutputEncoding = [Text.Encoding]::UTF8
$here = $PSScriptRoot; $begun = [Diagnostics.Stopwatch]::StartNew(); $root = 'C:\Trial'; $app = "$root\App\wsl-manager.exe"; $back = "$root\Backups"
$utf8 = New-Object Text.UTF8Encoding $false
$journal = New-Object IO.StreamWriter("$here\work.txt", $true, $utf8); $journal.AutoFlush = $true
$script:good = 0; $script:bad = 0; $script:part = 0
function Say($text) { $journal.WriteLine(('{0,6:0.0} {1}' -f $begun.Elapsed.TotalSeconds, $text)) }
function Is($name, $right, $seen = '') { if ($right) { $script:good++; Say "  good   $name" } else { $script:bad++; Say "  WRONG  $name  $seen" } }
function Run($file, $line, $stdin = $null, [int]$limit = 400, $killAt = $null, $also = $null) {
    $info = New-Object Diagnostics.ProcessStartInfo $file, $line
    $info.UseShellExecute = $false; $info.CreateNoWindow = $true; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.RedirectStandardInput = $true
    $info.StandardOutputEncoding = $utf8; $info.StandardErrorEncoding = $utf8
    $clock = [Diagnostics.Stopwatch]::StartNew(); $p = [Diagnostics.Process]::Start($info)
    if ($stdin) { $p.StandardInput.Write($stdin) }
    $p.StandardInput.Close()
    $errors = $p.StandardError.ReadToEndAsync(); $text = New-Object Text.StringBuilder; $next = $p.StandardOutput.ReadLineAsync(); $did = $false
    while ($true) {
        if ($next.Wait(100)) {
            $read = $next.Result; if ($null -eq $read) { break }
            $null = $text.AppendLine($read)
            if ($killAt -and !$did -and $read -match $killAt) {
                $did = $true; if ($also) { Say "      now: $also"; & cmd.exe /c $also | Out-Null } else { Say "      killed at: $read"; $p.Kill(); break }
            }
            $next = $p.StandardOutput.ReadLineAsync()
        }
        if ($clock.Elapsed.TotalSeconds -gt $limit) { Say "      no end after $limit s, stopped at: $($text.ToString().TrimEnd().Split("`n")[-1])"; & taskkill.exe /T /F /PID $p.Id | Out-Null; break }
    }
    $null = $p.WaitForExit(20000); $wrong = if ($errors.Wait(5000)) { $errors.Result } else { '' }
    [pscustomobject]@{ Code = $(if ($p.HasExited) { $p.ExitCode } else { 'none' }); Seconds = $clock.Elapsed.TotalSeconds; Text = "$text"; Wrong = $wrong; Did = $did }
}
# The engine. Its steps with their times come back in one line.
# A virtual disk of 100 MB with nothing in it. Making the file needs no rights, only connecting it does.
function EmptyDisk($file) {
    Add-Type -Namespace Trial -Name Disk -MemberDefinition @'
[DllImport("virtdisk.dll", CharSet = CharSet.Unicode)] public static extern int CreateVirtualDisk(byte[] type, string path, int access, IntPtr rights, int flags, int own, byte[] how, IntPtr later, out IntPtr disk);
[DllImport("kernel32.dll")] public static extern int CloseHandle(IntPtr handle);
'@
    $type = [BitConverter]::GetBytes(3) + ([Guid]'EC984AEC-A0F9-47E9-901F-71415A66345B').ToByteArray()
    $how = New-Object byte[] 56; $how[0] = 1; [BitConverter]::GetBytes([long]100MB).CopyTo($how, 24)
    $disk = [IntPtr]::Zero
    $code = [Trial.Disk]::CreateVirtualDisk($type, $file, 0x100000, [IntPtr]::Zero, 0, 0, $how, [IntPtr]::Zero, [ref]$disk)
    if ($code) { throw "The empty disk was not made: $code" }
    $null = [Trial.Disk]::CloseHandle($disk)
}

function App($line, $killAt = $null, $also = $null, $typed = $null) {
    $script:part++
    $r = Run $app "$line --log" $typed 500 $killAt $also
    [IO.File]::WriteAllText(('{0}\part-{1:00}.txt' -f $here, $script:part), "wsl-manager $line`r`n$($r.Text)`r`n--`r`n$($r.Wrong)", $utf8)
    $steps = [regex]::Matches($r.Text, '(?m)  (\S+) +Done +.*?([\d.]+) s') | ForEach-Object { "$($_.Groups[1].Value) $($_.Groups[2].Value)" }
    Say ('{0}: exit {1}, {2:0.0} s. {3}' -f $line, $r.Code, $r.Seconds, ($steps -join ', '))
    if ($r.Code -ne 0 -and !$r.Did) { Say ('      ' + ((($r.Wrong -split "`n" | Where-Object { $_ -notmatch '^  \d' }) -join ' ') -replace '\s+', ' ')) }
    $r
}
function Wsl($line, $stdin = $null) { $r = Run 'wsl.exe' $line $stdin 90; ($r.Text + $r.Wrong).Trim() }
function Key($name) { Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Where-Object { $_.GetValue('DistributionName') -eq $name } | Select-Object -First 1 }
function Values($name) { $key = Key $name; if ($key) { Say ("      registry: " + (($key.GetValueNames() | Where-Object { $_ -ne 'DefaultEnvironment' } | ForEach-Object { "$_=$($key.GetValue($_))" }) -join '; ')) } }
function Note($name) { Wsl "-d $name --exec sh -c `"cat ~/note`"" }
function Write-Note($name, $text) { $null = Wsl "-d $name --exec sh -c `"echo $text >~/note; sync`"" }
# With short.txt beside it only what the last run did not prove, and what that needs.
$short = Test-Path "$here\short.txt"; $known = 'Backups by themselves, started by Windows', 'WSL is shut down from outside', 'Folder names in Linux', 'Who can open and administer it', 'What Windows needs for the same alone'
if ($short -and (Get-Content "$here\short.txt" -Raw) -match 'stick') { $known += 'A Linux in use', 'The program is killed, then goes on or is given up', 'What must not work', 'Moved, copied, made smaller', 'A disk that is missing', 'Files out of a backup' }
function Part($title, $what) { if ($short -and $title -in $known) { return }; Say "== $title"; try { . $what } catch { $script:bad++; Say "  WRONG  this part ended early: $_ $($_.ScriptStackTrace)" } }
function StartMenu { ((Get-ChildItem "$env:APPDATA\Microsoft\Windows\Start Menu" -Recurse -Filter *.lnk | Where-Object Name -Match 'Debian|CentOS|Ubuntu|Third|Fifth|Sixth').Name | Sort-Object) -join ', ' }
function Left { (Get-ChildItem $back -ErrorAction SilentlyContinue | Where-Object Name -Like '*.unfinished').Count }
function Newest($name) { (Get-ChildItem "$back\$name-*.tar.gz" | Sort-Object Name | Select-Object -Last 1).FullName }

$first = @{}; $there = @()
try {
    Say "administrator $(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')), engine $((Get-FileHash "$root\App\WslManager.Engine.dll").Hash.Substring(0, 12))"
    $null = App 'list'; $null = App 'check'

    Part 'Install all three' {
        foreach ($one in @('debian', 'Debian'), @('centos', 'CentOS-10'), @('ubuntu', 'Ubuntu-26.04')) {
            if ($short -and $one[0] -eq 'centos') { continue }
            $r = App "install $($one[0]) $($one[1]) --folder=$root\$($one[1]) --user=alex --sudo=free"
            Is "$($one[1]) is installed" ($r.Code -eq 0)
            if ($r.Code -ne 0) { $null = App 'give-up last'; continue }
            $script:there += $one[1]; Values $one[1]
            $who = Wsl "-d $($one[1])" "echo HERE `$(id -un) `$(sudo -n id -un)`nexit`n"
            # The sudo of Ubuntu 26.04 stops for good when its output is read and what it runs touches the terminal. The engine works as root instead, and there it goes on.
            $r = Run 'wsl.exe' "-d $($one[1]) -u root --exec sh -c `"stty -a </dev/tty >/dev/null 2>&1; stty sane </dev/tty >/dev/null 2>&1; apt-get --version >/dev/null 2>&1; echo through`"" $null 30
            Is "$($one[1]): as root nothing stops at the terminal" ($r.Text.Trim() -eq 'through') "after $([int]$r.Seconds) s: $($r.Text)$($r.Wrong)"
            Is "$($one[1]) opens without a question, sudo works" ($who -match 'HERE alex root') ($who -replace '\s+', ' ')
            Say ('      ' + ((Wsl "-d $($one[1]) --exec sh -c `"systemctl is-system-running --wait; systemctl --failed --no-legend; df -h / | tail -1; ls -la /etc/wsl.conf`"") -replace '\s+', ' '))
        }
        Say "      Start menu: $(StartMenu)"
        Say ('      folder: ' + ((Get-ChildItem "$root\Debian" -Force).Name -join ', '))
    }

    # Ubuntu did this in the first run. The slow parts take the two others.
    $full = @($there | Where-Object { $_ -ne 'Ubuntu-26.04' })
    foreach ($name in $full) {
        Part "$name is saved, changed, opened beside, taken back" {
            Write-Note $name 'good'; Remove-Item "$root\runs.txt" -ErrorAction SilentlyContinue
            $r = App "backup $name --to=$back --note=first" 'read +Running' "wsl.exe --list --running --quiet > $root\runs.txt"
            $file = Newest $name; $first[$name] = $file
            Is "$name is saved" ($r.Code -eq 0 -and $file)
            Is "$name was started again before the file was read" ((Get-Content "$root\runs.txt" -Raw -Encoding UTF8) -match [regex]::Escape($name))
            Say ('      disk {0:0} MB, backup {1:0} MB' -f ((Get-Item "$root\$name\ext4.vhdx").Length / 1MB), ((Get-Item $file).Length / 1MB))
            Say ('      ' + ((Get-Content "$file.json" -Raw) -replace '\s+', ' '))
            Write-Note $name 'changed'
            $r = App "restore $file $name-2 --folder=$root\$name-2"
            Is "$name-2 is there with the old note" ($r.Code -eq 0 -and (Note "$name-2") -eq 'good') (Note "$name-2")
            Is "$name-2 has the login" ((Wsl "-d $name-2 --exec id -un") -eq 'alex')
            $r = App "go-back $name $file --folder=$root\$name-new --to=$back"
            Is "$name is as it was" ($r.Code -eq 0 -and (Note $name) -eq 'good') (Note $name)
            Is "$name lies in the new folder, the old one is gone" (!(Test-Path "$root\$name") -and (Test-Path "$root\$name-new\ext4.vhdx"))
            Values $name
            Is 'today was saved' ((Newest $name) -ne $file)
        }
    }
    Say "      Start menu: $(StartMenu)"
    Say ('      Terminal: ' + ((Get-ChildItem "$env:LOCALAPPDATA\Microsoft\Windows Terminal\Fragments\Microsoft.WSL" -Filter *.json -ErrorAction SilentlyContinue | ForEach-Object { ((Get-Content $_.FullName -Raw | ConvertFrom-Json).profiles.name) -join '+' }) -join ', '))

    $other = $there | Where-Object { $_ -ne 'Debian' } | Select-Object -First 1; $file = $first['Debian']; $neighbour = Note $other
    Part 'A Linux in use' {
        foreach ($name in $there) {
            $info = New-Object Diagnostics.ProcessStartInfo 'wsl.exe', "-d $name --cd / --exec sleep 900"; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
            $works = [Diagnostics.Process]::Start($info); Start-Sleep 3
            $r = App "uses $name"; Is "$name says what runs in it" ($r.Text -match '(?m)^  program  sleep  /  since' -and ($r.Text -split "`n" | Where-Object { $_ -match '^  program' }).Count -eq 1) ($r.Text + $r.Wrong)
            $r = App "copy $name $name-x --folder=$root\$name-x"; Is "$name in use is not stopped" ($r.Wrong -match 'in-use' -and !$works.HasExited) $r.Wrong
            $null = App 'give-up last'
            $r = App 'ends'; Is "$name is named among what ends with WSL" ($r.Text -match "(?m)^$([regex]::Escape($name))\s*$" -and $r.Text -match 'program  sleep') $r.Text
            if ($name -eq 'Debian') { $r = App "backup $name --to=$back --close"; Is 'with a yes to it the backup is made' ($r.Code -eq 0 -and $works.HasExited) $r.Wrong }
            if (!$works.HasExited) { $works.Kill() }; $null = Wsl "--terminate $name"
        }
    }

    Part 'Backups by themselves, started by Windows' {
        function Mine { @(Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -Like 'WSL Manager backups*') }
        function Look($task, $endAt = $null) {
            Start-ScheduledTask $task; Start-Sleep 1
            for ($i = 0; $i -lt 600; $i++) {
                if ("$((Get-ScheduledTask $task).State)" -ne 'Running') { break }
                if ($endAt -and (& $endAt)) { Stop-ScheduledTask $task; $endAt = $null; Say '      ended in the middle' }
                Start-Sleep -Milliseconds 200
            }
            (Get-ScheduledTaskInfo $task).LastTaskResult
        }
        function Made { @(Get-ChildItem "$back\Debian-*.tar.gz" | Sort-Object Name | ForEach-Object Name) }
        function PlanFile { (Get-ChildItem "$root\App\Data\Plans" -Filter *.json | Select-Object -First 1).FullName }
        # As if this much time had passed.
        function Earlier($what, $days) { $file = PlanFile; $text = [IO.File]::ReadAllText($file) -replace "(`"$what`": `")[^`"]+", ('${1}' + (Get-Date).AddDays(-$days).ToString('s')); [IO.File]::WriteAllText($file, $text, $utf8) }
        $null = Wsl '--terminate Debian'
        $own = Made
        $r = App "plan Debian daily --to=$back --keep=1"
        $task = @(Mine); Is 'one task, with normal rights' ($r.Code -eq 0 -and $task.Count -eq 1 -and "$($task[0].Principal.RunLevel)" -eq 'Limited') "$($task.Count) $($r.Wrong)"
        $name = $task[0].TaskName
        Say "      $name, next at $((Get-ScheduledTaskInfo $name).NextRunTime), $($task[0].Actions[0].Execute) $($task[0].Actions[0].Arguments), ends $($task[0].Triggers[0].EndBoundary)"
        $code = Look $name; Is 'on its first day none is due' ($code -eq 0 -and (Made).Count -eq $own.Count) "exit $code"
        Earlier 'Since' 3
        $info = New-Object Diagnostics.ProcessStartInfo 'wsl.exe', '-d Debian --cd / --exec sleep 900'; $info.UseShellExecute = $false; $info.CreateNoWindow = $true
        $works = [Diagnostics.Process]::Start($info); Start-Sleep 3
        $code = Look $name; Is 'in use it waits, and what runs goes on' ($code -eq 0 -and (Made).Count -eq $own.Count -and !$works.HasExited -and (Get-Content (PlanFile) -Raw) -match '"WaitsSince": "') "exit $code"
        $works.Kill(); $null = Wsl '--terminate Debian'
        $code = Look $name { Test-Path "$back\Debian-*.unfinished" }; Say "      exit $code, unfinished files $(Left)"
        $code = Look $name; $first1 = @(Made | Where-Object { $own -notcontains $_ })
        Is 'ended by Windows in the middle, the next look finishes it' ($code -eq 0 -and $first1.Count -eq 1 -and (Left) -eq 0) "exit $code, $($first1 -join ', ')"
        Earlier 'Last' 1
        $code = Look $name; $second1 = @(Made | Where-Object { $own -notcontains $_ })
        Is 'the next day the new one takes the place of its own older one' ($code -eq 0 -and $second1.Count -eq 1 -and $second1[0] -ne $first1[0]) "exit $code, $($second1 -join ', ')"
        Is 'what the person made is there still' (@($own | Where-Object { !(Test-Path "$back\$_") -or !(Test-Path "$back\$_.json") }).Count -eq 0)
        $null = App 'plans'
        $r = App 'plan Debian never'; Is 'turned off, the task is gone and the backup stays' ($r.Code -eq 0 -and (Mine).Count -eq 0 -and (Test-Path "$back\$($second1[0])") -and !(PlanFile)) $r.Wrong
    }

    Part 'The program is killed, then goes on or is given up' {
        $null = App "backup Debian --to=$back" 'save +Running +[1-9]'
        Start-Sleep 1; Say "      commands of Windows left: $((Get-Process wsl -ErrorAction SilentlyContinue).Count), unfinished files $(Left)"
        $null = App 'jobs'
        $r = App 'continue last'; Is 'a killed backup goes on' ($r.Code -eq 0 -and (Left) -eq 0)
        $null = App "restore $file Third --folder=$root\Third" 'create +Running +[1-9]'
        Start-Sleep 1; Values 'Third'; $null = App 'jobs'
        $r = App 'continue last'; Is 'a killed restore goes on' ($r.Code -eq 0 -and (Note 'Third') -eq 'good') (Note 'Third')
        $null = App "restore $file Fourth --folder=$root\Fourth" 'create +Running +[1-9]'
        $r = App 'give-up last'; Is 'a killed restore is given up, nothing is left' ($r.Code -eq 0 -and !(Key 'Fourth') -and !(Test-Path "$root\Fourth"))
        $null = App "install ubuntu Fifth --folder=$root\Fifth --user=alex --sudo=free" 'create +Running'
        Start-Sleep 1; Values 'Fifth'
        $r = App 'continue last'; Is 'a killed installation goes on' ($r.Code -eq 0 -and (Wsl '-d Fifth --exec id -un') -eq 'alex')
    }

    Part 'WSL is shut down from outside' {
        $r = App "backup $other --to=$back" 'save +Running +[1-9]' 'wsl.exe --shutdown'; Is 'a backup survives wsl --shutdown' ($r.Code -eq 0) $r.Wrong
        $r = App "restore $file Sixth --folder=$root\Sixth" 'create +Running +[1-9]' 'wsl.exe --shutdown'; Is 'a restore survives wsl --shutdown' ($r.Code -eq 0) $r.Wrong
    }

    Part 'Folder names in Linux' {
        foreach ($name in $there) {
            $null = Wsl "-d $name -u root --exec sh -c `"mkdir -p /old-disk /old-files; echo mine >/old-files/a; sync`""
            $r = App "names $name /old-files"
            if ($r.Wrong -match 'tool-missing') { Say "      $name has no Python"; Is "$name says that Python is missing" ((Wsl "-d $name --exec sh -c `"command -v python3 || echo none`"") -eq 'none'); continue }
            Is "$name shows the empty folder and the one with files" ($r.Text -match 'left +probable +/old-disk' -and $r.Text -match 'files +probable +/old-files') ($r.Text -replace '\s+', ' ')
            $r = App "free-name $name /old-files"; Is "$name keeps the folder with files" ($r.Code -eq 1 -and (Wsl "-d $name --exec cat /old-files/a") -eq 'mine')
            $r = App "free-name $name /old-disk"; Is "$name frees the empty one" ($r.Code -eq 0 -and (Wsl "-d $name --exec sh -c `"test -e /old-disk || echo gone`"") -eq 'gone') ($r.Text + $r.Wrong)
        }
    }

    Part 'Who can open and administer it' {
        foreach ($name in $there) {
            $r = App "access $name"
            Is "$name lists its login: free, without a password" ($r.Text -match 'login +alex +default +password none +administers free') ($r.Text -replace '\s+', ' ')
            $r = App "sudo $name alex asks"; Is "$name wants a password before it asks for one" ($r.Wrong -match 'password-missing')
            $r = App "password $name alex" $null $null "Trial-1234`nTrial-1234`n"; Is "$name takes a password that is typed in Linux" ($r.Code -eq 0) ($r.Text + $r.Wrong)
            $r = App "sudo $name alex asks"; Is "$name asks from now on" ($r.Code -eq 0 -and $r.Text -match 'password set +administers asks') ($r.Text + $r.Wrong)
            Is "$name refuses sudo without the password" ((Wsl "-d $name --exec sh -c `"sudo -n id -un 2>/dev/null || echo refused`"") -eq 'refused')
            $r = Run 'wsl.exe' "-d $name --exec sh -c `"echo Trial-1234 | sudo -S -k -p '' id -un`""; Is "$name takes the password" ($r.Text.Trim() -eq 'root') ("exit $($r.Code) [" + $r.Text + '] ' + $r.Wrong)
            if ($r.Text.Trim() -ne 'root') { Say ('      again: ' + (Run 'wsl.exe' "-d $name --exec sh -c `"echo Trial-1234 | sudo -S -k -p '' id -un; echo exit `$?`"").Text); Say ('      ' + (Run 'wsl.exe' "-d $name -u root --exec sh -c `"passwd -S alex; journalctl -n 12 --no-pager -t sudo; cat /etc/pam.d/sudo`"").Text) }
            $r = App "sudo $name alex free"; Is "$name is free again" ($r.Code -eq 0 -and (Wsl "-d $name --exec sudo -n id -un") -eq 'root') ($r.Text + $r.Wrong)
        }
    }

    Part 'What must not work' {
        $r = App "remove $other --name=Cent"; Is 'a wrong name is refused' ($r.Code -eq 1 -and (Key $other))
        Set-Content "$root\Third\my notes.txt" 'mine'
        $r = App 'remove Third --name=third'; Is 'other files stop the removal' ($r.Wrong -match 'other-files' -and (Note 'Third') -eq 'good')
        $r = App 'give-up last'; Remove-Item "$root\Third\my notes.txt"
        $bytes = [IO.File]::ReadAllBytes($file); $bytes[[int]($bytes.Length / 2)] = $bytes[[int]($bytes.Length / 2)] -bxor 1; [IO.File]::WriteAllBytes("$back\broken.tar.gz", $bytes); Copy-Item "$file.json" "$back\broken.tar.gz.json"
        $r = App "restore $back\broken.tar.gz Broken --folder=$root\Broken"; Is 'a damaged backup is refused' ($r.Wrong -match 'backup-damaged')
        $r = App 'give-up last'; Is 'nothing of it is left' (!(Key 'Broken') -and !(Test-Path "$root\Broken"))
    }

    Part 'Moved, copied, made smaller' {
        $disks = Get-PSDrive -PSProvider FileSystem | ForEach-Object { "$($_.Name): $([int]($_.Free / 1GB)) GB" }; Say "      drives: $($disks -join ', ')"
        foreach ($name in $full) {
            # Its own note, so that this part says the same when one before it ended early.
            Write-Note $name 'good'
            $r = App "move $name --folder=$root\Moved\$name"
            Is "$name is in the new folder and starts" ($r.Code -eq 0 -and (Test-Path "$root\Moved\$name\ext4.vhdx") -and (Note $name) -eq 'good' -and !(Test-Path "$root\$name-new")) ($r.Wrong + (Note $name))
            Values $name
            $link = (Key $name).GetValue('ShortcutPath'); if ($link) { $icon = (New-Object -ComObject WScript.Shell).CreateShortcut($link).IconLocation; Is "$name has its picture in the Start menu" ($icon -like "$root\Moved\$name\shortcut.ico*") $icon }
            $r = App "copy $name $name-3 --folder=$root\$name-3"
            Is "$name-3 is a second one with the same note and login" ($r.Code -eq 0 -and (Note "$name-3") -eq 'good' -and (Wsl "-d $name-3 --exec id -un") -eq 'alex') ($r.Wrong + (Note "$name-3"))
            Is "$name and its copy run at the same time" ((Wsl "-d $name --exec id -un") -eq 'alex' -and (Wsl "--list --running --quiet") -match "$name-3")
            $null = Wsl "-d $name-3 --exec sh -c `"head -c 400000000 /dev/urandom >~/big; sync; rm ~/big; sync`""
            $size = (Get-Item "$root\$name-3\ext4.vhdx").Length
            $r = App "shrink $name-3 --clean"; $now = (Get-Item "$root\$name-3\ext4.vhdx").Length
            Is "$name-3 is smaller and starts" ($r.Code -eq 0 -and $now -lt $size -and (Note "$name-3") -eq 'good') $r.Wrong
            Say ('      from {0:0} MB to {1:0} MB' -f ($size / 1MB), ($now / 1MB))
        }
        $name = $full | Select-Object -First 1
        $null = App "copy $name Seventh --folder=$root\Seventh" 'copy +Running +[1-9]'
        $r = App 'continue last'; Is 'a killed copy goes on' ($r.Code -eq 0 -and (Note 'Seventh') -eq 'good') $r.Wrong
        $r = App 'remove Seventh --name=Seventh'; Is 'the copy is gone, the first one is there' ($r.Code -eq 0 -and !(Test-Path "$root\Seventh") -and (Note $name) -eq 'good')
    }

    Part 'A disk that is missing' {
        $lost = "$($full | Select-Object -First 1)-3"; $there1 = "$root\Elsewhere\deep\$lost"; $there2 = "$root\Elsewhere\$lost"
        $r = App "disk-id $root\$lost\ext4.vhdx"; Is 'the ID of a disk is known while WSL holds it' ($r.Text -match 'from Windows [0-9a-f]{8}-') $r.Text
        function Away($from, $to) { $null = Wsl "--terminate $lost"; $null = Wsl "--manage $lost --compact"; foreach ($try in 1..20) { try { Move-Item $from $to -ErrorAction Stop; break } catch { Start-Sleep 1 } }; Is "the folder of $lost lies in another place" (Test-Path "$to\ext4.vhdx") }
        $null = App 'list'; New-Item -ItemType Directory "$root\Elsewhere\deep" -Force | Out-Null; Away "$root\$lost" $there1
        $r = App 'list'; Is "$lost misses its disk" ($r.Text -match "$([regex]::Escape($lost)) +disk missing") $r.Text
        $r = App "check $lost"; Is 'the check names it as the cause' ($r.Text -match 'WRONG +disks disk-missing') $r.Text
        $r = App "find-disk $lost"; Is 'its disk is known again by the ID in its file' ($r.Text -match '(?m)^same .*Elsewhere') ($r.Text + $r.Wrong)
        $r = App "use-disk $lost $there1\ext4.vhdx"; Is "$lost starts from there with its note" ($r.Code -eq 0 -and (Note $lost) -eq 'good') ($r.Wrong + (Note $lost))
        Values $lost
        Away $there1 $there2
        $r = App "take-off $lost --name=$lost"; Is "$lost is off the list and its disk is there" ($r.Code -eq 0 -and !(Key $lost) -and (Test-Path "$there2\ext4.vhdx")) $r.Wrong
        Is 'nothing of it is left in the Start menu' ((StartMenu) -notmatch [regex]::Escape($lost)) (StartMenu)
        $r = App 'other-disks'; Is 'the disk without a Linux is found' ($r.Text -match [regex]::Escape("$there2\ext4.vhdx")) $r.Text
        $sum = (Get-FileHash "$there2\ext4.vhdx").Hash; $r = App "bring-disk $there2\ext4.vhdx Brought $root\Brought"
        Is 'a copy of it is on the list, and the disk itself is as before' ($r.Code -eq 0 -and (Note 'Brought') -eq 'good' -and (Test-Path "$root\Brought\ext4.vhdx") -and (Get-FileHash "$there2\ext4.vhdx").Hash -eq $sum) ($r.Wrong + (Note 'Brought'))
        $r = App "remove Brought --name=Brought"; Is 'the copy goes alone' ($r.Code -eq 0 -and !(Key 'Brought') -and !(Test-Path "$root\Brought\ext4.vhdx") -and (Test-Path "$there2\ext4.vhdx")) $r.Wrong
        $r = App "add-disk $there2\ext4.vhdx Again"; Is 'it is on the list again, with its note, and nothing was copied' ($r.Code -eq 0 -and (Note 'Again') -eq 'good' -and (Test-Path "$there2\ext4.vhdx")) ($r.Wrong + (Note 'Again'))
        Values 'Again'
        New-Item -ItemType Directory "$root\Data" -Force | Out-Null; EmptyDisk "$root\Data\files.vhdx"
        $sum = (Get-FileHash "$root\Data\files.vhdx").Hash
        $r = App "add-disk $root\Data\files.vhdx Files"; Is 'a disk without a Linux is refused and not on the list' ($r.Code -ne 0 -and $r.Wrong -match 'not-linux|disk-damaged' -and !(Key 'Files')) $r.Wrong
        $null = App 'give-up last'; Say "      the file is $(if ((Get-FileHash "$root\Data\files.vhdx").Hash -eq $sum) { 'as before' } else { 'there, and something was written to it' })"
    }

    Part 'A stick that goes away and comes back' {
        $sticks = "$root\Stick"
        function Did { if (Test-Path "$sticks\done.txt") { @(Get-Content "$sticks\done.txt") } else { @() } }
        function Stick($want, [switch]$later) {
            $had = (Did).Count; [IO.File]::WriteAllText("$sticks\new.txt", $want); [IO.File]::Move("$sticks\new.txt", "$sticks\do.txt")
            if (!$later) { foreach ($try in 1..300) { if ((Did).Count -gt $had) { break }; Start-Sleep -Milliseconds 100 } }
        }
        # In this test VM everything of WSL may end. So the disk on the stick is free, as after an evening without Linux.
        function PullOut { $null = Wsl '--shutdown'; Start-Sleep 1; Stick 'out' }
        function IdOf($file) { [regex]::Match((Run $app "disk-id $file").Text, 'in the file ([0-9a-f-]{36})').Groups[1].Value }
        Is 'two sticks are ready' ((Did) -match 'ready') ((Did) -join '; ')
        # Most sticks have a simpler file system. There a file keeps no number, so it is known by the moment when it was made.
        Stick 'in B'; Stick 'simple'; Is 'the stick has exFAT' ((Get-Volume S).FileSystem -eq 'exFAT') ((Did)[-1])
        $r = App 'backup Debian --to=S:\Backups' 'read +Running'; $r = App 'give-up last'
        Is 'a backup that was given up leaves nothing on it' ($r.Code -eq 0 -and !(Get-ChildItem 'S:\Backups' -ErrorAction SilentlyContinue)) ($r.Wrong + ((Get-ChildItem 'S:\Backups' -ErrorAction SilentlyContinue).Name -join ', '))
        $r = App 'backup Debian --to=S:\Backups' 'read +Running'; $r = App 'continue last'; $made = @((Get-ChildItem 'S:\Backups').Name)
        Is 'a backup that was cut is finished on it' ($r.Code -eq 0 -and $made.Count -eq 2 -and !($made -match 'unfinished')) ($r.Wrong + ($made -join ', '))
        # Which number Windows gives a file here, before and after a new name, and when the stick was out. NTFS beside it.
        foreach ($where in 'S:', $root) {
            Set-Content "$where\one.txt" 'one'; Set-Content "$where\two.txt" 'two'; $before = (& fsutil.exe file queryfileid "$where\one.txt") -join ' '
            Rename-Item "$where\one.txt" 'another, longer name for the same file.txt'; $after = (& fsutil.exe file queryfileid "$where\another, longer name for the same file.txt") -join ' '
            Say "      number of a file on ${where} $before | after a new name: $after"
        }
        $r = App 'saved Debian'; Is 'the backup on the stick is on the list' ($r.Text -match 'there +S:\\Backups') $r.Text
        Stick 'out'; $r = App 'saved Debian'; Is 'it is named while the stick is out' ($r.Text -match 'drive away +S:\\Backups' -and $r.Text -match 'there +C:') $r.Text
        Stick 'in B'; $again = (& fsutil.exe file queryfileid 'S:\another, longer name for the same file.txt') -join ' '; Say "      and when the stick was out and in again: $again"
        $r = App 'saved Debian'; Is 'it is there again with its stick' ($r.Text -match 'there +S:\\Backups') $r.Text
        Stick 'out'

        Stick 'in A'; Is 'stick A is in' (Test-Path 'S:\') ((Did)[-1])
        $r = App "copy Debian OnStick --folder=S:\Linux\OnStick"; Is 'a Linux lies on the stick' ($r.Code -eq 0 -and (Note 'OnStick') -eq 'good') $r.Wrong
        if (!(Key 'OnStick')) { Say '      without it nothing below would prove anything'; return }
        $null = Wsl "--import docker-desktop S:\Docker $($first['Debian'])"; Is 'one with the name of Docker Desktop too' ([bool](Key 'docker-desktop'))
        $null = App 'list'

        # The drive comes back at another moment each time. Windows must never find its disk to delete.
        $during = 0; $off = 0; $kept = 0
        foreach ($wait in 0, 200, 500, 800, 1100, 1500, 2000, 2600) {
            foreach ($one in @('OnStick', 'S:\Linux\OnStick'), @('docker-desktop', 'S:\Docker')) {
                $name, $folder = $one
                if ($name -eq 'docker-desktop' -and $wait -notin 200, 800, 1500) { continue }
                PullOut
                if (Test-Path "$folder\ext4.vhdx") { Is "the stick is out before $name" $false; continue }
                Stick "in A $wait" -later
                $r = App "take-off $name --name=$name"; $ended = Get-Date
                foreach ($try in 1..100) { if (Test-Path "$folder\ext4.vhdx") { break }; Start-Sleep -Milliseconds 100 }
                $came = [datetime]::ParseExact(((Did)[-1] -split ' ')[0], 'HH:mm:ss.fff', $null)
                if ($came -lt $ended) { $during++ }
                Is "$name, back after $wait ms: its disk is there" ((Get-Item "$folder\ext4.vhdx" -ErrorAction SilentlyContinue).Length -gt 100MB) (Did)[-1]
                if (Key $name) { $kept++; $null = App 'give-up last' } else { $off++; if ($name -eq 'docker-desktop') { $null = Wsl "--import-in-place $name $folder\ext4.vhdx" } else { $r = App "add-disk $folder\ext4.vhdx $name" } }
                Is "$name works from it again" ((Wsl "-d $name --exec cat /etc/wsl.conf") -match 'alex') ($r.Wrong)
            }
        }
        Say "      the stick came back during $during of 11, $off came off the list, $kept stayed"
        Is 'it came back in the middle, more than once' ($during -gt 1)

        # Its drive goes away while it moves to another one.
        $r = App "move OnStick --folder=$root\FromStick" 'read +Running' "echo out>$sticks\do.txt"
        Is 'a move ends without the old drive' ($r.Code -eq 0 -and (Note 'OnStick') -eq 'good' -and (Key 'OnStick').GetValue('BasePath') -match 'FromStick') $r.Wrong
        Stick 'in A'; Is 'the old disk stays on it, and nobody deletes it later' (Test-Path 'S:\Linux\OnStick\ext4.vhdx')

        # Another stick with the same letter and the same folders.
        $r = App "copy OnStick Third2 --folder=S:\Linux\Third2" 'copy +Running +[1-9]'; Is 'the copy to the stick was cut' $r.Did
        PullOut; Stick 'in B'; $null = New-Item -ItemType Directory 'S:\Linux\Third2' -Force
        foreach ($file in 'ext4.vhdx', 'ext4.vhdx.unfinished', 'wsl-manager.json') { [IO.File]::WriteAllText("S:\Linux\Third2\$file", 'of somebody else') }
        $r = App 'continue last'; Is 'it does not go on with the wrong stick' ($r.Code -ne 0 -and $r.Wrong -match 'drive-gone') $r.Wrong
        $null = App 'give-up last'
        Is 'nothing on the wrong stick changed' (@('ext4.vhdx', 'ext4.vhdx.unfinished', 'wsl-manager.json' | Where-Object { (Get-Content "S:\Linux\Third2\$_" -Raw -ErrorAction SilentlyContinue) -eq 'of somebody else' }).Count -eq 3) ((Get-ChildItem 'S:\Linux\Third2' -ErrorAction SilentlyContinue).Name -join ', ')

        # The right stick, and somebody put files of their own under the names of the job.
        PullOut; Stick 'in A'
        $mine = 'S:\Linux\Third3'; $r = App "copy OnStick Third3 --folder=$mine" 'login +Running'; Is 'the copy was cut when its disk had its name' ($r.Did -and (Test-Path "$mine\ext4.vhdx")) $r.Wrong
        PullOut; Stick 'in A'; $null = New-Item -ItemType Directory 'S:\Kept' -Force
        foreach ($file in 'ext4.vhdx', 'wsl-manager.json') { Move-Item "$mine\$file" "S:\Kept\$file"; [IO.File]::WriteAllText("$mine\$file", 'of somebody else') }
        function Foreign { @('ext4.vhdx', 'wsl-manager.json' | Where-Object { (Get-Content "$mine\$_" -Raw -ErrorAction SilentlyContinue) -eq 'of somebody else' }).Count -eq 2 }
        $r = App 'continue last'; Is 'it does not take the file of somebody else for its own' ($r.Code -ne 0 -and (Foreign)) $r.Wrong
        $r = App 'give-up last'; Is 'giving up leaves it there, and the entry is gone' ($r.Code -eq 0 -and (Foreign) -and !(Key 'Third3')) $r.Wrong
        Is 'the disk of the job, which lies elsewhere now, is there too' (Test-Path 'S:\Kept\ext4.vhdx')
        $r = App 'remove OnStick --name=OnStick'; Is 'the moved one goes' ($r.Code -eq 0 -and !(Key 'OnStick')) $r.Wrong
        $null = Wsl '--unregister docker-desktop'; PullOut
    }

    Part 'What Windows needs for the same alone' {
        $big = if ($there -contains 'Ubuntu-26.04') { 'Ubuntu-26.04' } else { $other }
        $null = Wsl "--terminate $big"
        $r = Run 'wsl.exe' "--export $big $root\plain.tar" $null 400; Say ('      export of {0} to a plain file: {1:0.0} s, {2:0} MB, exit {3}' -f $big, $r.Seconds, ((Get-Item "$root\plain.tar").Length / 1MB), $r.Code)
        $r = Run 'wsl.exe' "--import Plain $root\Plain $root\plain.tar" $null 400; Say ('      import of the plain file: {0:0.0} s, exit {1}' -f $r.Seconds, $r.Code)
        $null = Wsl '--unregister Plain'
        Remove-Item "$root\plain.*"
    }

    Part 'Files out of a backup' {
        $r = App "files $file"; Is 'it shows the folder of the person' ($r.Code -eq 0 -and $r.Text -match 'home/alex/') $r.Text; $r.Text -split "`n" | Select-Object -First 6 | ForEach-Object { Say "      $_" }
        $r = App "take-out $file $root\Taken home/alex etc usr/share/doc"; $all = @(Get-ChildItem "$root\Taken" -Recurse -File -ErrorAction SilentlyContinue)
        Is 'the files are in a new folder of Windows' ($r.Code -eq 0 -and (Test-Path "$root\Taken\alex") -and (Get-Content "$root\Taken\etc\wsl.conf" -Raw) -match 'alex') ($r.Text + $r.Wrong)
        $r = App "put-back $other $file Back home/alex etc/shadow"; $put = Wsl "-d $other --exec sh -c `"cat ~/Back/alex/note; stat -c '%a %U' ~/Back ~/Back/shadow; ls -A ~ | grep -c unfinished`""
        Is 'single files are back in the Linux itself, only for its login' ($r.Code -eq 0 -and $put -match 'good' -and $put -match '700 alex' -and $put -notmatch 'root' -and $put -match '(?m)^0\s*$') ($r.Text + $r.Wrong + $put)
        Say ('      {0} files, {1:0} MB' -f $all.Count, (($all | Measure-Object Length -Sum).Sum / 1MB))
    }

    Part 'A backup that Windows made' {
        $clock2 = [Diagnostics.Stopwatch]::StartNew(); $made = (Run 'wsl.exe' "--export Debian $root\made.tar.xz --format tar.xz" $null 600).Text; Say ('      Windows packed it in {0:0} s' -f $clock2.Elapsed.TotalSeconds); $kind = if (Test-Path "$root\made.tar.xz") { 'tar.xz' } else { 'tar' }
        if ($kind -eq 'tar') { Say "      no tar.xz: $made"; $null = Wsl "--export Debian $root\made.tar" }
        $r = App "restore $root\made.$kind Made --folder=$root\Made"; Is "a file of wsl --export ($kind) becomes a Linux with its login" ($r.Code -eq 0 -and (Note 'Made') -eq (Note 'Debian')) ($r.Text + $r.Wrong)
        Values 'Made'
        Remove-Item "$root\made.*"
    }

    Part 'Remove' {
        New-Item -ItemType Directory "$root\Third-beside" -Force | Out-Null; Set-Content "$root\Third-beside\keep.txt" 'keep'
        foreach ($name in @(@('Third', 'Fifth', 'Sixth', 'Again', 'Made') + @($full | ForEach-Object { "$_-2"; "$_-3" }) | Where-Object { Key $_ })) { $r = App "remove $name --name=$name"; Is "$name is gone" ($r.Code -eq 0 -and !(Key $name) -and !(Test-Path "$root\$name")) }
        Is 'the folder beside it is there' (Test-Path "$root\Third-beside\keep.txt")
        Is 'the neighbour is as before' ((Note $other) -eq $neighbour)
        $null = App 'list'; Get-Content ('{0}\part-{1:00}.txt' -f $here, $script:part) | Select-Object -First 8 | ForEach-Object { Say "      $_" }
        $null = App 'check'; Get-Content ('{0}\part-{1:00}.txt' -f $here, $script:part) | Select-Object -First 16 | ForEach-Object { Say "      $_" }
        Say "      Start menu: $(StartMenu)"
    }
    Say "END $good good, $bad wrong"
} catch { Say "STOPPED: $_ $($_.ScriptStackTrace)" }
finally { $journal.Close(); Set-Content "$here\finished.txt" (Get-Date) }
