param([string]$part)
$called = $part
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# Uses the real window like a person: it reads what stands there and presses buttons by their names.
$ErrorActionPreference = 'Stop'; $trial = 'C:\Trial'; $out = "$trial\Out"; $place = "$trial\App"; $app = "$place\WSL Manager.exe"; $clock = [Diagnostics.Stopwatch]::StartNew()
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type -Namespace Try -Name Screen -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'; $null = [Try.Screen]::SetProcessDPIAware()
$A = [Windows.Automation.AutomationElement]; $T = [Windows.Automation.TreeScope]
# It writes only into the report. A line that also went to the output became part of what a function gives back, and a list with a line and a "no" in it counts as a yes.
function Say($text) { Note ('{0,6:0.0} {1}' -f $clock.Elapsed.TotalSeconds, $text) }
# shown.ps1 reads the report while this script writes it. Add-Content fails as long as somebody reads, and because the word about it failed too, a whole part once ended in silence.
function Note($line) {
    for ($try = 1; ; $try++) {
        try {
            $to = New-Object IO.StreamWriter((New-Object IO.FileStream "$out\report.txt", 'Append', 'Write', 'ReadWrite'), (New-Object Text.UTF8Encoding $false))
            try { $to.WriteLine($line) } finally { $to.Dispose() }
            return
        } catch { if ($try -ge 50) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
# A failed point keeps what stood on the screen and which window had the keyboard. A menu closes when another window comes to the front, and later nobody could tell.
$script:wrong = 0
function Is($what, $good, $more = '') {
    # Should a function ever give back more than its answer, the answer is the last of it.
    if ($good -is [array] -and $good.Count -gt 1 -and $good[-1] -is [bool]) { $good = $good[-1] }
    Say "$(if ($good) { '  good  ' } else { '  WRONG ' }) $what$(if (!$good) { "  $more" })"
    if ($good -or ++$script:wrong -gt 25) { return }
    try { $has = $A::FocusedElement.Current; Say "        picture wrong-$script:wrong, the keyboard is in $((Get-Process -Id $has.ProcessId -ErrorAction SilentlyContinue).ProcessName) on '$($has.Name)'"; Picture "wrong-$script:wrong" } catch { Say "        no picture: $($_.Exception.Message)" }
}
function Window { $p = Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1; if ($p) { $A::FromHandle($p.MainWindowHandle) } }
# A menu is a window of its own, so all windows of the program are looked through.
# What lies below the edge counts only when nothing else has the name, because a person scrolls to it.
function Named($name) { $one = Visible $name; if (!$one) { $one = Visible $name $true }; $one }
function Visible($name, $below = $false) {
    foreach ($p in @(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) {
        foreach ($w in $A::RootElement.FindAll($T::Children, (New-Object Windows.Automation.PropertyCondition $A::ProcessIdProperty, $p.Id))) {
            $all = @($w.FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition))
            # An open panel lies over the page, and a question over that. A person presses what is on top.
            $panels = @($all | Where-Object { $_.Current.ClassName -like '*Panel' -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Group -and !$_.Current.IsOffscreen }); [array]::Reverse($panels)
            foreach ($place in @($panels) + $w) {
                $inside = if ($place -eq $w) { $all } else { @($place.FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition)) }
                # The same words can stand on a button, in it as plain text, and in a line of the list. Only what a person can press or fill in counts.
                foreach ($one in $inside) {
                    if (($one.Current.Name -replace [char]0xA0, ' ') -notlike $name -or !$one.Current.IsEnabled -or ($one.Current.IsOffscreen -and !$below) -or $one.Current.ControlType -in [Windows.Automation.ControlType]::Text, [Windows.Automation.ControlType]::DataItem) { continue }
                    $can = @($one.GetSupportedPatterns() | ForEach-Object ProgrammaticName)
                    if ($can -match '^(Invoke|Toggle|ExpandCollapse|SelectionItem|Value)Pattern') { return $one }
                }
            }
        }
    }
}
function Texts { $w = Window; if ($w) { @($w.FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name -replace [char]0xA0, ' ' } | Where-Object { $_ } | Select-Object -Unique) } }
# By a part of its words, because numbers in them change.
# After a button that was not there nothing can come of it, so the wait is short.
$script:missed = $false
# Whoever reads the report while a part waits sees for what, and what the app shows meanwhile.
function Waiting($what, $from, $seconds) {
    $gone = $clock.Elapsed.TotalSeconds - $from; if ($gone -lt $script:tell) { return }; $script:tell = $gone + 240
    Say "      waits since $([int]$gone) s, at most $([int]$seconds) s, for: $what. Now: $(@(@(try { Texts } catch { }) -match '\d ?%|\d [MG]B| of \d|Step \d|minute|second' | Select-Object -First 3) -join ' / ')"
}
# The end of a long job in the app: its good words, or that it failed. Then nothing more comes, and the words of Linux behind "Show details" are gone with the next job. So they go into the report.
function Ends($words, $seconds) {
    $script:tell = 45; $from = $clock.Elapsed.TotalSeconds; $till = $from + $(if ($script:missed) { 15 } else { $seconds })
    while ($clock.Elapsed.TotalSeconds -lt $till) {
        $now = @(try { Texts } catch { })
        if ($now -like "*$words*") { return $true }
        if ($now -like 'Failed*' -and $now -like 'Show details*') { Press 'Show details'; Start-Sleep 2; Say "      details: $((Texts) -join ' | ')"; return $false }
        Waiting $words $from $seconds; Start-Sleep 1
    }
    return $false
}
function Until($words, $seconds) {
    if ($script:missed) { $seconds = [Math]::Min($seconds, 15) }
    $script:tell = 45; $from = $clock.Elapsed.TotalSeconds; $till = $from + $seconds
    while ($clock.Elapsed.TotalSeconds -lt $till) { try { $now = @(Texts); if (Free $now) { $now = @(Texts) }; if ($now -like "*$words*") { return $true } } catch { }; Waiting $words $from $seconds; Start-Sleep -Milliseconds 400 }
    return $false
}
# An error that nobody expected has a window of its own over everything. It is a fault in itself, and all that comes next needs the window behind it.
# So every press and every wait notes it, with its cause from the log, and closes it. The test never goes on behind it. True when there was one.
$script:errors = 0
function Free($texts) {
    if (!(@($texts) -like '*Something went wrong*')) { return $false }
    $script:errors++
    if ($script:errors -le 5) { Picture "error-$script:errors"; Is 'the program works without an unexpected error' $false ((@(Log) -match 'Unexpected error' | Select-Object -Last 1) -join '') }
    $title = (Window).FindFirst($T::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'Something went wrong')))
    $up = [Windows.Automation.TreeWalker]::ControlViewWalker; $around = $title
    while ($around -and $around.Current.ControlType -ne [Windows.Automation.ControlType]::Window) { $around = $up.GetParent($around) }
    $go = if ($around) { $around.FindFirst($T::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'Continue'))) }
    $how = $null; if ($go -and $go.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$how)) { $how.Invoke() }
    Start-Sleep 1; return $true
}
function Picture($name) {
    $b = [Windows.Forms.Screen]::PrimaryScreen.Bounds; $image = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($image)
    $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $image.Save("$out\$name.png"); $g.Dispose(); $image.Dispose()
}
function Press($name, [switch]$isMaybe) {
    # A page that Linux fills has its buttons a moment later. A person waits for them too.
    $till = $clock.Elapsed.TotalSeconds + $(if ($script:missed -or $isMaybe) { 3 } else { 25 })
    do { $null = Free (Texts); $one = Named $name; if (!$one) { Start-Sleep -Milliseconds 400 } } while (!$one -and $clock.Elapsed.TotalSeconds -lt $till)
    # It was seen a moment ago and went by itself, because the press before it was enough. What has to be true afterwards is checked by itself.
    if (!$one -and $isMaybe) { Say "      $name went by itself"; return }
    $script:missed = !$one; if (!$one) { Is "there is a button '$name'" $false ((Texts) -join ' | '); return }
    $how = $null
    if ($one.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$how)) { $how.Invoke() } elseif ($one.TryGetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern, [ref]$how)) { $how.Select() }
    elseif ($one.TryGetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern, [ref]$how)) { $how.Expand() } elseif ($one.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$how)) { $how.Toggle() } else { $how = $null; Is "'$name' can be pressed" $false }
    Say "pressed $name"
}
# A question comes only when something is open. Whichever of the buttons is there is pressed.
function Answer([string[]]$names, $seconds = 20) {
    $till = $clock.Elapsed.TotalSeconds + $seconds
    while ($clock.Elapsed.TotalSeconds -lt $till) { $null = Free (Texts); foreach ($name in $names) { if (Named $name) { Press $name; return $name } }; Start-Sleep -Milliseconds 400 }
    Is "one of '$($names -join "', '")' is there" $false ((Texts) -join ' | ')
}
# The same for a question that comes only when something is open: without it there is nothing to answer.
function Maybe([string[]]$names, $seconds = 6) {
    $till = $clock.Elapsed.TotalSeconds + $seconds
    while ($clock.Elapsed.TotalSeconds -lt $till) { $null = Free (Texts); foreach ($name in $names) { if (Visible $name) { Press $name -isMaybe; return } }; Start-Sleep -Milliseconds 400 }
}
# What a program of Windows says, also about a mistake.
function Told([scriptblock]$do) { $ErrorActionPreference = 'Continue'; $env:WSL_UTF8 = '1'; (& $do 2>&1 | Out-String).Trim() -replace '\s+', ' ' }
function InLinux($command) { $ErrorActionPreference = 'Continue'; $env:WSL_UTF8 = '1'; (& wsl.exe -d Debian --exec sh -c $command 2>&1 | Out-String).Trim() }
function Entry { Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object DistributionName -eq 'Debian' }
# What an earlier part left open would hide the next one. A program that ended is a fault of its own and is started again.
function Home2 {
    if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Is 'the program is still there' $false; Start-Process $app; $null = Until 'Settings' 60 }
    for ($i = 0; $i -lt 3 -and (Free (Texts)); $i++) { }
    foreach ($name in 'Cancel', 'Not now', 'Close the panel', 'Back') { if (Named $name) { Press $name; Start-Sleep 1 } }
}
# A job that failed keeps its Linux until somebody answers it, and then every later point would fail too. So the test answers as a person would, and says it.
function Unblock { for ($i = 0; $i -lt 5; $i++) { $now = @(Texts); if (!($now -like 'Attention*') -or !(Named 'Leave it')) { return }; Say "      an open job is left: $(@($now -like 'Attention*')[0])"; Press 'Leave it'; Start-Sleep 8; Home2 } }
# What a script says in Linux and the number with which it ends, kept beside the app. The app deletes the folder of the script, but a second name keeps both files.
$keeper = @'
rm -rf /tmp/kept /run/kept; mkdir -p /tmp/kept /run/kept; touch /run/kept/on
while [ -e /run/kept/on ]; do
  for dir in /tmp/wsl-manager.* /run/wsl-manager.*; do
    [ -e "$dir/said" ] || continue
    name=$(dirname "$dir")/kept/$(basename "$dir"); [ -e "$name.said" ] && continue
    # The script has made the first file itself. The other one has to belong to the same login, or the script could not write into it.
    : >"$name.code"; chown --reference="$dir/said" "$name.code"; ln "$name.code" "$dir/code" 2>/dev/null || ln -f "$dir/code" "$name.code"; ln "$dir/said" "$name.said"
  done
  sleep 0.05
done
'@
function Root($script) { $ErrorActionPreference = 'Continue'; $env:WSL_UTF8 = '1'; $text = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($script -replace "`r", ''))); (& wsl.exe -d Debian -u root --exec sh -c "echo $text | base64 -d | sh" 2>&1 | Out-String).Trim() }
function AsLogin($script) { $text = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($script -replace "`r", ''))); InLinux "echo $text | base64 -d | sh" }
function Keep-Words { $text = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($keeper -replace "`r", ''))); Start-Process wsl.exe "-d Debian -u root --exec sh -c `"echo $text | base64 -d | sh`"" -WindowStyle Hidden; for ($i = 0; $i -lt 30 -and (Root 'ls /run/kept/on') -ne '/run/kept/on'; $i++) { Start-Sleep 1 } }
function Kept-Words { $script:kept = $said = Root 'rm -f /run/kept/on; for f in $(ls -tr /tmp/kept/*.said /run/kept/*.said 2>/dev/null); do echo "=== $f, it ended with: $(cat "${f%.said}.code")"; tail -n 25 "$f" | cut -c1-300; done'; Say "      Linux itself said:"; $said -split "`n" | ForEach-Object { Say "        $_" } }
# only.txt can name the parts of a job that are wanted, one in a line, and only-PART.txt those of one job. Without them all run.
$script:only = @(Get-Content "$trial\only-$part.txt", "$trial\only.txt" -ErrorAction SilentlyContinue)
# "trial" tries the newest points of this script once on a small Debian, so that a slip shows in minutes and not after hours.
if ($called -eq 'trial') { $part = 'last'; $script:only = 'The words of Linux are kept', 'A wait without its words is wrong', 'Open work is answered', 'Two backups', 'Backups in another folder', 'Disks that nobody can read' }
# "held-again" repeats the points of "held" that only-held-again.txt names, or all without that file, after the whole part has ended.
if ($called -match '-again\d*$') { $part = $called -replace '-again\d*$'; $script:only = @(Get-Content "$trial\only-$called.txt" -ErrorAction SilentlyContinue) }
# "guard" repeats the folder that Windows protects. "guard-copy" does it with a program that Windows cannot know: the same one with one byte more at its end. Only when Windows trusts the real one is it needed, and the report says so.
if ($called -like 'guard*') { $part = 'newer'; $script:only = @('A folder that Windows protects') }
if ($called -eq 'guard-copy') {
    Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2; Copy-Item -LiteralPath $app "$trial\kept.exe" -Force
    $to = [IO.File]::Open($app, 'Append'); $to.WriteByte(0); $to.Dispose()
    $was = [IO.File]::ReadAllBytes("$trial\kept.exe"); $now = [IO.File]::ReadAllBytes($app); $sum = [Security.Cryptography.SHA256]::Create()
    Is 'the copy is the program and one byte' ($now.Length -eq $was.Length + 1 -and [BitConverter]::ToString($sum.ComputeHash($now, 0, $was.Length)) -eq [BitConverter]::ToString($sum.ComputeHash($was)))
    Say "      the program $((Get-FileHash -LiteralPath "$trial\kept.exe").Hash.ToLower()), the copy $((Get-FileHash -LiteralPath $app).Hash.ToLower())"
    Begin-App
}
# A step begins only when the work of the one before has ended, also after a wrong point. Otherwise it meets a busy Linux, and what is good in it proves nothing. Work that was cut off waits for an answer and does not run. The list says nothing about an automatic backup, so its note tells it.
function Settled {
    $from = $clock.Elapsed.TotalSeconds; $script:tell = 45
    while ((Get-Process 'WSL Manager' -ErrorAction SilentlyContinue) -and (@(try { Texts } catch { }) -match '(^|\s)In progress' -or @(Automatic | Where-Object State -notin 'Done', 'GivenUp', 'Failed'))) { if ($clock.Elapsed.TotalSeconds -gt $from + 3600) { return $false }; Waiting 'the end of the work of the step before' $from 3600; Start-Sleep 1 }
    $gone = [int]($clock.Elapsed.TotalSeconds - $from); if ($gone -gt 2) { Say "      the work of the step before ended after $gone s more" }; $true
}
# How long the app reads a backup, and what the computer does meanwhile. So a slow check is called slow and not broken.
function Watched($words) {
    $from = $clock.Elapsed.TotalSeconds; $was = @{}; Get-Process | ForEach-Object { $was[$_.Id] = $_.CPU }; $told = $from
    while ($clock.Elapsed.TotalSeconds -lt $from + 3600) {
        $now = @(try { Texts } catch { }); if ($now -like "*$words*") { Say "      ended $([int]($clock.Elapsed.TotalSeconds - $from)) s after the start of the watch"; return $true }
        if ($now -like 'Failed*') { return $false }
        if ($clock.Elapsed.TotalSeconds -gt $told + 20) {
            $gone = $clock.Elapsed.TotalSeconds - $told; $told = $clock.Elapsed.TotalSeconds; $busy = Get-Process | ForEach-Object { [pscustomobject]@{ N = $_.Name; C = ($_.CPU - $was[$_.Id]) / $gone; I = $_.Id; T = $_.CPU } } | Sort-Object C -Descending; $busy | ForEach-Object { $was[$_.I] = $_.T }
            Say "      $([int]($told - $from)) s, $(@($now -like '*In progress*')[0]); processor $((Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average) %: $((($busy | Select-Object -First 5) | ForEach-Object { "$($_.N) $([math]::Round($_.C, 2))" }) -join ', ')"
        }
        Start-Sleep 1
    }
    $false
}
function Part($name, [scriptblock]$do) { if ($only -and $name -notin $only) { return }; Say "== $name"; $script:missed = $false; try { if (!(Settled)) { Is 'the work of the step before has ended' $false ((Texts) -join ' | '); return }; Home2; if ($part -eq 'newer') { Unblock }; $script:missed = $false; & $do } catch { Is $name $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)" } }
# A row of the settings with a list to choose from.
function Choose($row, $item) {
    $all = @((Window).FindAll($T::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ComboBox)))); $box = $all | Where-Object { $_.Current.Name -like "$row*" } | Select-Object -First 1; if (!$box) { Is "there is a list '$row'" $false (($all | ForEach-Object { $_.Current.Name }) -join ', '); return }
    $box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 1
    $all = @($box.FindAll($T::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)))); $one = $all | Where-Object { $_.Current.Name -like "$item*" } | Select-Object -First 1; if (!$one) { Is "'$row' offers '$item'" $false (($all | ForEach-Object { $_.Current.Name }) -join ', '); return }
    $one.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1; $box.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Say "chose $item for $row"
}
function Menu($linux, $item) { Press "More for $linux"; Start-Sleep 1; Press $item; Start-Sleep 2 }
function Once { @((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\RunOnce' -ErrorAction SilentlyContinue).PSObject.Properties | Where-Object Name -Like 'WSL Manager*') }
function Boot { (Get-CimInstance Win32_OperatingSystem).LastBootUpTime.ToFileTime() }
function Log { Get-Content "$place\Data\log.txt" -ErrorAction SilentlyContinue }
function Fill($name, $text) { $box = Named $name; if ($box) { $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($text); Start-Sleep 1 } else { Is "there is a field '$name'" $false ((Texts) -join ' | ') } }
function Kill-App { Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2; Say 'the program was killed' }
# The window opens before Windows has said what is there. Whoever looks while the list still says "Checking" finds neither a Linux nor a question, and "nothing is open" would be good without a reason.
function Begin-App {
    Start-Process $app; $null = Until 'Settings' 60; Start-Sleep 5; $from = $clock.Elapsed.TotalSeconds
    while (@(Texts) -contains 'Checking' -and $clock.Elapsed.TotalSeconds -lt $from + 120) { Start-Sleep 1 }
    $gone = [int]($clock.Elapsed.TotalSeconds - $from); if ($gone -gt 1) { Say "      the list was read $gone s after that$(if (@(Texts) -contains 'Checking') { ', and it still says Checking' })" }; Start-Sleep 1
}
# When the test connects its stick, Windows asks what to do with it, and that question keeps the keyboard. Nothing here is about it.
if (!(Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers')) { $null = New-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers' }; Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\AutoplayHandlers' DisableAutoplay 1 -Type DWord
# allow.ps1 has the rights that a person doesn't have here. It does what the name of a file says, as long as the file is there.
function Switch-On($file, $seconds = 90) { New-Item -ItemType File "$out\$file" -Force | Out-Null; for ($i = 0; $i -lt $seconds -and !(Test-Path "$out\$file.on"); $i++) { Start-Sleep 1 } }
# Windows says that it protects a folder before it does. This program is one that Windows doesn't let in, so its own try shows it.
function Refused($folder) { try { [IO.File]::WriteAllText("$folder\probe.txt", 'x'); [IO.File]::Delete("$folder\probe.txt"); $false } catch { $true } }
function Switch-Off($file) { Remove-Item "$out\$file" -ErrorAction SilentlyContinue; for ($i = 0; $i -lt 90 -and (Test-Path "$out\$file.on"); $i++) { Start-Sleep 1 } }
# The page of an earlier job can have a button with the same name as an item of a menu, and it lies on top. "Close" alone would also be the button of the window.
function Close-Panel {
    foreach ($panel in @((Window).FindAll($T::Descendants, [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.ClassName -like '*Panel' -and $_.Current.ControlType -eq [Windows.Automation.ControlType]::Group -and !$_.Current.IsOffscreen })) {
        foreach ($name in 'Close', 'Back') { $one = $panel.FindFirst($T::Descendants, (New-Object Windows.Automation.PropertyCondition $A::NameProperty, $name)); $how = $null; if ($one -and $one.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$how)) { $how.Invoke(); Start-Sleep 1; break } }
    }
}
# The automatic backup, and the messages of Windows about it.
function Plan { Get-ChildItem "$place\Data\Linux\Plans" -Filter *.json | Select-Object -First 1 }
# The host sets the clock of the VM. So the plan, its last backup and its last trouble get older, and the clock stays. One that was made today would keep the next one away until tomorrow.
function Due { $f = (Plan).FullName; [IO.File]::WriteAllText($f, ((Get-Content $f -Raw) -replace '("(Since|Last|WaitsSince)": *)"[^"]*"', '$1"2026-12-01T00:00:00"')) }
# The automatic backups as their notes tell them, the oldest first.
function Automatic { @(Get-ChildItem "$place\Data\Linux\Jobs" -Filter *.json -ErrorAction SilentlyContinue | ForEach-Object { try { Get-Content $_.FullName -Raw | ConvertFrom-Json } catch { } } | Where-Object { $_.Kind -eq 'backup' -and $_.Plan.due } | Sort-Object { ([datetime]$_.Begun).ToUniversalTime() }) }
function Told-By($note) { if (!$note) { return 'no note' }; "$($note.Id) $($note.State) $($note.ProblemCode), begun $(([datetime]$note.Begun).ToUniversalTime().ToString('HH:mm:ss')) UTC, $((@($note.Steps.PSObject.Properties | ForEach-Object { "$($_.Name)=$($_.Value)" })) -join ' ')" }
# Until an automatic backup is there that was not there before.
function New-Automatic($known, $seconds = 60) { $till = $clock.Elapsed.TotalSeconds + $seconds; do { $one = Automatic | Where-Object Id -notin $known | Select-Object -Last 1; if ($one) { return $one }; Start-Sleep -Milliseconds 500 } while ($clock.Elapsed.TotalSeconds -lt $till) }
# A task of Windows that makes a backup takes as long as the backup.
function Task-Ends($name, $seconds = 1800) { $script:tell = 45; $from = $clock.Elapsed.TotalSeconds; Start-Sleep 3; while ($clock.Elapsed.TotalSeconds -lt $from + $seconds -and (Get-ScheduledTask $name).State -eq 'Running') { Waiting "the end of the task '$name' of Windows" $from $seconds; Start-Sleep 1 } }
function Run-Task {
    # Its name lies beside the plan. Two copies of the app have one each.
    $null = & wsl.exe --terminate Debian; Start-Sleep 9; $task = Get-ScheduledTask "$(Get-Content "$place\Data\Linux\Plans\task.txt")".Trim()
    Start-ScheduledTask $task.TaskName; Task-Ends $task.TaskName
    Say "      it ended with $((Get-ScheduledTaskInfo $task.TaskName).LastTaskResult). Plan: $((Get-Content (Plan).FullName -Raw) -replace '\s+', ' ')"
}
$null = [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime]
function Toasts { @([Windows.UI.Notifications.ToastNotificationManager]::History.GetHistory('JSY.WSLManager') | ForEach-Object { $_.Content.GetXml() }) }
function Goes-To($folder) { Close-Panel; Press 'Linux'; Menu 'Debian' 'Backups and details'; Press 'Automatic backup*'; $null = Until 'How often' 15; Fill '*Where to*' $folder; Start-Sleep 3; $null = Answer 'Turn it on', 'Save'; Start-Sleep 5; Is "the plan goes to $folder" ((Get-Content (Plan).FullName -Raw) -like "*$($folder.Replace('\', '\\'))*") (Get-Content (Plan).FullName -Raw); Close-Panel }
# allow.ps1 asks Windows which files these programs wrote since the beginning. After many hours that log is long, and reading it takes minutes.
function Written([string[]]$programs) {
    Set-Content "$out\programs.txt" $programs -Encoding UTF8; Remove-Item "$out\written.txt" -ErrorAction SilentlyContinue; Switch-On 'written' 900; Switch-Off 'written'
    @(Get-Content "$out\written.txt" -Encoding UTF8 -ErrorAction SilentlyContinue)
}
function Only-Data($folder, [string[]]$files) {
    Say "      it wrote $($files.Count) files, $(@($files -like "$folder\Data*").Count) of them in Data"; $else = @($files | Where-Object { $_ -notlike "$folder\Data*" }); $else | Select-Object -First 60 | ForEach-Object { Say "      outside: $_" }
    Is 'Windows has written down what the app wrote' ($files.Count -gt 0)
    # Windows itself keeps a list of used files and folders in the program that opens its dialogs.
    # "Keep Linux running" changes the settings of WSL, which WSL reads only in the folder of the person. Windows exchanges two files at once only on the same drive, so the new one lies beside the old one for a moment. Only this one name counts, and none of them may stay.
    $home0 = $env:USERPROFILE; $beside = @($else | Where-Object { $_ -match ('^' + [regex]::Escape("$home0\.wslconfig") + '(\.[0-9a-f]{32}\.tmp)?$') })
    $rest = @($else | Where-Object { $_ -notin $beside -and !($beside -and $_ -eq $home0) -and $_ -notlike '*\AppData\*\Microsoft\Windows\*' })
    Is 'the app writes only into Data' ($rest.Count -eq 0) (@($rest | Select-Object -First 5) -join ', ')
    $left = @(Get-ChildItem $home0 -Force -Filter '.wslconfig.*' -ErrorAction SilentlyContinue); Is 'nothing is left beside the settings of WSL' ($left.Count -eq 0) ($left.Name -join ', ')
}
# The state right after the first Linux. The first call keeps it, and each later one brings it back: only Debian, small, without a backup or a plan. So no block of parts leans on the one before.
function To-Start {
    $kept = "$trial\Start"; $config = "$env:USERPROFILE\.wslconfig"; $linux = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss'
    Kill-App; $null = & wsl.exe --shutdown; Start-Sleep 9; $disk = "$((Entry).BasePath -replace '^\\\\\?\\', '')\ext4.vhdx"
    if (!(Test-Path "$kept\whole")) {
        Remove-Item $kept -Recurse -Force -ErrorAction SilentlyContinue; $null = New-Item -ItemType Directory $kept; Copy-Item $disk "$kept\ext4.vhdx"; Copy-Item "$place\Data" "$kept\Data" -Recurse; Set-Content "$kept\where.txt" $disk
        if (Test-Path $config) { Copy-Item $config "$kept\wslconfig" }; New-Item -ItemType File "$kept\whole" | Out-Null; Say "      kept: $disk, $([math]::Round((Get-Item $disk).Length / 1MB)) MB"
    } else {
        $first = Get-Content "$kept\where.txt"
        if ($disk -ne $first) {
            # A part before moved it. Windows itself brings it back, so that the state is the same again.
            Remove-Item $first -Force -ErrorAction SilentlyContinue; $told = Told { & wsl.exe --manage Debian --move (Split-Path $first) }; $disk = "$((Entry).BasePath -replace '^\\\\\?\\', '')\ext4.vhdx"
            Say "      Debian was moved back to $disk`: $told"; if ($disk -ne $first) { throw "Debian lies in $disk and not where it was at the beginning." }
        }
        Copy-Item "$place\Data" "$out\data-before-$called" -Recurse -Force -Exclude '*.wsl', '*.lock' -ErrorAction SilentlyContinue
        foreach ($one in @(Get-ChildItem $linux | Get-ItemProperty | Where-Object { $_.DistributionName -and $_.DistributionName -ne 'Debian' })) { $null = & wsl.exe --unregister $one.DistributionName }
        $null = & wsl.exe --shutdown; Start-Sleep 9
        Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -Like 'WSL Manager*' | Unregister-ScheduledTask -Confirm:$false
        for ($i = 1; ; $i++) { try { Copy-Item "$kept\ext4.vhdx" $disk -Force; break } catch { if ($i -ge 20) { throw }; Start-Sleep 3 } }
        Remove-Item "$place\Data" -Recurse -Force; Copy-Item "$kept\Data" "$place\Data" -Recurse
        Remove-Item 'C:\Copies', 'C:\Safe' -Recurse -Force -ErrorAction SilentlyContinue
        Get-ChildItem 'C:\Linux' | Where-Object FullName -ne (Split-Path $disk) | Remove-Item -Recurse -Force; Get-ChildItem 'E:\' | Remove-Item -Recurse -Force
        Remove-Item $config -Force -ErrorAction SilentlyContinue; if (Test-Path "$kept\wslconfig") { Copy-Item "$kept\wslconfig" $config }; $null = & wsl.exe --set-default Debian
        Is 'only Debian is there, as after its installation' (@(Get-ChildItem $linux | Get-ItemProperty | Where-Object DistributionName).Count -eq 1 -and (InLinux 'ls -A ~ | grep -c -e note -e shop -e large') -eq '0') "$((& wsl.exe --list --verbose | Out-String) -replace '\s+', ' ') $(InLinux 'ls -A ~')"
    }
    Begin-App; Is 'the list has it' (Until 'Your Linux works' 40) ((Texts) -join ' | '); Press 'Open'; Start-Sleep 8
}
try {
    if ($called -eq 'trial') {
        To-Start
        Part 'The words of Linux are kept' {
            Keep-Words; $wrote = AsLogin 'd=/tmp/wsl-manager.trial; mkdir $d; : >$d/said && sleep 1; echo "a word of Linux" >>$d/said; echo 7 >$d/code && echo written; rm -r $d'; Kept-Words; Is 'its words and its number are there' ($kept -match '(?s)ended with: 7.*a word of Linux') $kept
            Is 'and the script of the login could write them' ($wrote -eq 'written') $wrote
        }
        # Every long wait writes notices, and none of them may turn a "no" into a yes.
        Part 'A wait without its words is wrong' {
            $first = Until 'words that nobody wrote' 50; $second = Ends 'words that nobody wrote' 50; Is 'both waits say no' ($first -is [bool] -and !$first -and $second -is [bool] -and !$second) "$first / $second"
        }
        Part 'Open work is answered' {
            Menu 'Debian' 'Make a copy*'; Press 'Make the copy'; Maybe 'Close them and copy' 6; Start-Sleep 3; Kill-App; Begin-App; $asks = Until 'Attention' 60; Is 'the open copy asks' ($asks -and [bool](Named 'Leave it')) ((Texts) -join ' | '); Unblock; Is 'after the answer nothing is open' (!(@(Texts) -like 'Attention*')) ((Texts) -join ' | ')
        }
        Part 'Two backups' {
            foreach ($i in 1, 2) { Home2; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; for ($n = 0; $n -lt 300 -and @(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -lt $i; $n++) { Start-Sleep 1 }; Is "backup $i is there" ((Ends 'is backed up' 120) -and @(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -eq $i) ((Texts) -join ' | '); Start-Sleep 3 }
        }
    }
    if ($part -like 'start-*') { To-Start }
    elseif ($part -eq 'before') {
        $begun = $clock.Elapsed.TotalSeconds; Start-Process $app
        Is 'the form for the first Linux is there' (Until 'Install Ubuntu' 40) ((Texts) -join ' | '); Say "after $([math]::Round($clock.Elapsed.TotalSeconds - $begun, 1)) s"
        Picture '1-form'
        Is 'it says how much is downloaded' (Until 'to download' 20)
        Press 'Debian'; Is 'the button names what is chosen' (Until 'Install Debian' 5); Picture '2-debian'
        Say ((Texts) -join ' | ')
        Is 'the window has the normal rights of a person' (!([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))
        # While Windows asks, the screen belongs to the question and no picture can be taken.
        function Asked { $till = $clock.Elapsed.TotalSeconds + 90; while ($clock.Elapsed.TotalSeconds -lt $till) { if (Get-Process consent -ErrorAction SilentlyContinue) { return $true }; Start-Sleep -Milliseconds 300 }; return $false }
        function Wait-For($file, $seconds = 30) { $till = $clock.Elapsed.TotalSeconds + $seconds; while ($clock.Elapsed.TotalSeconds -lt $till -and !(Test-Path "$out\$file")) { Start-Sleep -Milliseconds 300 } }
        Press 'Install Debian'; Is 'Windows asks for permission' (Asked) ((Texts) -join ' | ')
        New-Item -ItemType File "$out\say-no" | Out-Null; Wait-For 'said-no'
        Is 'after a No it says so and what helps' (Until "didn't get your permission" 40) ((Texts) -join ' | '); Picture '3-no'; if (Named 'Show details') { Press 'Show details'; Start-Sleep 1; Say ((Texts) -join ' | ') }; Say ((Log | Select-Object -Last 4) -join "`n")
        Is 'after a No nothing was installed' (!(Get-Service vmcompute -ErrorAction SilentlyContinue)); Is 'and Windows opens nothing by itself' (@(Once).Count -eq 0)
        New-Item -ItemType File "$out\say-yes" | Out-Null; Wait-For 'said-yes'
        # Before WSL is there, Windows has no code for a missing connection, only a sentence in its own language.
        New-Item -ItemType File "$out\no-net" | Out-Null; Wait-For 'net-off' 60; $null = Answer 'Try again'; Is 'without a network it says so' (Until 'There is no internet connection' 90) ((Texts) -join ' | '); Picture '3-no-network'; Say ((Log | Select-Object -Last 1))
        New-Item -ItemType File "$out\net" | Out-Null; Wait-For 'net-on' 120
        $null = Answer 'Try again', 'Continue'; Start-Sleep 3; Picture '3-working'
        # The server of WSL is not always there. On 29 December 2026 it answered "Gateway timeout (504)". A person then waits a little and presses again.
        $tries = 1; $till = $clock.Elapsed.TotalSeconds + 900
        while ($clock.Elapsed.TotalSeconds -lt $till) {
            $said = (Texts) -join ' | '
            if ($said -like '*Windows needs a restart*') { break }
            if ($said -like '*Try again*' -and ($said -like "*isn't answering*" -or $said -like '*no internet*')) { Say "the server is away: $said"; Say ((Log | Select-Object -Last 1)); if ($tries -ge 6) { break }; Start-Sleep 90; $null = Answer 'Try again'; $tries++; Start-Sleep 5 }
            elseif ($said -like '*Try again*' -and $said -like '*Failed*') { break }
            Start-Sleep 2
        }
        Say "asked $tries times for WSL"
        Is 'it says that Windows needs a restart' (Until 'Windows needs a restart' 20) ((Texts) -join ' | '); Picture '4-restart'
        Is 'Windows opens it at the next login' (@(Once).Count -eq 1) ((Texts) -join ' | ')
        Press 'Later'; $till = $clock.Elapsed.TotalSeconds + 15
        while ($clock.Elapsed.TotalSeconds -lt $till -and (Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 300 }
        Is 'Later closes the window' (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue))
        $begun = $clock.Elapsed.TotalSeconds; Start-Process $app
        Is 'opened again without a restart it says the same' (Until 'Windows needs a restart' 60) ((Texts) -join ' | '); Say "after $([math]::Round($clock.Elapsed.TotalSeconds - $begun, 1)) s"; Picture '5-again'
        Is 'and Windows was not asked again for it' (@((Log) -match '--install --no-distribution').Count -eq 2 + $tries) ((Log | Select-Object -Last 12) -join "`n")
        New-Item -ItemType File "$out\before.done" | Out-Null
        for ($i = 0; $i -lt 240 -and !(Test-Path "$out\press"); $i++) { Start-Sleep 1 }
        Start-Sleep 6; Set-Content "$out\boot.txt" (Boot); Press 'Restart now'
    }
    elseif ($part -eq 'work') {
        # The window is still open, and so is the terminal that Open brought.
        Part 'Backup' {
            $null = InLinux 'echo good > ~/note'
            Is 'the window asks for the first backup' (Until 'has no backup yet' 20) ((Texts) -join ' | '); Press 'Back up Debian'
            $null = Until 'Back up Debian now' 15; Picture '10-backup-asks'; Say ((Texts) -join ' | ')
            Maybe 'Close them and back up' 15; Start-Sleep 3; Picture '11-backing-up'
            Is 'Debian is backed up' (Until 'Debian is backed up' 600) ((Texts) -join ' | '); Picture '12-backed-up'
            $files = @(Get-ChildItem 'E:\Linux' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue); Is 'the file lies on the other drive' ($files.Count -eq 1) ((Get-ChildItem 'E:\' -Recurse -Name) -join ', ')
        }
        Part 'Going back' {
            $null = InLinux 'echo changed > ~/note; echo new > ~/newer'
            Press 'More for Debian'; Start-Sleep 1; Picture '13-menu'; Press 'Backups and details'; Start-Sleep 3; Picture '14-details'; Say ((Texts) -join ' | ')
            Press 'Today at*'; Start-Sleep 1; Press 'Go back to this*'; $null = Until 'Go back to' 20; Start-Sleep 1; Picture '15-back-asks'; Say ((Texts) -join ' | ')
            $null = Answer 'Close them and go back', 'Go back'; Start-Sleep 5; Picture '16-going-back'
            Is 'Debian is as it was then' (Until 'The one of today is in the list of backups' 600) ((Texts) -join ' | '); Picture '17-went-back'
            Is 'the note is the one from the backup' ((InLinux 'cat ~/note; ls ~/newer 2>/dev/null') -eq 'good') (InLinux 'cat ~/note; ls -la ~')
            Is 'today was saved as well' (@(Get-ChildItem 'E:\Linux' -Filter 'Debian-*.tar.gz').Count -eq 2)
            Say "      it lies in $((Entry).BasePath)"
        }
        Part 'Moving' {
            $note = InLinux 'cat ~/note'
            Press 'More for Debian'; Start-Sleep 1; Press 'Move to another drive*'; Start-Sleep 2; Picture '18-move'; Say ((Texts) -join ' | ')
            Press 'Move to E:'; Start-Sleep 2; if (Named 'Close them and move') { Picture '19-move-asks'; Press 'Close them and move' }
            Is 'Debian works at its new place' (Until 'The old one is removed' 600) ((Texts) -join ' | '); Picture '20-moved'
            $now = Entry; Is 'its disk lies on the other drive' ($now.BasePath -like '*E:\Linux\Debian' -and (Test-Path 'E:\Linux\Debian\ext4.vhdx')) $now.BasePath
            Is 'its files are the same' ($note -and (InLinux 'cat ~/note') -eq $note) "$note, now $(InLinux 'cat ~/note')"
            Is 'nothing of it is left on C:' (!(Get-ChildItem 'C:\Linux' -Recurse -Filter '*.vhdx' -ErrorAction SilentlyContinue)) ((Get-ChildItem 'C:\Linux' -Recurse -Name) -join ', ')
        }
        Say "      program: $([math]::Round((Get-Process 'WSL Manager').WorkingSet64 / 1MB)) MB, wrong lines in the log: $(@((Log) -match 'Error|Exception').Count)"
    }
    elseif ($part -eq 'three') {
        foreach ($one in @('Ubuntu', '*Ubuntu*'), @('CentOS Stream', '*CentOS*')) {
            Part "$($one[0]) through the window" {
                Press 'Install Linux*'; $null = Until 'Which Linux' 15; Start-Sleep 1; Press $one[0]; Start-Sleep 1; Picture "80-new-$($one[0])"
                if ($one[0] -like 'CentOS*') { Press 'Ask for a password before changes to the system' }
                Press 'Install *'; Start-Sleep 5; Picture "81-installing-$($one[0])"
                if ($one[0] -eq 'Ubuntu') {
                    # Halfway through, the person stops it and goes on.
                    Start-Sleep 12; $null = Answer 'Stop installing' 10; Maybe 'Stop', 'Stop installing' 3; Start-Sleep 4; Picture '82-stopped'; Say ((Texts) -join ' | '); $null = Answer 'Start again', 'Continue', 'Try again' 20
                }
                $isReady = Until 'is ready' 600; if ($one[0] -like 'CentOS*' -and !$isReady) { Is 'it asks for the password of the login' (Until 'Choose the password' 5) ((Texts) -join ' | ') }
                Is "$($one[0]) is installed" ($isReady -or (Until 'Choose the password' 2)) ((Texts) -join ' | '); Picture "83-done-$($one[0])"; Say ((Texts) -join ' | ')
                # A failure above stays one. Whether the person gets on from there is a question of its own, and the parts after this need the page closed.
                if (!$isReady -and (Named 'Try again')) { Press 'Try again'; Is 'after Try again it is installed' (Until 'is ready' 600) ((Texts) -join ' | '); Picture "83-again-$($one[0])" }
                if (Named 'Open the window of*') { Press 'Open the window of*'; Start-Sleep 7; foreach ($i in 1, 2) { [Windows.Forms.SendKeys]::SendWait('Trial-1234{ENTER}'); Start-Sleep 4 }; Is 'with the password it is ready' (Until 'is ready' 30) ((Texts) -join ' | '); Picture '84-password' }
                if (Named 'Show the list') { Press 'Show the list'; Start-Sleep 2 }; Picture "85-list-$($one[0])"
                $made = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object DistributionName -Like $one[1] | Select-Object -First 1
                Is 'Windows has it' ($null -ne $made); if ($made) { $env:WSL_UTF8 = '1'; $said = (& wsl.exe -d $made.DistributionName --exec sh -c '. /etc/os-release; echo $PRETTY_NAME; id -un; sudo -n id -un 2>/dev/null || echo sudo asks for a password' | Out-String); Say "      $($said -replace '\s+', ' ')"; $null = & wsl.exe --terminate $made.DistributionName }
            }
        }
        Say "      list: $((& wsl.exe --list --verbose | Out-String) -replace '\s+', ' ')"
    }
    elseif ($part -eq 'stops') {
        # The app puts a backup on the drive that the Linux is not on, so after a move it is the other one.
        function Backups($like = 'Debian-*.tar.gz') { @(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter $like -ErrorAction SilentlyContinue) }
        function Again { $at = $clock.Elapsed.TotalSeconds; Start-Process $app; $null = Until 'Settings' 60; Say "started again, $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s"; Start-Sleep 3 }
        $null = InLinux 'head -c 2500000000 /dev/urandom >~/large; echo good >~/note; sync'; $before = (Backups).Count
        Part 'A backup is stopped halfway' {
            Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; Start-Sleep 12; Picture '50-stop'; $null = Answer 'Stop backing up', 'Stop'; Maybe 'Stop', 'Stop backing up' 3
            Is 'it says what is true now' (Until 'Nothing was removed' 40) ((Texts) -join ' | '); Start-Sleep 2; Picture '51-stopped'
            Is 'no half backup is left' (!(Backups '*.unfinished') -and (Backups).Count -eq $before) ((Get-ChildItem 'C:\Linux', 'E:\Linux' -Name) -join ', '); $begun = Get-Date; $said = InLinux 'cat ~/note'; $first = $said
            while ($said -ne 'good' -and ((Get-Date) - $begun).TotalSeconds -lt 60) { Start-Sleep 1; $said = InLinux 'cat ~/note' }
            Is 'Debian works at once' ($first -eq 'good') "$first. After $([int]((Get-Date) - $begun).TotalSeconds) s: $said"
        }
        Part 'A copy is stopped halfway' {
            $list = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss'; $had = @(Get-ChildItem $list -Name).Count; Menu 'Debian' 'Make a copy*'; Press 'Make the copy'; Maybe 'Close them and copy' 6; Start-Sleep 12; $null = Answer 'Stop copying', 'Stop'; Maybe 'Stop', 'Stop copying' 3
            Is 'it says what is true now' (Until 'as before' 40) ((Texts) -join ' | '); Picture '51-copy-stopped'; $begun = Get-Date; Is 'Debian works at once' ((InLinux 'cat ~/note') -eq 'good') "$(InLinux 'cat ~/note') after $([int]((Get-Date) - $begun).TotalSeconds) s"
            # While its page is open the list doesn't ask about it, and "Leave it" there belongs to another question.
            Close-Panel; Is 'the list offers the open copy' (Until "Debian isn't copied" 30) ((Texts) -join ' | '); $null = Answer 'Leave it' 20
            $till = $clock.Elapsed.TotalSeconds + 60; do { Start-Sleep 1; $said = (Texts) -join ' | ' } while ($said -like "*Debian isn't copied*" -and $clock.Elapsed.TotalSeconds -lt $till)
            Is 'after the answer nothing is open any more' ($said -notlike "*Debian isn't copied*") $said; $disks = @(Get-ChildItem 'C:\Linux', 'E:\Linux' -Recurse -Filter '*.vhdx*' -ErrorAction SilentlyContinue).FullName; Is 'no half copy is left' (@(Get-ChildItem $list -Name).Count -eq $had -and !($disks -like '*Debian-2*')) ($disks -join ', ')
        }
        # Health looks into every Linux, so it notices a job that goes on although it was stopped: "Debian is busy with something else".
        function Healthy($picture) { Press 'Health'; Start-Sleep 1; Press 'Check now'; Is 'everything works' (Until 'WSL works, from its disks to the internet' 200) ((Texts) -join ' | '); Picture $picture; Say ((Texts) -join ' | '); Press 'Linux' }
        Part 'Health after the stopped copy' { Healthy '52-health' }
        Part 'The program ends in the middle of a backup' {
            Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; Start-Sleep 12; Kill-App; Again; Picture '52-cut'; Say ((Texts) -join ' | ')
            Is 'the open backup is offered' (Until 'Debian has no new backup' 20) ((Texts) -join ' | '); $null = Answer 'Continue' 20; Is 'it goes on and ends well' (Ends 'Debian is backed up' 3600) ((Texts) -join ' | '); Is 'one more backup is there' ((Backups).Count -eq $before + 1) ((Backups).Name -join ', '); Picture '53-went-on'
        }
        Part 'The program ends in the middle of moving, and the person leaves it' {
            $was = (Entry).BasePath; Press 'Linux'; Menu 'Debian' 'Move to another drive*'; $null = Until 'Where to' 10; $target = if ($was -like '*E:*') { 'C:' } else { 'E:' }; Press "Move to $target"; Maybe 'Close them and move' 6
            Start-Sleep 6; Kill-App; $open = @(Get-ChildItem "$place\Data\Linux\Jobs" -Filter *.json | ForEach-Object { Get-Content $_.FullName -Raw | ConvertFrom-Json } | Where-Object { $_.State -notin 'Done', 'GivenUp' }); Is 'it is the move that was cut off' ($open.Count -eq 1 -and $open[0].Kind -eq 'move') (($open | ForEach-Object { "$($_.Kind) $($_.State)" }) -join ', '); Again; Picture '54-cut-move'; Say ((Texts) -join ' | '); $null = Answer 'Leave it' 20; Start-Sleep 8; Picture '55-left'
            Is 'Debian is at its old place and works' ((Entry).BasePath -eq $was -and (InLinux 'cat ~/note') -eq 'good') (Entry).BasePath
            Is 'no half copy is left' (@(Get-ChildItem 'C:\Linux', 'E:\Linux' -Recurse -Filter '*.vhdx' -ErrorAction SilentlyContinue | Where-Object FullName -Like '*Debian*').Count -le 1) ((Get-ChildItem 'C:\Linux', 'E:\Linux' -Recurse -Name -ErrorAction SilentlyContinue) -join ', ')
        }
        Part 'What must be refused' {
            Menu 'Debian' 'Make a copy*'; Press 'Change: Name*'; Start-Sleep 1; $box = Named '*Name in the list*'; if ($box) { $value = $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern); $value.SetValue('Debian'); Start-Sleep 1; Press 'Make the copy'; Is 'a name that is taken is refused' (Until 'There is a Linux with this name already' 5) ((Texts) -join ' | '); $value.SetValue('a b/c'); Start-Sleep 1; Press 'Make the copy'; Is 'a wrong name is refused' (Until 'Use letters, numbers' 5) } else { Is 'there is a field for the name' $false ((Texts) -join ' | ') }
            Picture '56-refused'
            $works = Start-Process wsl.exe '-d Debian --cd / --exec sleep 400' -PassThru -WindowStyle Hidden; Start-Sleep 4
            Menu 'Debian' 'Back up now'; Is 'it names what runs before anything closes' (Until 'sleep' 20) ((Texts) -join ' | '); Picture '57-in-use'; Press 'Cancel'; Start-Sleep 1; Is 'after Cancel it still runs' (!$works.HasExited); if (!$works.HasExited) { $works.Kill() }; $null = & wsl.exe --terminate Debian
        }
        # Only an interruption needs a backup that takes long.
        $null = InLinux 'rm -f ~/large; sync'
        Part 'Automatic backups' {
            Menu 'Debian' 'Backups and details'; Press 'Automatic backup*'; $null = Until 'How often' 15; Start-Sleep 1; Picture '58-plan'; Say ((Texts) -join ' | ')
            $box = Named '*Where to*'; if ($box) { $field = $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern); $usual = $field.Current.Value; $field.SetValue('D:\WSL backups'); Start-Sleep 3; Picture '58-plan-disc'; Say ('      with a drive for discs: ' + ((Texts) -join ' | ')); $field.SetValue($usual); Start-Sleep 2 }
            Press 'Turn it on'; Start-Sleep 5; Picture '59-plan-on'
            $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -Like 'WSL Manager*' | Select-Object -First 1; Is 'Windows starts it once an hour' ($null -ne $task)
            $plan = Get-ChildItem "$trial\App\Data\Linux\Plans" -Filter *.json | Select-Object -First 1; Say ('      ' + (Get-Content $plan.FullName -Raw))
            if ($task) { Kill-App; $null = & wsl.exe --terminate Debian; $have = (Backups).Count; Due
                Start-ScheduledTask $task.TaskName; Task-Ends $task.TaskName
                Is 'it ended without an error' ((Get-ScheduledTaskInfo $task.TaskName).LastTaskResult -eq 0) (Get-ScheduledTaskInfo $task.TaskName).LastTaskResult; Is 'it made a backup' ((Backups).Count -eq $have + 1) "$have before, now $((Backups).Count). The plan: $(Get-Content $plan.FullName -Raw)"; Again; Menu 'Debian' 'Backups and details'; Start-Sleep 2; Picture '60-plan-made'; Say ((Texts) -join ' | ') }
        }
        Part 'Leftover folders' {
            $null = & wsl.exe -d Debian -u root --exec mkdir -p /old-disk /old-files; $null = & wsl.exe -d Debian -u root --exec sh -c 'echo x >/old-files/letter'
            Menu 'Debian' 'Leftover folders*'; Start-Sleep 6; Picture '61-names'; Say ((Texts) -join ' | ')
            # A new Debian comes without Python, which looks for them. The panel offers it.
            if (Named 'Add Python') { Press 'Add Python'; Is 'Python is added' (Until 'The tools are there and work' 400) ((Texts) -join ' | '); Press 'Leftover folders*'; Start-Sleep 6; Picture '61-names-python'; Say ((Texts) -join ' | ') }
            $there = [bool](Named 'Another folder*'); Is 'a screen reader finds the button for another folder' $there ((Texts) -join ' | ')
            if ($there) { Press 'Another folder*'; Start-Sleep 1; $box = Named '*Folder in Linux*'; if ($box) { $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('/old-disk') }; Press 'Look at it'; Start-Sleep 6; Picture '62-names-other'; Say ((Texts) -join ' | ') }
            Press '/old-disk*'; Start-Sleep 1; Press 'Remove /old-disk'; Is 'the empty folder is removed' (Until 'folder was removed' 30) ((Texts) -join ' | '); Is 'only this one is gone' ((InLinux 'ls -d /old-disk /old-files 2>/dev/null') -eq '/old-files') (InLinux 'ls -d /old*')
        }
        Part 'A password' {
            Menu 'Debian' 'Backups and details'; Press 'Who can open it*'; $null = Until 'Logins' 40; $who = InLinux 'id -un'; Press "$who*"; Start-Sleep 1; Press 'Choose a password*'; Start-Sleep 6; Picture '63-password'
            foreach ($i in 1, 2) { [Windows.Forms.SendKeys]::SendWait('Trial-1234{ENTER}'); Start-Sleep 3 }
            Start-Sleep 4; Picture '64-password-set'; Is 'the login has a password' ((& wsl.exe -d Debian -u root --exec passwd -S $who | Out-String) -match "$who P ") (& wsl.exe -d Debian -u root --exec passwd -S $who | Out-String)
        }
        Part 'Its files in Windows Explorer' {
            Menu 'Debian' 'Its files in Windows Explorer'; $till = $clock.Elapsed.TotalSeconds + 60
            # Explorer takes its time at the first folder of a Linux, so its window is waited for and not a number of seconds.
            do { Start-Sleep 1; $open = @((New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.LocationURL }) } until ($open -match 'Debian' -or $clock.Elapsed.TotalSeconds -gt $till)
            Start-Sleep 1; Picture '65-explorer'; Is 'Windows shows them' ([bool]($open -match 'Debian')) ($open -join ', '); (New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.Quit() }
        }
        Part 'Developer tools' {
            # In a Linux that has no compiler yet. After the complete setup Debian has everything.
            $bare = @('Debian', 'Ubuntu', 'Debian-13') | Where-Object { (& wsl.exe -d $_ --exec sh -c 'command -v g++ || echo none' 2>$null | Out-String).Trim() -eq 'none' } | Select-Object -First 1; Say "      in $bare"
            function InBare($command) { (& wsl.exe -d $bare --exec sh -c $command 2>$null | Out-String).Trim() }
            Menu $bare 'Developer tools*'; Is 'the tools can be chosen' (Until 'Git' 60) ((Texts) -join ' | '); Start-Sleep 1; Picture '66-tools'; $git = InBare 'command -v git'
            $before = InBare 'cat /etc/wsl.conf | cksum; id'; if (!$git) { Press 'Git*' }; Press 'GCC*'; Start-Sleep 1; Press 'Add *'; Is 'the tools are there' (Until 'The tools are there and work' 400) ((Texts) -join ' | '); Picture '66-tools-done'
            Is 'Git and the compiler start, and nothing else came' ((InBare 'git --version >/dev/null && g++ --version >/dev/null && ! command -v node >/dev/null && echo good') -eq 'good') (InBare 'git --version; g++ --version; command -v node'); Is 'login and settings are as before' ((InBare 'cat /etc/wsl.conf | cksum; id') -eq $before)
        }
        Part 'A Linux that does not start' {
            # Without its shell no program of a person starts in it. A wrong login or shell in its settings stops nothing: WSL opens it as the administrator then.
            $note = InLinux 'cat ~/note'; $null = & wsl.exe -d Debian -u root --exec /usr/bin/mv /usr/bin/sh /usr/bin/sh.away; $null = & wsl.exe --terminate Debian; Start-Sleep 9
            Press 'Open'; Is 'the list says that it does not start' (Until "doesn't start" 40) ((Texts) -join ' | '); Picture '67-broken'
            Press 'Show why'; Start-Sleep 2; Picture '68-why'; Press 'Show what Linux says'; Start-Sleep 1; Say ((Texts) -join ' | ')
            Press 'End it and start again'; Is 'it says that it still does not start' (Until "still doesn't start" 90) ((Texts) -join ' | '); Picture '69-still'
            $null = & wsl.exe -d Debian -u root --exec /usr/bin/mv /usr/bin/sh.away /usr/bin/sh
            Press 'Try again'; Is 'after that it starts' (Until 'Debian starts again.' 90) ((Texts) -join ' | '); Picture '69-repaired'; Is 'its files are the same' ($note -and (InLinux 'cat ~/note') -eq $note)
        }
        # Two more ways in which a real disk fails, each in its own copy of Debian.
        function Spoil($name, $script) {
            $folder = "$trial\Broken\$name"; $null = New-Item -ItemType Directory -Force $folder; $null = & wsl.exe --terminate Debian; Start-Sleep 5
            Copy-Item (Join-Path ((Entry).BasePath -replace '^\\\\\?\\', '') 'ext4.vhdx') "$folder\ext4.vhdx" -Force; $null = & wsl.exe --import-in-place $name "$folder\ext4.vhdx"; $script | & wsl.exe -d $name -u root --cd / --exec sh; $null = & wsl.exe --terminate $name; Start-Sleep 3
        }
        Part 'A damaged disk' {
            Spoil 'Spoiled' 'sync; dd if=/dev/zero of=$(findmnt -no SOURCE /) bs=1024 seek=1 count=1 conv=fsync 2>/dev/null'
            Is 'the list has it' (Until 'Spoiled' 30) ((Texts) -join ' | '); Menu 'Spoiled' 'Its files in Windows Explorer'; Is 'the list says that its disk is damaged' (Until 'Its disk is damaged' 60) ((Texts) -join ' | '); Picture '74-damaged'
            Press 'Show why'; Start-Sleep 2; Picture '75-damaged-why'; Say ((Texts) -join ' | '); Press 'Try once more'; Is 'after another try it says the same' (Until "can't read this disk" 90) ((Texts) -join ' | '); Picture '76-damaged-again'
            $null = & wsl.exe --unregister Spoiled
        }
        Part 'Nothing can be saved in it' {
            Spoil 'Worn' 'sync; dd if=/dev/urandom of=$(findmnt -no SOURCE /) bs=4096 seek=1100 count=2000 conv=fsync 2>/dev/null'
            $null = & wsl.exe -d Worn -u root --exec touch /root/try; Is 'the list has it' (Until 'Worn' 30) ((Texts) -join ' | '); Menu 'Worn' 'Check whether*'; Is 'Health says it' (Until 'nothing can be saved in it' 120) ((Texts) -join ' | '); Picture '77-only-read'
            $null = & wsl.exe --unregister Worn; Press 'Linux'
        }
        Part 'With the keys alone' {
            $w = Window; $w.SetFocus(); Start-Sleep 1
            [Windows.Forms.SendKeys]::SendWait('{F1}'); Start-Sleep 3; Picture '70-help'; Is 'F1 opens the help' ((Texts) -join ' ' -match 'Help'); [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
            $row = Named "Debian $([char]0xB7) *"; $row.SetFocus(); Start-Sleep 1; Say "      the keys go to $($A::FocusedElement.Current.Name)"; [Windows.Forms.SendKeys]::SendWait('{DELETE}'); Start-Sleep 3; Picture '71-delete-key'; Is 'the Delete key asks first' (Until 'and everything in it is deleted' 10) ((Texts) -join ' | '); [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 2; Is 'Escape leaves everything' (!!(Entry))
        }
        Part 'In a folder where nobody may write' {
            Kill-App; if (Test-Path "$trial\Locked") { $null = & icacls.exe "$trial\Locked" /reset /T /C /Q; Remove-Item "$trial\Locked" -Recurse -Force }; $null = New-Item -ItemType Directory -Force "$trial\Locked"; Copy-Item "$trial\App\*" "$trial\Locked" -Recurse -Exclude 'Data'; $null = & icacls.exe "$trial\Locked" /deny "$($env:USERNAME):(OI)(CI)(WD,AD)"
            try { Start-Process "$trial\Locked\WSL Manager.exe" } catch { Is 'the locked copy starts' $false $_.Exception.Message }; Start-Sleep 12; Picture '72-locked'; Say ((Texts) -join ' | '); Is 'it opens and says that nothing is saved there' ((Texts) -join ' ' -match 'can be saved in the folder') ((Texts) -join ' | '); Is 'the list is there all the same' ([bool](Named 'Install Linux*') -and ((Texts) -join ' ') -match 'Debian') ((Texts) -join ' | ')
            Menu 'Debian' 'Back up now'; Is 'no work begins, and it says what helps' (Until 'move its folder' 30) ((Texts) -join ' | '); Picture '73-locked-work'; Kill-App; $null = & icacls.exe "$trial\Locked" /remove:d $env:USERNAME; $null = & icacls.exe "$trial\Locked" /reset /T /C /Q; Remove-Item "$trial\Locked" -Recurse -Force; Again
        }
        Part 'Health at the end' { Healthy '78-health' }
        Part 'Starting' { foreach ($i in 1, 2, 3) { Kill-App; Again }; Say "      memory $([math]::Round((Get-Process 'WSL Manager').WorkingSet64 / 1MB)) MB, the folder $([math]::Round((Get-ChildItem "$trial\App" -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)) MB" }
        Say "      wrong lines in the log: $(@((Log) -match 'Error|Exception|Unexpected').Count)"; (Log) -match 'Error|Exception|Unexpected' | Select-Object -First 20 | ForEach-Object { Say "      $_" }
    }
    elseif ($part -eq 'check') {
        # Reading a large backup can take longer than writing it. A person has to be able to end that at once, and nothing may be left half or changed. The times are for whoever makes it faster.
        function Found($like) { @(Get-ChildItem 'C:\', 'E:\' -Depth 2 -File -Filter $like -ErrorAction SilentlyContinue | Sort-Object LastWriteTime) }
        # The file is whole when it has not grown for five seconds while the job goes on. From then on it is read.
        function Is-Written { $size = -1; $same = 0; for ($i = 0; $i -lt 900; $i++) { $one = Found 'Debian-*.unfinished' | Select-Object -Last 1; $now = if ($one) { $to = [IO.File]::Open($one.FullName, 'Open', 'Read', 'ReadWrite,Delete'); $to.Length; $to.Dispose() } else { -1 }; $same = if ($now -gt 1GB -and $now -eq $size) { $same + 1 } else { 0 }; $size = $now; if ($same -ge 5) { return $true }; Start-Sleep 1 }; $false }
        if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Begin-App }
        $null = InLinux 'head -c 2500000000 /dev/urandom >~/large; echo good >~/note; sync'; $had = (Found 'Debian-*.tar.gz').Count
        Part 'A backup is stopped while it is checked' {
            Close-Panel; Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; $isWritten = Is-Written; Is 'the file is written and is read now' $isWritten; Picture '150-read'; Say ((Texts) -join ' | ')
            $at = $clock.Elapsed.TotalSeconds; $null = Answer 'Stop backing up', 'Stop'; Maybe 'Stop', 'Stop backing up' 2; Is 'it stops' (Until 'Nothing was removed' 60) ((Texts) -join ' | '); Say "      stopped $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s after the press"; Picture '151-stopped'
            # The file was written to its end, so it is kept and "Start again" has only to read it. It has no name of a backup. Whoever doesn't want it any more is asked at the next start and gets the room back.
            $kept = @(Found 'Debian-*.unfinished'); Is 'the written file is kept and is no backup yet' ($kept.Count -eq 1 -and $kept[0].Length -gt 1GB -and (Found 'Debian-*.tar.gz').Count -eq $had) ((Found 'Debian-*').FullName -join ', '); Is 'Debian works' ((InLinux 'cat ~/note') -eq 'good')
            Is 'the page offers to start again' ([bool](Named 'Start again')) ((Texts) -join ' | '); Close-Panel; Start-Sleep 5; Picture '151-closed'; Say ((Texts) -join ' | ')
            Kill-App; Begin-App; Is 'after a new start it is offered' (Until 'Debian has no new backup' 30) ((Texts) -join ' | '); Picture '151-offered'; Say ((Texts) -join ' | '); $null = Answer 'Leave it' 20; Start-Sleep 8; Picture '151-left'
            Is 'then nothing of it is left' (!(Found 'Debian-*.unfinished') -and (Found 'Debian-*.tar.gz').Count -eq $had) ((Found 'Debian-*').FullName -join ', ')
        }
        Part 'A check that was stopped goes on without writing again' {
            Close-Panel; Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; Is 'the file is written and is read now' (Is-Written); $null = Answer 'Stop backing up', 'Stop'; Maybe 'Stop', 'Stop backing up' 2; Is 'it stops' (Until 'Nothing was removed' 60) ((Texts) -join ' | ')
            $one = Found 'Debian-*.unfinished' | Select-Object -Last 1; $was = "$($one.Length) $($one.LastWriteTimeUtc.Ticks)"; $null = Answer 'Start again' 10; Is 'it is backed up' (Watched 'is backed up') ((Texts) -join ' | ')
            $now = Found 'Debian-*.tar.gz' | Select-Object -Last 1; Is 'it is the same file, with its name' ("$($now.Length) $($now.LastWriteTimeUtc.Ticks)" -eq $was -and !(Found 'Debian-*.unfinished') -and (Found 'Debian-*.tar.gz').Count -eq $had + 1) ((Found 'Debian-*').FullName -join ', ')
        }
        Part 'A large backup is made and checked' {
            $at = $clock.Elapsed.TotalSeconds; Close-Panel; Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; $null = Is-Written; $written = $clock.Elapsed.TotalSeconds - 5
            Is 'it is backed up' (Watched 'is backed up') ((Texts) -join ' | '); $one = Found 'Debian-*.tar.gz' | Select-Object -Last 1
            Say "      $($one.FullName), $([math]::Round($one.Length / 1MB)) MB: written in $([int]($written - $at)) s, checked in $([int]($clock.Elapsed.TotalSeconds - $written)) s, processor $((Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average) %"
        }
        Part 'The check of a backup is stopped' {
            $one = Found 'Debian-*.tar.gz' | Select-Object -Last 1; $was = "$($one.Length) $($one.LastWriteTimeUtc.Ticks)"
            Press 'Backups'; Start-Sleep 2; Press 'More for Debian*'; Start-Sleep 1; Press 'Check it now'; Start-Sleep 8; Picture '152-check'; $at = $clock.Elapsed.TotalSeconds; $null = Answer 'Stop checking', 'Stop'; Maybe 'Stop', 'Stop checking' 2
            Is 'it says that the backup is unchanged' (Until 'The backup is unchanged' 60) ((Texts) -join ' | '); Say "      stopped $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s after the press"; Picture '153-stopped'
            $one = Get-Item -LiteralPath $one.FullName; Is 'and so it is' ("$($one.Length) $($one.LastWriteTimeUtc.Ticks)" -eq $was)
        }
        # The same reading with the window open and with the window out of sight. When the second is much faster, the drawing costs the time and not the reading.
        foreach ($way in 'open', 'away') {
            Part "The whole check with the window $way" {
                Press 'Backups'; Start-Sleep 2; Press 'More for Debian*'; Start-Sleep 1; Press 'Check it now'; Start-Sleep 2
                $frame = $null; if ($way -eq 'away' -and (Window).TryGetCurrentPattern([Windows.Automation.WindowPattern]::Pattern, [ref]$frame)) { $frame.SetWindowVisualState('Minimized') }
                $from = $clock.Elapsed.TotalSeconds; $was = (Get-Process 'WSL Manager').CPU; while ($clock.Elapsed.TotalSeconds -lt $from + 3600) { $note = Get-ChildItem "$place\Data\Linux\Jobs" -Filter *.json | ForEach-Object { Get-Content $_.FullName -Raw | ConvertFrom-Json } | Where-Object Kind -eq 'check-backup' | Sort-Object Id | Select-Object -Last 1; if ($note.State -in 'Done', 'Failed') { break }; Start-Sleep 2 }
                Is 'the backup is whole' ($note.State -eq 'Done') "$($note.State) $($note.ProblemCode)"; Say "      $([int](([datetime]$note.Changed) - ([datetime]$note.Begun)).TotalSeconds) s, WSL Manager used the processor for $([int]((Get-Process 'WSL Manager').CPU - $was)) s"
                if ($frame) { $frame.SetWindowVisualState('Normal'); Start-Sleep 2 }
            }
        }
        $null = InLinux 'rm -f ~/large; sync'
    }
    elseif ($part -eq 'others') {
        function Disks { @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Select-Object DistributionName, BasePath) }
        Part 'A copy' {
            $had = @(Disks | ForEach-Object DistributionName); Menu 'Debian' 'Make a copy*'; Picture '30-copy'; Say ((Texts) -join ' | ')
            Press 'Make the copy'; Maybe 'Close them and copy' 6
            Is 'the copy is in the list' (Until 'is in the list and works' 200) ((Texts) -join ' | '); Picture '31-copied'
            $all = Disks; $script:second = $all.DistributionName | Where-Object { $_ -notin $had } | Select-Object -First 1; Is 'Windows has both' ($all.Count -eq $had.Count + 1) (($all | ForEach-Object { "$($_.DistributionName) $($_.BasePath)" }) -join ', ')
        }
        if (!$second) { $script:second = (Disks | Where-Object DistributionName -ne 'Debian' | Select-Object -First 1).DistributionName }; Say "      the copy is $second"
        Part 'Single files from a backup' {
            Menu 'Debian' 'Backups and details'; Press 'Today at*'; Start-Sleep 1; Press 'Get single files*'; $null = Until 'Nothing selected' 60; Picture '32-files'; Say ((Texts) -join ' | ')
            Press 'note'; Start-Sleep 1; Press 'Into Debian'; Start-Sleep 1; Press 'Copy 1 item'
            Is 'the file is there' (Until 'in a new folder' 120) ((Texts) -join ' | '); Picture '33-files-there'; Say ('      ' + (InLinux 'ls -d ~/*; find ~ -mindepth 2 -name note -exec cat {} +'))
        }
        Part 'Smaller' {
            # What the part before left in it counts, and not a word that is written here.
            $note = InLinux 'cat ~/note'; $null = InLinux 'head -c 700000000 /dev/urandom >~/big; sync; rm ~/big; sync'; $before = (Get-Item "$((Entry).BasePath)\ext4.vhdx").Length
            Menu 'Debian' 'Backups and details'; Press 'Make it smaller*'; $null = Until 'instead of' 60; Picture '34-smaller'; Say ((Texts) -join ' | ')
            Press 'Free *'; Maybe 'Close them and free the room' 6
            Is 'the drive has the room back' (Until 'has the room back' 230) ((Texts) -join ' | '); Picture '35-smaller-done'
            $after = (Get-Item "$((Entry).BasePath)\ext4.vhdx").Length; Is 'the disk file is smaller' ($after -lt $before - 500MB) "$before $after"; Is 'its files are the same' ($note -and (InLinux 'cat ~/note') -eq $note) "$note, now $(InLinux 'cat ~/note')"
        }
        Part 'Who can open it' {
            Menu 'Debian' 'Backups and details'; Press 'Who can open it*'; $null = Until 'Logins' 40; Start-Sleep 1; Picture '36-access'; Say ((Texts) -join ' | ')
        }
        Part 'The default, stopping' {
            Menu $second 'Make it the default'; Is 'it says so' (Until 'default' 15); Say ('      ' + ((& wsl.exe --list --verbose | Out-String) -replace '\s+', ' '))
            $null = InLinux 'true'; Start-Sleep 5; Menu 'Debian' 'Stop Debian'; Maybe 'Close them and stop' 6; Start-Sleep 4; Picture '37-stopped'
            Is 'Debian is stopped' ((& wsl.exe --list --running --quiet 2>&1 | Out-String) -notmatch '(?m)^Debian\s*$')
        }
        Part 'Removing' {
            $folder = (Disks | Where-Object DistributionName -eq $second).BasePath; $note = InLinux 'cat ~/note'
            Menu $second 'Remove*'; $null = Until 'Remove' 10; Start-Sleep 1; Picture '38-remove'; Say ((Texts) -join ' | '); Press 'Go on'; Start-Sleep 1; Picture '39-remove-name'
            Is 'without the name nothing can be removed' (!(Named "Remove $second"))
            [Windows.Forms.SendKeys]::SendWait($second); Start-Sleep 1; Press "Remove $second"
            Is 'the copy is removed' (Until 'is removed' 60) ((Texts) -join ' | '); Is 'nothing of it is left' (!(Test-Path $folder)) $folder; Is 'Debian is still there' ($note -and (InLinux 'cat ~/note') -eq $note) "$note, now $(InLinux 'cat ~/note')"
        }
        Part 'A Linux of another program' {
            $null = & wsl.exe --terminate Debian; Start-Sleep 9; $old = 'E:\Old PC\LocalState'; $null = New-Item -ItemType Directory -Force $old, 'E:\Data'; Copy-Item "$((Entry).BasePath)\ext4.vhdx" $old
            Press 'Add existing*'; $null = Until 'Debian-13' 40; Picture '40-add'; Say ((Texts) -join ' | ')
            Press 'Debian-13*'; Start-Sleep 1; Picture '41-add-open'; Press 'Use it where it is'
            Is 'it is in the list and works' (Until 'is in the list and works' 100) ((Texts) -join ' | '); Picture '42-added'; Is 'where it was' (@(Disks | Where-Object BasePath -like "*$old").Count -eq 1)
        }
        Part 'The part of Windows' {
            Press 'Settings'; Start-Sleep 2; Picture '43-settings'; Press 'Updates*'; $null = Until 'WSL 2' 40; Start-Sleep 1; Picture '44-windows'; Say ((Texts) -join ' | ')
            $null = Answer 'Close all and shut down', 'Shut down'; Start-Sleep 6; Is 'nothing runs' ((& wsl.exe --list --running --quiet 2>&1 | Out-String) -notmatch 'Debian'); Picture '45-off'
        }
        Part 'Updates inside Linux' {
            Menu 'Debian' 'Backups and details'; Press 'Update its programs*'; Is 'its page is there with the press' (Until 'Updates for Debian' 10) ((Texts) -join ' | ')
            # The page opens at once and fills when Linux has looked for updates. It gets the time that it needs with a slow connection.
            $till = $clock.Elapsed.TotalSeconds + 120; do { Start-Sleep -Milliseconds 500; $said = (Texts) -join ' | '; $has = $said -cmatch 'Everything is up to date|Install \d+ update' } while (!$has -and $clock.Elapsed.TotalSeconds -lt $till)
            Is 'it says which updates there are' $has $said; Start-Sleep 1; Picture '45-updates'; Say $said
            if ($said -like '*Everything is up to date*') { Say 'nothing waits in Debian' }
            else {
                Press 'Install * update*'; Is 'its programs are up to date' (Until 'are up to date' 400) ((Texts) -join ' | '); Picture '45-updated'
                Is 'nothing waits any more' ((InLinux 'apt-get -s upgrade --with-new-pkgs | grep -c ^Inst') -eq '0'); Is 'nothing is half done' ((InLinux 'dpkg --audit') -eq '')
            }
        }
        Part 'Linux keeps running' {
            # The proof is not the file but Linux: with the switch it runs after 40 seconds in which nobody used it, and without it it doesn't.
            $file = "$env:USERPROFILE\.wslconfig"; $switch = 'Keep Linux running when nobody uses it'
            function Runs-Alone { $null = & wsl.exe --shutdown; Start-Sleep 9; $null = & wsl.exe -d Debian --exec true; Start-Sleep 40; (& wsl.exe --list --running --quiet 2>&1 | Out-String) -match 'Debian' }
            Is 'without the switch it ends alone' (!(Runs-Alone))
            Press 'Settings'; Start-Sleep 2; Press $switch; Start-Sleep 2; Picture '46-keeps-running'; Is 'the page says when it counts' (Until 'have been shut down once' 5) ((Texts) -join ' | ')
            $text = Get-Content $file -Raw -ErrorAction SilentlyContinue; Is 'both lines are in the file' ($text -match 'instanceIdleTimeout=-1' -and $text -match 'vmIdleTimeout=-1') $text
            Is 'with the switch it runs on' (Runs-Alone)
            Press $switch; Start-Sleep 2; Is 'the file that nobody had before is gone' (!(Test-Path $file)); Is 'it ends alone again' (!(Runs-Alone))
        }
        Say "      program: $([math]::Round((Get-Process 'WSL Manager').WorkingSet64 / 1MB)) MB, wrong lines in the log: $(@((Log) -match 'Error|Exception').Count)"
    }
    elseif ($part -eq 'newer') {
        # What came with the preview of 1.0.0, each in the way of a person. The task "Allow" gives the permission that Windows asks for while the file "allow" is there.
        function Tools($line) { Press 'Linux'; Menu 'Debian' 'Developer tools*'; $null = Until 'GCC' 60; Press $line; Start-Sleep 2 }
        function Bash($command) { $ErrorActionPreference = 'Continue'; $env:WSL_UTF8 = '1'; (& wsl.exe -d Debian --exec bash -lic $command 2>&1 | Out-String).Trim() }
        $null = InLinux 'mkdir -p ~/shop ~/.config; printf ''{\042name\042:\042shop\042,\042dependencies\042:{}}'' >~/shop/package.json; echo mine >~/notes.txt'
        # What nobody has seen on this build comes first. The two before the tools need a small Debian: they close every Linux or back Debian up.
        Part 'WSL is repaired' {
            $note = InLinux 'cat ~/notes.txt'; Switch-On 'allow'; Press 'Linux'; Press 'Actions for all*'; Start-Sleep 1; Press 'WSL version and repair*'; $null = Until 'The part of Windows' 40; Start-Sleep 2; Picture '99-wsl'; Press 'Repair it*'; Start-Sleep 2; Picture '99-repair'; Say ((Texts) -join ' | ')
            $up = (Get-CimInstance Win32_OperatingSystem).LastBootUpTime; $null = Answer 'Close all and repair', 'Repair WSL'; Is 'WSL is installed again' (Until 'WSL is installed again and Linux starts' 400) ((Texts) -join ' | '); Picture '99-repair-done'; Say ((Texts) -join ' | '); Start-Sleep 20; Is 'Windows did not restart' ((Get-CimInstance Win32_OperatingSystem).LastBootUpTime -eq $up); Switch-Off 'allow'; Is 'Debian has its files' ($note -and (InLinux 'cat ~/notes.txt') -eq $note)
        }
        Part 'A folder that Windows protects' {
            $null = New-Item -ItemType Directory -Force 'C:\Linux', 'E:\Linux'; Switch-On 'guard'; Is 'the protection of folders is on' (Test-Path "$out\guard.on")
            $from = $clock.Elapsed.TotalSeconds; $script:tell = 45; while ($clock.Elapsed.TotalSeconds -lt $from + 300 -and !((Refused 'C:\Linux') -and (Refused 'E:\Linux'))) { Waiting 'Windows refuses another program in both folders' $from 300; Start-Sleep 1 }
            Is 'and Windows refuses another program in both folders' ((Refused 'C:\Linux') -and (Refused 'E:\Linux')); Say "      after $([int]($clock.Elapsed.TotalSeconds - $from)) s"; $asked = Get-Date
            Kill-App; Begin-App; Is 'the app starts beside the protection' ([bool](Named 'Settings')) ((Texts) -join ' | ')
            Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6
            $held = Until "Windows doesn't let this app into" 90; Is 'it says that Windows does not let it in' $held ((Texts) -join ' | '); Picture '99-guard'; Say ((Texts) -join ' | '); Press 'Open Windows Security*'; Start-Sleep 6; Picture '99-guard-open'; Get-Process SecHealthUI -ErrorAction SilentlyContinue | Stop-Process -Force
            Say "      Windows refused: $(@(Get-WinEvent -FilterHashtable @{ LogName = 'Microsoft-Windows-Windows Defender/Operational'; Id = 1123; StartTime = $asked } -ErrorAction SilentlyContinue | ForEach-Object { [regex]::Matches($_.Message, '[A-Z]:\\[^\r\n]*').Value -join ' > ' } | Select-Object -Unique -First 6) -join '; ')"
            Switch-Off 'guard'; for ($n = 0; $n -lt 60 -and ((Refused 'C:\Linux') -or (Refused 'E:\Linux')); $n++) { Start-Sleep 1 }; Press 'Try again'; $goes = Ends 'is backed up' 1800; Is 'then it goes on' ($held -and $goes) ((Texts) -join ' | '); Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*' | ForEach-Object { Say "      $($_.FullName), $([math]::Round($_.Length / 1MB)) MB, ended $($_.LastWriteTime.ToString('HH:mm:ss')). Now it is $((Get-Date).ToString('HH:mm:ss'))" }; (Log) | Select-Object -Last 12 | ForEach-Object { Say "      $_" }
        }
        # Which programs Defender trusts changes from day to day, and then the point before has nothing to refuse. This one does not depend on it: the account may not write into the folder, which the app meets with the same error and answers with the same words.
        Part 'A folder that refuses, and the way on' {
            $null = New-Item -ItemType Directory -Force 'C:\Linux', 'E:\Linux'; $me = "$env:USERDOMAIN\$env:USERNAME"; $before = @(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*.tar.gz').Count
            foreach ($to in 'C:\Linux', 'E:\Linux') { Say "      $(& icacls.exe $to /deny "${me}:(OI)(CI)(WD,AD)" | Select-Object -First 1)" }
            try {
                Is 'nobody of this account writes there' ((Refused 'C:\Linux') -and (Refused 'E:\Linux'))
                Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6
                Is 'it says that Windows does not let it in' (Until "Windows doesn't let this app into" 90) ((Texts) -join ' | '); Picture '99-refuses'; Say ((Texts) -join ' | ')
                Is 'it offers the way to the protection of Windows' ([bool](Named 'Open Windows Security*')) ((Texts) -join ' | '); Is 'and to try again' ([bool](Named 'Try again')) ((Texts) -join ' | ')
                Is 'Debian works meanwhile' ((InLinux 'echo here') -eq 'here'); Is 'nothing was written' (@(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*.tar.gz').Count -eq $before)
            } finally { foreach ($to in 'C:\Linux', 'E:\Linux') { $null = & icacls.exe $to /remove:d $me } }
            Is 'the right is back' (!(Refused 'C:\Linux') -and !(Refused 'E:\Linux')); Press 'Try again'; Is 'then it goes on to its end' (Ends 'is backed up' 1800) ((Texts) -join ' | '); Is 'and the backup can be read' (((Texts) -join ' | ') -like '*the backup can be read*') ((Texts) -join ' | '); Picture '99-goes-on'
            Is 'and one new backup is there' (@(Get-ChildItem 'C:\Linux', 'E:\Linux' -Filter 'Debian-*.tar.gz').Count -eq $before + 1)
        }
        Part 'Backups on their page' {
            Press 'Backups'; Start-Sleep 2; Picture '91-backups'; Say ((Texts) -join ' | ')
            Press 'More for Debian*'; Start-Sleep 1; Press 'Check it now'; Is 'the backup is read to its end' (Until 'no damage was found' 600) ((Texts) -join ' | ')
            Home2; Press 'More for Debian*'; Start-Sleep 1; Press 'Save to another folder*'; Start-Sleep 2; Fill '*Where to*' 'C:\Copies'; Press 'Save it there'; Is 'a second file is saved' (Until 'has the same content' 600) ((Texts) -join ' | '); Picture '91-second'
            Is 'and it is there' (@(Get-ChildItem 'C:\Copies' -Filter '*.tar.gz' -ErrorAction SilentlyContinue).Count -eq 1); Home2; Press 'Linux'
        }
        Part 'More tools' {
            Tools 'More tools*'; $null = Until 'GitHub CLI' 60; Picture '92-more'; Press 'GitHub CLI*'; Press 'TypeScript*'; Press 'Codex*'; Start-Sleep 1; Say ((Texts) -join ' | '); Press 'Add * tools*'
            Is 'the tools are there' (Ends 'The tools are there and work' 900) ((Texts) -join ' | '); Picture '92-more-done'; Say ('      ' + (Bash 'gh --version | head -1; tsc --version; node --version; pnpm --version; codex --version'))
        }
        Part 'Browser tests' {
            Say "      before: $(Bash 'node --version; pnpm --version')"
            Tools 'Browser tests*'; Start-Sleep 5; Picture '98-browsers'; Say ((Texts) -join ' | '); Keep-Words; Press 'Add the browsers'; Is 'the browsers start' (Ends 'The browsers are there and start' 900) ((Texts) -join ' | '); Picture '98-browsers-done'
            Kept-Words
        }
        Part 'The complete setup' {
            Tools 'Complete setup*'; Start-Sleep 2; Press 'Only check'; $null = Until 'missing or wrong' 200; Picture '99-setup'; Say ((Texts) -join ' | '); Keep-Words; Press 'Set it up'; Is 'everything is there' (Ends 'Everything is there and works' 1100) ((Texts) -join ' | '); Picture '99-setup-done'; Say ((Texts) -join ' | ')
            Kept-Words
        }
        Part 'A fresh Linux with the same files' {
            Press 'Linux'; Menu 'Debian' 'Start afresh with your files*'; $null = Until 'A fresh Linux with the files' 90; Start-Sleep 2; Picture '99-fresh'; Say ((Texts) -join ' | '); Press 'Make the new Linux'; Maybe 'Close them and go on' 8; Start-Sleep 4; Picture '99-fresh-works'
            Is 'the new Linux is there' (Until 'is ready and has your files' 3600) ((Texts) -join ' | '); Picture '99-fresh-done'
            $fresh = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object { $_.DistributionName -like 'Debian*' -and $_.DistributionName -ne 'Debian' } | Select-Object -Last 1 -ExpandProperty DistributionName
            Is 'with the files of the old one' ((& wsl.exe -d $fresh --exec sh -c 'cat ~/notes.txt; ls ~/shop' | Out-String) -match '(?s)mine.*package.json') "$fresh"; Is 'which is still there' ((InLinux 'cat ~/notes.txt') -eq 'mine')
        }
        Part 'What the page of the settings opens' {
            Press 'Settings'; Start-Sleep 2; Press 'Look now'; Start-Sleep 8; Picture '99-newest'; Say ((Texts) -join ' | '); Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force
            Press '*, All versions'; Start-Sleep 8; Is 'the browser opens' (@(Get-Process msedge -ErrorAction SilentlyContinue).Count -gt 0); Picture '99-releases'; Get-Process msedge -ErrorAction SilentlyContinue | Stop-Process -Force
        }
        Part 'Android' {
            Tools 'Android apps*'; Start-Sleep 5; Picture '99-android'; Keep-Words; Press 'Accept and add'; Is 'the Android SDK is there' (Ends 'The Android SDK is there and works' 1100) ((Texts) -join ' | '); Picture '99-android-done'; Say ((Texts) -join ' | ')
            Kept-Words
        }
        Part 'Health on a real WSL' {
            Press 'Health'; Start-Sleep 1; Press 'Check now'; Is 'everything works' (Until 'WSL works, from its disks to the internet' 200) ((Texts) -join ' | '); Picture '90-health'; Say ((Texts) -join ' | '); Press 'Linux'
        }
        Part 'Two settings of the command line' {
            Tools 'More tools*'; $null = Until 'GitHub CLI' 60; $was = Bash 'eval $PROMPT_COMMAND; echo $PS1'; $null = Answer 'Turn on', 'Turn off'; Start-Sleep 8; Picture '93-prompt'; Say ((Texts) -join ' | '); $now = Bash 'eval $PROMPT_COMMAND; echo $PS1'; Is 'the line in front of a command is another one' ($was -ne $now) "$was, now $now"
        }
        Part 'The name in Git' {
            Tools 'Your name in Git*'; Start-Sleep 4; Picture '94-git'; Fill '*Name*' 'Ana Example'; Fill '*Email address*' 'ana'; Press 'Save'; Is 'a wrong address is refused' (Until 'Type an address such as' 10) ((Texts) -join ' | ')
            Fill '*Email address*' 'ana@example.com'; Press 'Save'; Is 'it says what Git uses' (Until 'from now on' 40) ((Texts) -join ' | '); Is 'Git uses it' ((InLinux 'git config user.name; git config user.email') -replace '\s+', ' ' -eq 'Ana Example ana@example.com') (InLinux 'git config -l')
        }
        Part 'Signing in to GitHub' {
            Tools 'Sign in to GitHub*'; $null = Until 'Nobody is signed in' 40; Picture '95-github'; $before = @(Get-Process -Name wsl -ErrorAction SilentlyContinue).Count; Press 'Sign in to GitHub'; Start-Sleep 10; Picture '95-github-window'
            Is 'a window of Linux shows the code' (@(Get-Process -Name wsl -ErrorAction SilentlyContinue).Count -gt $before); $null = & wsl.exe -d Debian -u root --exec pkill -x gh; Is 'when it is closed it says so' (Until 'closed before the end' 40) ((Texts) -join ' | '); Picture '95-github-closed'
        }
        Part 'Codex' { Tools 'Try Codex*'; $null = Until 'Codex' 60; Start-Sleep 20; Picture '96-codex'; Is 'the Codex that the app added is found' (-not ((Texts) -match 'not on PATH')) ((Texts) -join ' | ') }
        Part 'Installed programs' { Tools 'Installed programs*'; Is 'they are listed' (Until ' of * programs' 90) ((Texts) -join ' | '); Start-Sleep 2; Picture '97-programs' }
        Say "      wrong lines in the log: $(@((Log) -match 'Error|Exception|Unexpected').Count)"; (Log) -match 'Error|Exception|Unexpected' | Select-Object -Last 20 | ForEach-Object { Say "      $_" }
    }
    elseif ($part -eq 'last') {
        # What only Windows can prove and no part before touches. "Other" is a second Linux that may be broken.
        function InOther($command) { $ErrorActionPreference = 'Continue'; $env:WSL_UTF8 = '1'; (& wsl.exe -d Other -u root --exec sh -c $command 2>&1 | Out-String).Trim() }
        function OtherDisk { "$((Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object DistributionName -eq 'Other').BasePath -replace '^\\\\\?\\', '')\ext4.vhdx" }
        function Shown { @((New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.Document.SelectedItems() | ForEach-Object Path }) }
        function Close-Explorer { (New-Object -ComObject Shell.Application).Windows() | ForEach-Object { $_.Quit() } }
        function Backups { @(Get-ChildItem 'C:\Linux', 'E:\Linux', 'E:\Moved' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue) }
        Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force
        # Windows deletes for good what is bigger than its recycle bin, without a word. The bin of a small drive has no room for the disk of a Linux that was in use.
        foreach ($where in 'C', 'E') { $bin = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\$((Get-Volume -DriveLetter $where).UniqueId -replace '.*Volume(\{[^}]*\}).*', '$1')"; $null = New-Item $bin -Force; Set-ItemProperty $bin MaxCapacity 20000 -Type DWord; Set-ItemProperty $bin NukeOnDelete 0 -Type DWord }
        function InBin([string]$drive) { @(Get-ChildItem "$drive\`$Recycle.Bin" -Recurse -Force -Filter '$R*.vhdx' -ErrorAction SilentlyContinue).Count }
        # Downloads of last week. The app clears them away when it opens.
        $images = "$trial\App\Data\Linux\Images"; $had = @(Get-ChildItem $images -ErrorAction SilentlyContinue); $had | ForEach-Object { $_.LastWriteTime = (Get-Date).AddDays(-8) }
        if (!(OtherDisk).StartsWith('C:')) { $null = & wsl.exe --terminate Debian; $null = & wsl.exe --export Debian "$trial\other.tar"; $null = & wsl.exe --import Other 'C:\Linux\Other' "$trial\other.tar"; Remove-Item "$trial\other.tar" }
        Start-Process $app; $null = Until 'Other' 60; Start-Sleep 20
        Part 'Old downloads' { Is 'downloads of last week are gone' ($had.Count -gt 0 -and @(Get-ChildItem $images).Count -eq 0) "$($had.Count) before, now $((Get-ChildItem $images -Name) -join ', ')" }
        Part 'A backup in Windows Explorer' {
            Press 'Backups'; Start-Sleep 2; Press 'More for Debian*'; Start-Sleep 1; Press 'Show its file'; Start-Sleep 8; Picture '100-show'; $shown = @(Shown)
            Is 'Windows Explorer has exactly this file chosen' ($shown.Count -eq 1 -and $shown[0] -like '*Debian-*.tar.gz') ($shown -join ', '); Close-Explorer
        }
        Part 'The default and back' {
            Press 'Linux'; Menu 'Other' 'Make it the default'; Is 'the app says so' (Until 'Other is the default now' 15) ((Texts) -join ' | '); Picture '101-default'
            Is 'wsl opens it' ((& wsl.exe --exec sh -c 'echo $WSL_DISTRO_NAME') -eq 'Other'); Press 'Undo'; Start-Sleep 4; Is 'after Undo wsl opens Debian again' ((& wsl.exe --exec sh -c 'echo $WSL_DISTRO_NAME') -eq 'Debian')
        }
        Part 'Backups in another folder' {
            $before = (Backups).Count; Press 'Backups'; Start-Sleep 2; Press 'More for Debian*'; Start-Sleep 1; Press 'Remove this backup*'; Start-Sleep 2; Picture '103-remove'; Say ((Texts) -join ' | '); Press 'Remove the backup'
            Is 'the backup is removed' (Until 'is removed' 40) ((Texts) -join ' | '); Is 'one file is gone and the others stay' ((Backups).Count -eq $before - 1) "$before, now $((Backups).Name -join ', ')"
            $null = New-Item -ItemType Directory -Force 'E:\Moved'; Get-ChildItem 'C:\Linux', 'E:\Linux' -File | Where-Object Name -Like 'Debian-*' | Move-Item -Destination 'E:\Moved'; $null = New-Item -ItemType Directory -Force 'E:\Moved\Copies'; Get-ChildItem 'C:\Copies' -File -ErrorAction SilentlyContinue | Move-Item -Destination 'E:\Moved\Copies'; $moved = (Backups).Count
            Press 'Search all drives'; Is 'they are found in their new folder' (Until 'in the list now' 240) ((Texts) -join ' | '); Start-Sleep 2; Picture '103-found'; Say ((Texts) -join ' | ')
            Get-Process 'WSL Manager' | Stop-Process -Force; Start-Sleep 2; Start-Process $app; $null = Until 'Settings' 60; Start-Sleep 4; Press 'Backups'; Start-Sleep 3; Picture '103-again'; Say ((Texts) -join ' | ')
            Press 'More for Debian*'; Start-Sleep 1; Press 'Show its file'; Start-Sleep 8; $shown = @(Shown); Is 'after another start of the app the list still leads to the file' ($shown.Count -eq 1 -and $shown[0] -like 'E:\Moved\*Debian-*') "$moved moved. $($shown -join ', ')"; Close-Explorer; Press 'Linux'
        }
        Part 'A login that is gone, and names that are not found' {
            # An added Linux opens as root. So it gets the login of the first one, which then goes away.
            $who = InLinux 'id -un'; $null = & wsl.exe --manage Other --set-default-user $who; $opens = (& wsl.exe -d Other --exec id -un | Out-String).Trim(); Is 'it opens with this login before' ($opens -eq $who) $opens; $null = InOther "userdel -f $who; rm -f /etc/resolv.conf; echo 'nameserver 192.0.2.1' >/etc/resolv.conf; printf '[network]\ngenerateResolvConf=false\n' >>/etc/wsl.conf; sync"; $null = & wsl.exe --terminate Other; Start-Sleep 9; Say "      WSL opens it as: $(Told { & wsl.exe -d Other --exec id })"
            Menu 'Other' 'Check whether it works'; Is 'the check comes to its end' (Until 'parts need you' 200) ((Texts) -join ' | '); Start-Sleep 2; Picture '104-ill'; $said = (Texts) -join ' | '; Say $said
            Is 'it says that the login is gone' ($said -like "*Other opens as root now*"); Is 'it says that names are not found' ($said -like "*can't find a server by its name*")
            Press 'Show its logins*'; Start-Sleep 6; Picture '104-logins'; Say ((Texts) -join ' | ')
        }
        foreach ($where in 'C:', 'E:') { Part "A disk in the recycle bin of $where" {
            if ($where -eq 'E:') { for ($i = 0; $i -lt 3 -and (OtherDisk) -notlike 'E:\*'; $i++) { if ($i) { $null = & wsl.exe --shutdown } else { $null = & wsl.exe --terminate Other }; Start-Sleep 9; $told = Told { & wsl.exe --manage Other --move 'E:\Other' }; Say "      Windows says: $told" }; Is 'Windows moved it' ((OtherDisk) -like 'E:\*') (OtherDisk); Start-Sleep 8; if ((OtherDisk) -notlike 'E:\*') { throw 'It is not on E:' } }
            $disk = OtherDisk; $null = & wsl.exe --shutdown; Start-Sleep 9; Add-Type -AssemblyName Microsoft.VisualBasic; [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($disk, 'OnlyErrorDialogs', 'SendToRecycleBin'); Is 'the disk is in the recycle bin' (!(Test-Path $disk) -and (InBin $where) -eq 1) "$(InBin $where) there"
            Press 'Linux'; Is 'the row says that its disk is not there' (Until "Its disk isn't there" 60) ((Texts) -join ' | '); Press 'Find disk'; Is 'the app finds it in the recycle bin' (Until 'is in the recycle bin' 120) ((Texts) -join ' | '); Start-Sleep 1; Picture "105-bin-$($where[0])"; Say ((Texts) -join ' | ')
            Press 'Open the recycle bin*'; Start-Sleep 6; Picture "105-bin-open-$($where[0])"; Close-Explorer; Is 'the app itself brought nothing back' (!(Test-Path $disk))
            Home2; Press 'Health'; Press 'Look on all drives'; Is 'Health names it too' (Until 'recycle bin of drive' 240) ((Texts) -join ' | '); Picture "105-health-$($where[0])"; Say ((Texts) -join ' | ')
            $bin = (New-Object -ComObject Shell.Application).NameSpace(10); $bin.Items() | Where-Object Path -Like '*.vhdx' | ForEach-Object { $_.InvokeVerb('undelete') }; Start-Sleep 5; Is 'Windows put it back' (Test-Path $disk); Press 'Linux'
            Start-Sleep 8; Is 'the row is good again without a press' (Until "Your $(@(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Where-Object { $_.GetValue('DistributionName') }).Count) Linux systems work" 15) ((Texts) -join ' | '); Is 'the page beside it notices it too, as it says' (!((Texts) -like '*This page notices it by itself*')) ((Texts) -join ' | '); Is 'and it starts' ((InOther 'echo works') -eq 'works') (InOther 'echo works')
        } }
        Part 'Disks that nobody can read' {
            $null = & wsl.exe --terminate Other; Start-Sleep 9; $null = New-Item -ItemType Directory -Force 'E:\Spare'; foreach ($name in 'kept', 'half', 'short') { Copy-Item (OtherDisk) "E:\Spare\$name.vhdx" }
            $file = [IO.File]::Open('E:\Spare\half.vhdx', 'Open', 'ReadWrite'); $file.SetLength([long]($file.Length / 2)); $file.Dispose(); $file = [IO.File]::Open('E:\Spare\short.vhdx', 'Open', 'ReadWrite'); $file.SetLength(300KB); $file.Dispose(); $hold = [IO.File]::Open('E:\Spare\kept.vhdx', 'Open', 'ReadWrite', 'None')
            Press 'Health'; Press 'Look on all drives'; Is 'the one that another program holds is named' (Until 'kept' 240) ((Texts) -join ' | '); Start-Sleep 2; Picture '106-unread'; Say ((Texts) -join ' | '); Is 'the one without its table is named' ([bool]((Texts) -like '*short.vhdx*')); $lost = [bool]((Texts) -like '*half.vhdx*'); Press 'Show its file'; Start-Sleep 8; $shown = @(Shown); Is 'Windows Explorer has exactly this disk chosen' ($shown.Count -eq 1 -and $shown[0] -like 'E:\Spare\*.vhdx') ($shown -join ', '); Close-Explorer; $hold.Dispose(); Press 'Linux'
            # A half disk whose names can still be read is offered as a Linux, and one that can't be read stands in Health. It must be in one of the two.
            Press 'Add existing*'; $null = Until 'half' 60; Picture '106-add'; Say ((Texts) -join ' | '); $offered = [bool]((Texts) -like '*half*'); Is 'the half one is in one of the two lists' ($lost -or $offered)
            # Nobody can see from its names that the other half is missing. Windows notices it, and then nothing may have changed.
            if ($offered) {
                $sum = (Get-FileHash 'E:\Spare\half.vhdx').Hash; Press 'half*'; Start-Sleep 1; Press 'Use it where it is'; $works = Ends 'is in the list and works' 120; Picture '106-half'; Say ((Texts) -join ' | '); Home2; Start-Sleep 3
                Is 'the half one is refused' (!$works -and @(Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Lxss' | Get-ItemProperty | Where-Object BasePath -like '*E:\Spare*').Count -eq 0); Is 'and it is unchanged' ((Get-FileHash 'E:\Spare\half.vhdx').Hash -eq $sum)
            }
            Press 'Linux'; Remove-Item 'E:\Spare' -Recurse -Force
        }
        Part 'A drive that is nearly full' {
            # Its backups go to C: since it lies on E:. So the person chooses E: for them.
            Press 'Linux'; Menu 'Debian' 'Backups and details'; Press 'Automatic backup*'; $null = Until 'How often' 15; Fill '*Where to*' 'E:\Linux'; Start-Sleep 3; $null = Answer 'Turn it on', 'Save'; Start-Sleep 5
            Press 'Linux'; $free = ([IO.DriveInfo]'E:').AvailableFreeSpace; $null = & fsutil.exe file createnew 'E:\full.bin' ([long]($free - 60MB)); Is 'the drive is nearly full now' (([IO.DriveInfo]'E:').AvailableFreeSpace -lt 100MB) "$([math]::Round(([IO.DriveInfo]'E:').AvailableFreeSpace / 1MB)) MB"
            Menu 'Debian' 'Check whether it works'; Is 'the check comes to its end' (Until 'Checked today' 200) ((Texts) -join ' | '); Start-Sleep 2; Picture '107-full'; $said = (Texts) -join ' | '; Say $said; Is 'it names the drive and what is left' ($said -match 'Drive E: (has [^|]*MB free|is full)') $said
            Press 'Linux'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; Is 'a backup that has no room says so' (Until 'Drive E:' 90) ((Texts) -join ' | '); Start-Sleep 1; Picture '107-full-backup'; Say ((Texts) -join ' | '); Is 'and leaves no half file' (@(Get-ChildItem 'E:\' -Recurse -Include '*.new', '*.part', '*.tmp' -ErrorAction SilentlyContinue).Count -eq 0) ((Get-ChildItem 'E:\Linux', 'E:\Moved' -Name -ErrorAction SilentlyContinue) -join ', '); Remove-Item 'E:\full.bin' -Force
        }
        Part 'A new folder directly under C:' {
            Press 'Linux'; Menu 'Debian' 'Backups and details'; Press 'Automatic backup*'; $null = Until 'How often' 15; Fill '*Where to*' 'C:\Safe'; Start-Sleep 3; Picture '102-safe'; Is 'the field says that the folder is new' ([bool]((Texts) -like '*folder is new and will be made*')) ((Texts) -join ' | ')
            $null = Answer 'Turn it on', 'Save'; Start-Sleep 5; Picture '102-safe-on'; $plan = Get-ChildItem "$trial\App\Data\Linux\Plans" -Filter *.json | Select-Object -First 1; $text = Get-Content $plan.FullName -Raw; Is 'the plan has the folder' ($text -like '*C:\\Safe*') $text
            # The folder is made with the first backup. So the plan began a month ago, and Windows runs its task now.
            Get-Process 'WSL Manager' | Stop-Process -Force; $null = & wsl.exe --terminate Debian; Start-Sleep 9; Due
            $task = Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -Like 'WSL Manager*' | Select-Object -First 1; Start-ScheduledTask $task.TaskName; Task-Ends $task.TaskName
            Is 'the automatic backup lies in it' (@(Get-ChildItem 'C:\Safe' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -eq 1) "$((Get-ScheduledTaskInfo $task.TaskName).LastTaskResult), $((Get-ChildItem 'C:\Safe' -Name -ErrorAction SilentlyContinue) -join ', ')"; Start-Process $app; $null = Until 'Settings' 60; Start-Sleep 4
        }
        # "folder" asks the same earlier. This is the last word, with all the work since then.
        Part 'What the app wrote in all' { Only-Data $place (Written $app) }
        Say "      wrong lines in the log: $(@((Log) -match 'Error|Exception|Unexpected').Count)"; (Log) -match 'Error|Exception|Unexpected' | Select-Object -Last 20 | ForEach-Object { Say "      $_" }
    }
    elseif ($part -eq 'held') {
        # Work of a person that was cut off keeps the automatic backup away, and the app has to say so. After an answer the backup is made.
        function Made { @(Get-ChildItem 'C:\Safe' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count }
        if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Begin-App }
        Part 'A move is cut off' {
            $null = InLinux 'head -c 2500000000 /dev/urandom >~/large; echo good >~/note; sync'; Goes-To 'C:\Safe'
            $script:was = (Entry).BasePath; $target = if ($was -like '*E:*') { 'C:' } else { 'E:' }; Menu 'Debian' 'Move to another drive*'; $null = Until 'Where to' 10; Press "Move to $target"; Maybe 'Close them and move' 6; Start-Sleep 6; Picture '110-moving'; Kill-App
            Is 'the move is not finished' ((Entry).BasePath -eq $was) (Entry).BasePath; Begin-App
        }
        Part 'The automatic backup beside it' {
            $before = Made; Kill-App; Due; Run-Task; Is 'no automatic backup is made beside the open move' ((Made) -eq $before) "$before, now $(Made)"
            Begin-App; $null = Until 'Leave it' 60; Picture '111-held'; $said = (Texts) -join ' | '; Say $said; Is 'the open move is offered' ([bool](Named 'Continue') -or [bool](Named 'Leave it')) $said
            # The list names the reason in a column that an open panel hides.
            Is 'the list says what is in the way' ($said -like '*after the unfinished work*') $said
            Menu 'Debian' 'Backups and details'; Start-Sleep 2; Press 'Automatic backup*'; Start-Sleep 2; Picture '112-reason'; $said = (Texts) -join ' | '; Say $said; Is 'the page of the automatic backup says what to do' ($said -like '*Press Continue above the list*') $said
            # The answer clears the way, and the app begins the backup that was waiting. Linux cannot be opened while its disk is copied, so nothing is read here until that backup has ended.
            Home2; Close-Panel; $known = @((Automatic).Id); $null = Answer 'Leave it' 20; $at = $clock.Elapsed.TotalSeconds; $first = New-Automatic $known; Is 'the waiting backup begins by itself after the answer' ([bool]$first) (Told-By (Automatic | Select-Object -Last 1)); Say "      after $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s: $(Told-By $first)"
            Start-Sleep 6; Picture '113-left'; Is 'after the answer Debian is at its old place' ((Entry).BasePath -eq $was) (Entry).BasePath
            Kill-App; Say "      killed: $(Told-By (Automatic | Where-Object Id -eq $first.Id))"; Is 'it was killed in the middle' ((Made) -eq $before -and (Automatic | Where-Object Id -eq $first.Id).State -ne 'Done') "$before, now $(Made)"
            Due; Run-Task; Is 'now the automatic backup is made' ((Made) -eq $before + 1) "$before, now $(Made)"
            $since = @(Automatic | Where-Object Id -notin $known); $since | ForEach-Object { Say "      $(Told-By $_)" }; Is 'Windows went on with the same one and began no second' ($since.Count -eq 1 -and $since[0].Id -eq $first.Id -and $since[0].State -eq 'Done') (($since | ForEach-Object { Told-By $_ }) -join ' / ')
            $said = InLinux 'cat ~/note'; Is 'after it Debian opens at the first try, with its files' ($said -eq 'good') $said
            Begin-App; Picture '114-made'; $said = (Texts) -join ' | '; Say $said; Is 'and nothing is in the way any more' ($said -notlike '*after the unfinished work*') $said
        }
        # What a person meets who wants to work in this Linux meanwhile, and for how long.
        Part 'Debian during its automatic backup' {
            Kill-App; Due; $known = @((Automatic).Id); $before = Made; $at = $clock.Elapsed.TotalSeconds; Begin-App; $one = New-Automatic $known; Is 'the app makes the backup that is due' ([bool]$one)
            $first = InLinux 'cat ~/note'; Say "      $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s, $(Told-By (Automatic | Where-Object Id -eq $one.Id)). The first answer of Linux: [$first]"
            Say ((Texts) -join ' | '); Picture '115-automatic'; Press 'Linux'; $said = (Texts) -join ' | '
            Is 'the list says that it is being backed up' ($said -like '*Being backed up*' -and $said -like '*Opens again afterwards*') $said; Is 'nothing says that Debian is broken' ($said -notlike "*doesn't start*") $said
            $row = (Window).FindAll($T::Descendants, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'Open'))) | Where-Object { $up = $_; $walk = [Windows.Automation.TreeWalker]::ControlViewWalker; for ($i = 0; $up -and $i -lt 6; $i++) { if ($up.Current.Name -like 'Debian*') { return $true }; $up = $walk.GetParent($up) }; $false } | Select-Object -First 1
            if ($row) { Is 'Open waits, and says why' (!$row.Current.IsEnabled -and $row.Current.HelpText -like '*automatic backup of Debian is being written*') "enabled: $($row.Current.IsEnabled), it says: $($row.Current.HelpText)" } else { Is 'Debian has its button Open' $false ((Texts) -join ' | ') }
            # Another way to its files is in the menu. It has to say the same.
            Menu 'Debian' 'Its files in Windows Explorer'; Start-Sleep 5; Picture '116-open'; $said = (Texts) -join ' | '; Say "      after its files: $said"
            Is 'its files wait for the same reason' ($said -like '*automatic backup of Debian is being written*' -and $said -notlike "*doesn't start*") $said; Close-Panel
            $last = $first; $closed = $clock.Elapsed.TotalSeconds; $opens = $null
            while ($clock.Elapsed.TotalSeconds -lt $at + 3600) {
                $said = InLinux 'cat ~/note'; $now = Automatic | Where-Object Id -eq $one.Id
                if ($said -ne $last) { Say "      $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s, $(Told-By $now): [$said]"; $last = $said }
                if ($said -eq 'good') { $opens = $clock.Elapsed.TotalSeconds; Say "      Debian opens $([math]::Round($opens - $at, 1)) s after the start of the app. The backup then: $(Told-By $now)"; break }
                if ("$(Told-By $now)" -notlike '*Failed*') { $broken = (Texts) -like "*doesn't start*"; if ($broken) { Is 'the app never calls Debian broken meanwhile' $false ($broken -join ' | '); break } }
                if ($now.State -in 'Done', 'Failed', 'GivenUp') { break }; Start-Sleep 2
            }
            $till = $clock.Elapsed.TotalSeconds + 3600; while ($clock.Elapsed.TotalSeconds -lt $till -and (Automatic | Where-Object Id -eq $one.Id).State -notin 'Done', 'Failed', 'GivenUp') { Start-Sleep 1 }
            $now = Automatic | Where-Object Id -eq $one.Id; Say "      the backup ended $([math]::Round($clock.Elapsed.TotalSeconds - $at, 1)) s after the start of the app: $(Told-By $now)"; Is 'the backup is made all the same' ($now.State -eq 'Done' -and (Made) -eq $before + 1) "$(Told-By $now) $before, now $(Made)"
            $said = InLinux 'cat ~/note'; Is 'after it Debian opens at the first try' ($said -eq 'good') $said; Start-Sleep 20; Picture '117-after'
            $said = (Texts) -join ' | '; Say $said; Is 'the list is back to normal by itself' ($said -notlike '*Being backed up*' -and $said -notlike "*doesn't start*") $said
            # The message of the refused press stays until a person closes it. Without it, a new one would show that the files are still refused.
            Home2; if (Named 'Dismiss') { Press 'Dismiss'; Start-Sleep 1 }; Is 'the message of before is closed' (((Texts) -join ' | ') -notlike '*is being written*') ((Texts) -join ' | ')
            Menu 'Debian' 'Its files in Windows Explorer'; Start-Sleep 6; $said = (Texts) -join ' | '; Picture '118-files'; Is 'and its files open' ($said -notlike '*is being written*' -and $said -notlike "*doesn't start*" -and @((New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationURL -like '*wsl*Debian*' }).Count -ge 1) $said
            (New-Object -ComObject Shell.Application).Windows() | Where-Object { $_.LocationURL -like '*wsl*Debian*' } | ForEach-Object { $_.Quit() }
        }
        $null = InLinux 'rm -f ~/large; sync'
        Say "      wrong lines in the log: $(@((Log) -match 'Error|Exception|Unexpected').Count)"; (Log) -match 'Error|Exception|Unexpected' | Select-Object -Last 20 | ForEach-Object { Say "      $_" }
    }
    elseif ($part -eq 'message') {
        # A plan to a stick, the stick goes away, the app is closed. Its task of Windows then says so by itself, and a press on the message opens the app at this Linux.
        if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Begin-App }
        [Windows.UI.Notifications.ToastNotificationManager]::History.Clear('JSY.WSLManager'); Remove-Item "$trial\App\Data\Linux\Heard.json" -ErrorAction SilentlyContinue
        $heard = "$trial\App\Data\Linux\Heard.json"; function A-Week-Later { [IO.File]::WriteAllText($heard, ((Get-Content $heard -Raw) -replace '("Told": *)"[^"]*"', '$1"2026-12-20T00:00:00"')) }
        Part 'A plan to a stick' { Switch-On 'stick'; Is 'the stick is there' (Test-Path 'S:\'); Goes-To 'S:\Backups' }
        Part 'The stick is away and the app is closed' {
            Switch-Off 'stick'; Is 'the stick is away' (!(Test-Path 'S:\')); Kill-App; Due; Is 'no message is there before' ((Toasts).Count -eq 0) ((Toasts) -join "`n"); Run-Task; Due; Run-Task; Start-Sleep 2; Picture '120-message'; $said = @(Toasts); $said | ForEach-Object { Say "      $_" }
            Is 'Windows shows one message' ($said.Count -eq 1) $said.Count; Is 'it names the Linux' ("$said" -like '*Debian has no new backup*'); Is 'the program itself is not left running' (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue))
            Run-Task; Is 'an hour later it does not come again' (@(Toasts).Count -eq 1) (@(Toasts).Count); Begin-App
        }
        Part 'A press on the message' {
            $link = ([xml]@(Toasts)[0]).toast.launch; Say "      the press opens: $link"; Kill-App; Start-Process $link; Is 'closed: the app opens at this Linux' (Until 'Debian' 60) ((Texts) -join ' | '); Start-Sleep 5; Picture '121-pressed'
            Close-Panel; Press 'Health'; Start-Sleep 2; Start-Process $link; Start-Sleep 6; Picture '122-pressed-open'; Is 'open: there is still one window' (@(Get-Process 'WSL Manager').Count -eq 1) (@(Get-Process 'WSL Manager').Count)
        }
        Part 'A week later' { Kill-App; A-Week-Later; [Windows.UI.Notifications.ToastNotificationManager]::History.Clear('JSY.WSLManager'); Run-Task; Is 'after a week it comes again' (@(Toasts).Count -eq 1) (@(Toasts).Count); Begin-App }
        Part 'Turned off in Settings, and on again' {
            function Switch-Messages { Close-Panel; Press 'Settings'; Start-Sleep 3; Press 'Messages from Windows*'; Start-Sleep 3 }
            Switch-Messages; Picture '123-off'; Is 'the message that was there is gone' (@(Toasts).Count -eq 0) (@(Toasts).Count); Is 'Windows no longer knows the app' (!(Test-Path 'HKCU:\Software\Classes\AppUserModelId\JSY.WSLManager'))
            Kill-App; A-Week-Later; Run-Task; Is 'turned off, Windows says nothing' (@(Toasts).Count -eq 0) (@(Toasts).Count); Begin-App
            Switch-Messages; Is 'Windows knows it again' (Test-Path 'HKCU:\Software\Classes\AppUserModelId\JSY.WSLManager'); Kill-App; Run-Task; Is 'turned on again, the message comes' (@(Toasts).Count -eq 1) (@(Toasts).Count); Begin-App
        }
        Part 'The stick is back' {
            Switch-On 'stick'; Kill-App; Run-Task; Is 'the backup is made on it' (@(Get-ChildItem 'S:\Backups' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -eq 1) ((Get-ChildItem 'S:\Backups' -Name -ErrorAction SilentlyContinue) -join ', ')
            Is 'and Windows takes the message back' (@(Toasts).Count -eq 0) ((Toasts) -join "`n"); Begin-App; Picture '124-good'
        }
        Say "      wrong lines in the log: $(@((Log) -match 'Unexpected|Exception').Count)"
    }
    elseif ($part -eq 'voice') {
        # The way with Narrator and the keyboard alone. After each key Narrator itself says what it said last.
        Add-Type -Namespace Try -Name Keys -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, System.UIntPtr extra); [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr window);'
        function Far($k) { ($k -ge 0x21 -and $k -le 0x28) -or $k -in 0x2D, 0x2E }
        function Key([byte[]]$keys) { foreach ($k in $keys) { [Try.Keys]::keybd_event($k, [byte][Try.Keys]::MapVirtualKey($k, 0), $(if (Far $k) { 1 } else { 0 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 }; [array]::Reverse($keys); foreach ($k in $keys) { [Try.Keys]::keybd_event($k, [byte][Try.Keys]::MapVirtualKey($k, 0), $(if (Far $k) { 3 } else { 2 }), [UIntPtr]::Zero); Start-Sleep -Milliseconds 40 } }
        function Heard { [Windows.Forms.Clipboard]::Clear(); Key 0x2D, 0x11, 0x58; for ($i = 0; $i -lt 12; $i++) { Start-Sleep -Milliseconds 150; if ([Windows.Forms.Clipboard]::ContainsText()) { return ([Windows.Forms.Clipboard]::GetText() -replace '\s+', ' ') } }; '(nothing)' }
        $TAB = 9; $ENTER = 13; $ESC = 27; $SPACE = 32; $SHIFT = 16; $CTRL = 17; $DOWN = 0x28; $UP = 0x26; $RIGHT = 0x27; $LEFT = 0x25
        $script:mute = 0; $script:said = 0
        function Focus { try { $c = $A::FocusedElement.Current; [pscustomobject]@{ Name = ($c.Name -replace [char]0xA0, ' '); Kind = ($c.ControlType.ProgrammaticName -replace 'ControlType.', ''); Id = $c.AutomationId; Program = (Get-Process -Id $c.ProcessId).Name } } catch { [pscustomobject]@{ Name = '?'; Kind = '?'; Id = ''; Program = '' } } }
        # One key, then what has the focus and what Narrator said. It has to say something, and the name of what has the focus.
        function Step([byte[]]$keys, $note = '') {
            Key $keys; Start-Sleep -Milliseconds 1700; $f = Focus; $h = Heard; $script:said++
            $first = ($f.Name -split "[$([char]0xB7),.]")[0].Trim(); $good = $h -ne '(nothing)' -and $f.Name -and ($h -replace '\W', '') -like "*$(($first -replace '\W', '') -replace '[\[\]]', '')*"
            if (!$good) { $script:mute++ }
            Say "$(if ($good) { '      ' } else { '   ?  ' })$note[$($f.Kind) $($f.Name)] -> $h"; $script:at = $f
        }
        function Walk($n) { $first = $null; for ($i = 0; $i -lt $n; $i++) { Step $TAB; $key = "$($script:at.Kind) $($script:at.Name)"; if ($i -eq 0) { $first = $key } elseif ($key -eq $first) { break } } }
        # Goes on with Tab until this has the focus.
        function To($name, $n = 45) { for ($i = 0; $i -lt $n; $i++) { if ((Focus).Name -like $name) { return $true }; Key $TAB; Start-Sleep -Milliseconds 250 }; $false }
        function Front { $null = [Try.Keys]::SetForegroundWindow((Get-Process 'WSL Manager').MainWindowHandle); Start-Sleep 1 }
        # What Narrator says by itself while something goes on.
        # Asked twice without news between, Narrator repeats its own answer "Copied last phrase to clipboard". That is no word about the app, so what it said before counts.
        function Listen($seconds, $end) {
            $last = ''; $till = $clock.Elapsed.TotalSeconds + $seconds
            while ($clock.Elapsed.TotalSeconds -lt $till) {
                Start-Sleep 2; $isEnd = $end -and (@(Texts) -like "*$end*"); if ($isEnd) { Start-Sleep 3 }
                # To hear the last words takes keys, and these silence what Narrator says just then. So after the first steps it stays undisturbed until the end is on the screen.
                if (!$isEnd -and $end -and $clock.Elapsed.TotalSeconds -gt $till - $seconds + 15) { continue }
                $h = Heard; if ($h -notlike 'Copied last phrase*' -and $h -ne '(nothing)' -and $h -ne $last) { Say "      by itself -> $h"; $last = $h }
                if ($isEnd) { break }
            }
            $last
        }
        # Goes on with Tab until a field of this kind has the focus.
        function ToKind($kind, $name, $n = 45) { for ($i = 0; $i -lt $n; $i++) { $f = Focus; if ($f.Kind -eq $kind -and $f.Name -like $name) { return $true }; Key $TAB; Start-Sleep -Milliseconds 250 }; $false }
        # A page or a question of an earlier part can still be open, so the app starts anew.
        Kill-App; Begin-App; Start-Process narrator.exe; Start-Sleep 12; Get-Process wslsettings -ErrorAction SilentlyContinue | Stop-Process -Force
        if (Named 'Show the list') { Press 'Show the list'; Start-Sleep 2 }; Close-Panel; Press 'Linux'; Front
        Part 'Narrator: the rows with the arrows' {
            Is 'Tab reaches the list' (ToKind 'ListItem' '*'); foreach ($k in $DOWN, $DOWN, $UP, $UP, $DOWN) { Step $k 'arrow '; Start-Sleep 2; Say "      two seconds later -> $(Heard)" }
        }
        Part 'Narrator: the details of a row and back' {
            Front; Is 'Tab reaches the menu button' (To 'More for *'); $before = Focus; Step $ENTER 'Enter '; Say "      on: $((Focus).Name)"; Step $ENTER 'Enter '; Start-Sleep 2; Say "      -> $(Heard) [$((Focus).Kind) $((Focus).Name)]"; Picture '71-details'; Walk 30
            Key $ESC; Start-Sleep 2; $after = Focus; Say "      before: $($before.Kind) $($before.Name) | after: $($after.Kind) $($after.Name) -> $(Heard)"
        }
        Part 'Narrator: one installation with a refused name' {
            Press 'Linux'; Front; Is 'Tab reaches Install Linux' (To 'Install Linux*'); Step $ENTER 'Enter '; Start-Sleep 2
            Is 'Tab reaches Change' (To 'Change: Name and place'); Step $ENTER 'Enter '; Start-Sleep 1; Say "      then: $((Focus).Kind) $((Focus).Name)"
            Is 'Tab reaches the name' (ToKind 'Edit' '*ame*'); if ((Focus).Name -like 'Your name*') { Key $TAB; Is 'Tab reaches the second name' (ToKind 'Edit' 'Name*') }
            # Debian is there in every state that this part can start from. Ubuntu is there only when an earlier part made it.
            Say "      at: $((Focus).Name)"; Key $CTRL, 0x41; foreach ($c in 'DEBIAN'.ToCharArray()) { Key ([byte]$c) }; Start-Sleep 2; Say "      typed -> $(Heard)"
            Step $TAB 'after a name that is taken '; Picture '77-taken'
            Is 'Tab goes on to Install' (To 'Install U*'); Step $ENTER 'Install with that name '; Start-Sleep 1; Say "      -> $(Heard) [$((Focus).Kind) $((Focus).Name)]"
            Is 'back at the name' (ToKind 'Edit' 'Name*'); Key $CTRL, 0x41; foreach ($c in 'VOICE'.ToCharArray()) { Key ([byte]$c) }; Start-Sleep 2; Say "      a good name -> $(Heard)"; Step $TAB 'after a good name '
            Is 'Tab reaches Install' (To 'Install U*'); Key $ENTER; Start-Sleep 3; Say "      it begins -> $(Heard) [$((Focus).Kind) $((Focus).Name)]"; Picture '78-installs'
            $h = Listen 900 'is ready'; Picture '79-ready'; Say "      at the end: $h [$((Focus).Kind) $((Focus).Name)]"; Is 'Narrator says that it is ready' ($h -like '*ready*') $h
        }
        Say "      $script:said steps, $script:mute without the name of what has the focus"
        # It runs with more rights than a program of the desktop, so allow.ps1 ends it.
        Switch-On 'quiet'; Is 'Narrator is off' (!(Get-Process Narrator -ErrorAction SilentlyContinue)); Switch-Off 'quiet'
    }
    elseif ($part -eq 'folder') {
        # One portable folder: the program at the top, App and Data. The app writes only into Data, the folder can move, and a newer version takes the place of App and the program.
        $new = "$trial\New"; $moved = "$trial\Dosar nou $([char]0x219)i vechi\wsl-manager"
        function Use($folder) { $script:place = $folder; $script:app = "$folder\WSL Manager.exe" }
        function Sums($folder) { @(Get-ChildItem "$folder\App", "$folder\WSL Manager.exe" -Recurse -File | Get-FileHash | ForEach-Object { "$($_.Hash) $($_.Path.Substring($folder.Length))" } | Sort-Object) }
        function Task-Leads { $name = "$(Get-Content "$place\Data\Linux\Plans\task.txt" -ErrorAction SilentlyContinue)".Trim(); if ($name) { "$((Get-ScheduledTask $name -ErrorAction SilentlyContinue).Actions.Execute)".Trim('"') } }
        function Link-Leads { "$((Get-ItemProperty 'HKCU:\Software\Classes\jsy-wslmanager\shell\open\command' -ErrorAction SilentlyContinue).'(default)')".Split('"')[1] }
        # The settings without the place of the program and of its window, which change by themselves.
        function Kept { $all = Get-Content "$place\Data\settings.json" -Raw | ConvertFrom-Json; (@($all.PSObject.Properties | Where-Object Name -NotMatch '^(program|window)' | Sort-Object Name | ForEach-Object { "$($_.Name)=$($_.Value | ConvertTo-Json -Compress -Depth 9)" }) -join '; ') }
        function Same-As-Before($settings, $plan) {
            $said = (Texts) -join ' | '; Is 'the list has Debian' ($said -like '*Debian*') $said; Is 'nothing went wrong at the start' (@((Log) -match 'Unexpected|Exception').Count -eq $script:faults) ((Log) -match 'Unexpected|Exception' | Select-Object -Last 1)
            Is 'the settings are as before' ((Kept) -eq $settings) "$(Kept) <> $settings"; Is 'the automatic backup is as before' ((Plan) -and (Plan).Name -eq $plan) (Plan).Name
        }
        function Leads-Here { Is 'the task of Windows starts the program at its new place' ((Task-Leads) -eq $app) (Task-Leads); Is 'a message of Windows opens the program at its new place' ((Link-Leads) -eq $app) (Link-Leads) }
        $script:faults = @((Log) -match 'Unexpected|Exception').Count
        Add-Type -AssemblyName System.IO.Compression.FileSystem; if (!(Test-Path $new)) { [IO.Compression.ZipFile]::ExtractToDirectory("$trial\app.zip", $new) }
        Part 'What the app wrote so far' {
            $top = @(Get-ChildItem $new -Name); $in = @(Get-ChildItem "$new\wsl-manager" -Name | Sort-Object); Is 'the archive holds one folder' (($top -join ', ') -eq 'wsl-manager') ($top -join ', '); Is 'with App, Data and the program' (($in -join ', ') -eq 'App, Data, WSL Manager.exe') ($in -join ', ')
            Is 'Data is empty there' (@(Get-ChildItem "$new\wsl-manager\Data" -Force).Count -eq 0)
            $in = @(Get-ChildItem $place -Name -Force | Sort-Object); Is 'after all this work nothing else is there' (($in -join ', ') -eq 'App, Data, WSL Manager.exe') ($in -join ', ')
            Is 'App and the program are as they came' (!(Compare-Object (Sums $place) (Sums "$new\wsl-manager"))) ((Compare-Object (Sums $place) (Sums "$new\wsl-manager") | Select-Object -First 5 | ForEach-Object InputObject) -join ', ')
            Only-Data $place (Written $app)
        }
        Part 'The folder moves while work is open' {
            Switch-On 'stick'; Goes-To 'E:\Moved'; $settings = Kept; $plan = (Plan).Name; Is 'before: the task leads to this program' ((Task-Leads) -eq $app) (Task-Leads); Is 'before: the messages lead to this program' ((Link-Leads) -eq $app) (Link-Leads)
            # A small Debian is backed up in twenty seconds. The work has to be open when the program is killed, so there is more to copy.
            $open = @(Automatic | Where-Object State -notin 'Done', 'GivenUp'); Is 'no automatic backup is on its way' (!$open) (($open | ForEach-Object { Told-By $_ }) -join ' / ')
            $null = InLinux 'head -c 2500000000 /dev/urandom >~/large; sync'; Menu 'Debian' 'Back up now'; Maybe 'Close them and back up' 6; Start-Sleep 6; Kill-App; Is 'half a backup is there' ([bool](Get-ChildItem 'C:\', 'E:\' -Depth 2 -File -Filter 'Debian-*.unfinished' -ErrorAction SilentlyContinue)) ((Get-ChildItem 'C:\', 'E:\' -Depth 2 -File -Filter 'Debian-*' -ErrorAction SilentlyContinue).FullName -join ', ')
            $null = New-Item -ItemType Directory -Force (Split-Path $moved); Move-Item -LiteralPath $place $moved; Use $moved; Begin-App; Picture '140-moved'; Say ((Texts) -join ' | ')
            $null = Until 'Continue' 60; Is 'the open backup is offered' ([bool](Named 'Continue')) ((Texts) -join ' | '); Press 'Continue'; Is 'it goes on and ends well' (Ends 'Debian is backed up' 3600) ((Texts) -join ' | '); Close-Panel
            Same-As-Before $settings $plan; Leads-Here; Is 'nothing is written at the old place' (!(Test-Path "$trial\App")); $null = InLinux 'rm -f ~/large; sync'
            Kill-App; Due; Run-Task; Is 'closed, the automatic backup is made from there' (@(Get-ChildItem 'E:\Moved' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -ge 1) ((Get-ChildItem 'E:\Moved' -Name -ErrorAction SilentlyContinue) -join ', '); Begin-App
        }
        Part 'A newer version takes the place of App and the program' {
            $settings = Kept; $plan = (Plan).Name; Kill-App; Remove-Item -LiteralPath "$place\App", "$place\WSL Manager.exe" -Recurse -Force; Copy-Item "$new\wsl-manager\App", "$new\wsl-manager\WSL Manager.exe" $place -Recurse
            Begin-App; Picture '141-newer'; Same-As-Before $settings $plan; Leads-Here
        }
        Part 'The folder comes back' { $settings = Kept; $plan = (Plan).Name; Kill-App; Move-Item -LiteralPath $moved "$trial\App"; Use "$trial\App"; Begin-App; Same-As-Before $settings $plan; Leads-Here }
        if (Test-Path "$trial\earlier.zip") {
            Part 'The data of an earlier version' {
                # The earlier version works with the same Linux. Then its Data goes into the new folder, as the manual says.
                Kill-App; Remove-Item -LiteralPath "$trial\Earlier", "$trial\Next" -Recurse -Force -ErrorAction SilentlyContinue; [IO.Compression.ZipFile]::ExtractToDirectory("$trial\earlier.zip", "$trial\Earlier"); Use (Get-ChildItem "$trial\Earlier" -Filter 'WSL Manager.exe' -Recurse | Select-Object -First 1).DirectoryName
                Begin-App; Goes-To 'E:\Earlier'; Press 'Settings'; Start-Sleep 3; Choose 'Look' 'Dark'; Start-Sleep 3; Picture '142-earlier'; $settings = Kept; $plan = (Plan).Name; Kill-App
                [IO.Compression.ZipFile]::ExtractToDirectory("$trial\app.zip", "$trial\Next"); Copy-Item "$place\Data\*" "$trial\Next\wsl-manager\Data" -Recurse; $script:faults = @((Log) -match 'Unexpected|Exception').Count
                Use "$trial\Next\wsl-manager"; Begin-App; Picture '143-next'; Say ((Texts) -join ' | '); Same-As-Before $settings $plan; Is 'the task starts the new program' ((Task-Leads) -eq $app) (Task-Leads)
                Kill-App; Due; Run-Task; Is 'the automatic backup goes on' (@(Get-ChildItem 'E:\Earlier' -Filter 'Debian-*.tar.gz' -ErrorAction SilentlyContinue).Count -ge 1) ((Get-ChildItem 'E:\Earlier' -Name -ErrorAction SilentlyContinue) -join ', ')
                Begin-App; Close-Panel; Press 'Linux'; Menu 'Debian' 'Backups and details'; Press 'Automatic backup*'; Start-Sleep 3; $null = Answer 'Turn it off', 'Turn off' 20; Start-Sleep 5; $left = @((Get-ScheduledTask -TaskPath '\' | Where-Object TaskName -Like 'WSL Manager*').Actions.Execute); Is 'turned off, no task is left of it' (!($left -like '*\Next\*')) ($left -join ', '); Kill-App
                Use "$trial\App"; Begin-App
            }
        }
        Part 'The first start of an ordinary account' {
            # Another person without the rights of an administrator, who never had this app or a Linux.
            Kill-App; Use "$trial\Ana\wsl-manager"; $secret = ConvertTo-SecureString (Get-Content "$trial\ana.txt") -AsPlainText -Force; $ana = New-Object Management.Automation.PSCredential 'Ana', $secret
            # The first program of an account makes its profile. Windows lets nobody wait for a program of another account that has ended already.
            Start-Process cmd.exe '/c exit' -Credential $ana -LoadUserProfile -WorkingDirectory 'C:\'; for ($i = 0; $i -lt 60 -and !(Test-Path 'C:\Users\Ana'); $i++) { Start-Sleep 1 }; Start-Sleep 10; Switch-On 'watch'; Switch-Off 'watch'
            Start-Process $app -Credential $ana -LoadUserProfile -WorkingDirectory 'C:\'; # Without anything on the drives the form for the first Linux comes. When an earlier part left a backup there, the app offers it, and the form is one press away.
            $left = @(Get-ChildItem 'C:\Linux', 'E:\' -Recurse -Depth 2 -File -Include '*.tar.gz', '*.vhdx' -ErrorAction SilentlyContinue)
            if ($left) { Is 'what lies on the drives is offered' (Until 'Your Linux from before is here' 60) "$($left.FullName -join ', ') / $((Texts) -join ' | ')"; Picture '144-found'; Press 'Install a new Linux instead' }
            Is 'the form for the first Linux is there' (Until 'Install Ubuntu' 60) ((Texts) -join ' | '); Start-Sleep 5; Picture '144-ordinary'
            Is 'it has its settings in its own folder' (Test-Path "$place\Data") ((Get-ChildItem $place -Name) -join ', '); $files = Written $app; Only-Data $place $files; Set-Content "$out\first-start.txt" $files -Encoding UTF8
            Switch-On 'end'; Switch-Off 'end'; Use "$trial\App"; Begin-App
        }
        Say "      wrong lines in the log: $(@((Log) -match 'Unexpected|Exception').Count)"
    }
    elseif ($part -eq 'locked') {
        # On a locked PC everybody can read a message, so it names no Linux. This part is the last one: turn.py restarts the VM, because a locked desktop takes no more steps.
        Add-Type -Namespace Try -Name Lock -MemberDefinition '[DllImport("user32.dll")] public static extern bool LockWorkStation();'
        # The part "folder" left a plan to a drive that is there. So it leads to the stick again, and the app itself finds out that the stick is away.
        if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Begin-App }
        Switch-On 'stick'; Goes-To 'S:\Backups'; Kill-App; Switch-Off 'stick'; Is 'the stick is away' (!(Test-Path 'S:\')); Due; Run-Task
        [Windows.UI.Notifications.ToastNotificationManager]::History.Clear('JSY.WSLManager'); Remove-Item "$trial\App\Data\Linux\Heard.json" -ErrorAction SilentlyContinue; Due
        $null = [Try.Lock]::LockWorkStation(); Start-Sleep 5; Is 'the PC is locked' ([bool](Get-Process LogonUI -ErrorAction SilentlyContinue)); Run-Task
        $said = @(Toasts); $said | ForEach-Object { Say "      $_" }; Is 'the message comes on the locked PC too' ($said.Count -eq 1) $said.Count
        Is 'it names no Linux and no drive' ("$said" -and "$said" -notmatch 'Debian</text>|Debian has|Drive S') "$said"; Is 'it says that a backup needs somebody' ("$said" -like '*An automatic backup needs you*') "$said"
    }
    else {
        # The window from before the press is still there when no restart came. So the start of Windows itself has to be a new one.
        $isNew = [long](Boot) - [long](Get-Content "$out\boot.txt") -gt 100000000; Is 'Windows restarted after the press' $isNew ((Texts) -join ' | ')
        if (!$isNew) {
            Picture '6-no-restart'
            Get-WinEvent -FilterHashtable @{ LogName = 'System', 'Application'; StartTime = (Get-Date).AddMinutes(-20) } -ErrorAction SilentlyContinue | Where-Object { $_.LevelDisplayName -ne 'Information' -or $_.ProviderName -in 'User32', 'Application Popup', 'Microsoft-Windows-WindowsUpdateClient' } |
                Select-Object -First 60 | ForEach-Object { Say "      $($_.TimeCreated.ToString('HH:mm:ss')) $($_.ProviderName) $($_.Id) $(("$($_.Message)" -split "`n")[0])" }
            New-Item -ItemType File "$out\no-restart" | Out-Null; throw 'Nothing behind this can work.'
        }
        Is 'it opened by itself after the restart' (Until 'Debian' 60) ((Texts) -join ' | '); Picture '6-goes-on'
        $isReady = Until 'Debian is ready' 170; Is 'Debian is ready, and nobody pressed anything' $isReady ((Texts) -join ' | '); Picture '7-ready'
        if (!$isReady) {
            # The other jobs need a Linux all the same.
            if (!(Get-Process 'WSL Manager' -ErrorAction SilentlyContinue)) { Start-Process $app; $null = Until 'Settings' 60; Start-Sleep 4 }
            if (Named 'Try again') { Press 'Try again' } elseif (Named 'Continue') { Press 'Continue' } else { Press 'Debian'; Start-Sleep 1; Press 'Install Debian' }
            Is 'after a press Debian is ready' (Until 'Debian is ready' 300) ((Texts) -join ' | '); Picture '7-ready-late'
        }
        Say ((Texts) -join ' | ')
        Is 'nothing is left for the next login' (@(Once).Count -eq 0)
        Press 'Show the list'; Is 'the list has it' (Until 'Your Linux works' 20) ((Texts) -join ' | '); Start-Sleep 1; Picture '8-list'; Say ((Texts) -join ' | ')
        $env:WSL_UTF8 = '1'
        $who = & wsl.exe -d Debian --exec sh -c 'id -un; sudo -n id -un' 2>&1 | Out-String
        Is 'its login and sudo work' (@($who -split '\s+' | Where-Object { $_ }).Count -eq 2 -and $who -match 'root') $who
        $before = @(Get-Process -Name wsl, WindowsTerminal, conhost, OpenConsole -ErrorAction SilentlyContinue).Count
        Press 'Open'; Start-Sleep 8; Picture '9-opened'
        Is 'Open brings a window of Linux' (@(Get-Process -Name wsl -ErrorAction SilentlyContinue).Count -gt 0) $before
    }
    $whole = $true
}
catch { Is $part $false "$($_.Exception.Message) $($_.InvocationInfo.PositionMessage)"; $whole = $true }
# Whatever happened, the next part begins at once. A part that could not even say what stopped it leaves a file, and later.ps1 says it.
finally {
    if ($called -eq 'guard-copy') { Get-Process 'WSL Manager' -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2; Copy-Item -LiteralPath "$trial\kept.exe" $app -Force }
    if (!$whole) { Set-Content "$out\$called.silent" "$($Error[0])" }
    Copy-Item "$place\Data\log.txt" "$out\log-$called.txt" -ErrorAction SilentlyContinue
    New-Item -ItemType File "$out\$called.ended" -Force | Out-Null
}
