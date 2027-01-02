# Goes through all screens of the window on the visible desktop: pictures in every look and language and with large text, every width, every stop of the Tab key, and the checks.
# A script gets four minutes. So each call does what fits, writes down what is done, and says GOING ON while more is left.
if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
$ErrorActionPreference = 'Stop'; $here = $PSScriptRoot; $clock = [Diagnostics.Stopwatch]::StartNew()
$app = "$here\app"; $out = "$here\out"; $did = "$here\did.txt"; $report = "$out\report.txt"
if (!(Test-Path $app)) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory("$here\screens.zip", $app)
    [void](New-Item -ItemType Directory -Force "$out\tour", "$out\review"); [IO.File]::WriteAllText($did, ''); [IO.File]::WriteAllText($report, '')
}
# Somebody may read the report meanwhile. Add-Content fails then, see Note in engine/vm/drive.ps1.
function Note([string[]]$lines) {
    for ($try = 1; ; $try++) {
        try {
            $to = New-Object IO.StreamWriter((New-Object IO.FileStream $report, 'Append', 'Write', 'ReadWrite'), (New-Object Text.UTF8Encoding $false))
            try { $to.WriteLine($lines -join "`r`n") } finally { $to.Dispose() }
            return
        } catch { if ($try -ge 50) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
# The screen of a new VM has 1024 by 768 points. There the window is squeezed, and the pictures show less than on the PC of a person. "small.txt" leaves it, to see just that.
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Screens {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] public struct Mode {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; public short Version, Driver, Size, Extra; public int Fields, X, Y, Turned, Fixed;
        public short Color, Duplex, YResolution, TrueType, Collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Form; public short LogPixels;
        public int Bits, Width, Height, Flags, Frequency, IcmMethod, IcmIntent, Media, Dither, Reserved1, Reserved2, PanningWidth, PanningHeight; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsW(string device, int number, ref Mode mode);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsW(ref Mode mode, int how);
    static Mode Empty() { var mode = new Mode(); mode.Size = (short)Marshal.SizeOf(typeof(Mode)); return mode; }
    public static string Enlarge() {
        var now = Empty(); EnumDisplaySettingsW(null, -1, ref now); if (now.Width >= 1600 && now.Height >= 1000) return now.Width + " x " + now.Height;
        var best = Empty(); for (int i = 0; ; i++) { var one = Empty(); if (!EnumDisplaySettingsW(null, i, ref one)) break; if (one.Bits == 32 && one.Width <= 1920 && one.Height <= 1200 && one.Width * one.Height > best.Width * best.Height) best = one; }
        if (best.Width < 1600 || best.Height < 1000) return "too small, at most " + best.Width + " x " + best.Height;
        // While the PC is very busy, Windows can refuse this for a moment.
        int answer = -1; for (int i = 0; i < 20 && answer != 0; i++) { if (i > 0) System.Threading.Thread.Sleep(1500); answer = ChangeDisplaySettingsW(ref best, 0); }
        return answer == 0 ? best.Width + " x " + best.Height : "too small, Windows answered " + answer; }
    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsW")] static extern int Usual(IntPtr none, int how);
    public static void Back() { Usual(IntPtr.Zero, 0); }
}
'@
if (!(Test-Path "$here\small.txt")) { $screen = [Screens]::Enlarge(); if ($screen -like 'too small*') { throw "The screen is $screen." }; if (!(Select-String -Path $report -Pattern '^Screen ' -Quiet)) { Note "Screen $screen"; "Screen $screen" }; Start-Sleep 3 }
# The app itself can be open still, from a part of the test before, and so can the welcome window of WSL, which comes with the first Linux. Such a window lies over the one that is photographed.
Get-Process 'WSL Manager', 'wslsettings' -ErrorAction SilentlyContinue | Stop-Process -Force
$open = @(Get-Process | Where-Object { $_.MainWindowHandle -ne 0 } | ForEach-Object { "$($_.ProcessName) `"$($_.MainWindowTitle)`"" }) -join ', '; Note "Open windows: $open"
function Covered([string]$who) {
    # Whatever comes now would show it too. So a picture of the whole screen stays, and the run ends here.
    Add-Type -AssemblyName System.Windows.Forms, System.Drawing
    $all = [Windows.Forms.SystemInformation]::VirtualScreen; $picture = New-Object Drawing.Bitmap $all.Width, $all.Height; $to = [Drawing.Graphics]::FromImage($picture)
    $to.CopyFromScreen($all.Location, [Drawing.Point]::Empty, $all.Size); $picture.Save("$here\covered.png"); $to.Dispose(); $picture.Dispose()
    if ($planted) { $planted.Kill(); Get-ChildItem "$out\review" -File | Remove-Item; Move-Item "$here\covered.png" "$here\planted.png" -Force; "PLANTED and found: $who"; 'GOING ON'; exit 3 }
    [Screens]::Back(); "COVERED $who"; exit 1
}
# "plant.txt": a window of another program lies over the app on purpose, once. The run has to stop with its name, and the next call goes on without it.
if (Test-Path "$here\plant.txt") {
    Remove-Item "$here\plant.txt"
    Add-Type -Namespace T -Name Top -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetWindowPos(System.IntPtr window, System.IntPtr after, int x, int y, int width, int height, uint how);'
    $planted = Start-Process charmap.exe -PassThru; for ($i = 0; $i -lt 40 -and $planted.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $planted.Refresh() }
    if (![T.Top]::SetWindowPos($planted.MainWindowHandle, [IntPtr](-1), 420, 320, 0, 0, 0x41)) { $planted.Kill(); throw 'The window that has to lie over the app could not be put there.' }
}
# Pictures and keys need the screen for themselves. The widths don't, so four of them run side by side.
$parts = 58; $rest = 14; $checks = 24; $wide = 16; $keys = 6
# After a correction only the screens that it changed.
if (Test-Path "$here\only.txt") { $env:ONLY_SCREENS = (Get-Content "$here\only.txt" -Raw).Trim(); $count = $env:ONLY_SCREENS.Split(',').Count; $parts = [Math]::Min($parts, [Math]::Ceiling($count / 3)); $rest = [Math]::Min($rest, [Math]::Ceiling($count / 8)) }
$all = @(1..$parts | ForEach-Object { ,@("review `"$out\review`" $_/$parts") }) + @(1..$checks | ForEach-Object { ,@("checks $_/$checks") }) +
    @(0..($wide / 4 - 1) | ForEach-Object { $from = 4 * $_; ,@(1..4 | ForEach-Object { "widths $($from + $_)/$wide" }) }) + @(1..$keys | ForEach-Object { ,@("tour `"$out\tour`" $_/$keys") }) +
    @(1..$rest | ForEach-Object { ,@("pictures `"$out`" $_/$rest") })
# "review.txt": only the pictures of every screen by itself. "checks.txt": only the checks, without a picture. "taken.txt": a run of the same build has the pictures of every screen already.
if (Test-Path "$here\review.txt") { $all = @($all | Where-Object { $_[0] -like 'review *' }) }
if (Test-Path "$here\taken.txt") { $all = @($all | Where-Object { $_[0] -notlike 'review *' }) }
if (Test-Path "$here\checks.txt") { $all = @($all | Where-Object { $_[0] -notlike 'review *' -and $_[0] -notlike 'pictures *' }) }
$done = @(Get-Content $did); $bad = 0; $second = "$here\second.txt"; if (!(Test-Path $second)) { [IO.File]::WriteAllText($second, '') }
function Launch([string]$words) {
    $info = New-Object Diagnostics.ProcessStartInfo "$app\Checks.exe", $($words -replace '^checks ', '')
    $info.UseShellExecute = $false; $info.RedirectStandardOutput = $true; $info.RedirectStandardError = $true; $info.StandardOutputEncoding = [Text.Encoding]::UTF8; $info.WorkingDirectory = $here
    $p = [Diagnostics.Process]::Start($info)
    [pscustomobject]@{ Words = $words.Replace("`"$out`" ", '').Replace("`"$out\review`" ", '').Replace("`"$out\tour`" ", ''); Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Wrong = $p.StandardError.ReadToEndAsync() }
}
$left = @($all | Where-Object { $_[0] -notin $done })
foreach ($group in $left) {
    # A part takes up to about 100 seconds, and Settings opens anew for every look and colour. Without the time for it, a part waits for the next call.
    if ($clock.Elapsed.TotalSeconds -gt $(if ($group[0] -like 'review *') { 70 } else { 115 })) { break }
    $begun = $clock.Elapsed.TotalSeconds
    foreach ($one in @($group | ForEach-Object { Launch $_ })) {
        $lines = @()
        if (!$one.Process.WaitForExit([int][Math]::Max(1000, (222 - $clock.Elapsed.TotalSeconds) * 1000))) { $one.Process.Kill(); $lines += 'STOPPED, it took too long'; $bad++ }
        $one.Process.WaitForExit()
        if ($one.Process.ExitCode -ne 0) { $bad++ }
        $lines = @("== $($one.Words), exit $($one.Process.ExitCode), $([int]($clock.Elapsed.TotalSeconds - $begun)) s") + $lines + $one.Out.Result.TrimEnd() + $one.Wrong.Result.TrimEnd()
        [IO.File]::AppendAllLines($report, [string[]]@($lines | Where-Object { $_ }))
        ($lines -join "`n").Substring(0, [Math]::Min(700, ($lines -join "`n").Length))
        if ($one.Process.ExitCode -eq 98) { Covered ([regex]::Match(($lines -join "`n"), '(?m)^COVERED (.*)').Groups[1].Value.Trim()) }
        # A check of the window names the program that it met there.
        if (($lines -join "`n") -match 'Another window covers [^:]*: \S+ of (?!Checks |WSL Manager )(\S+) is at') { Covered $Matches[1] }
    }
    # 99: a picture was not there within 30 seconds, which a busy PC can cause. The part runs once more, and both lines stay in the report.
    if ($one.Process.ExitCode -eq 99 -and $group[0] -notin @(Get-Content $second)) { [IO.File]::AppendAllLines($second, [string[]]@($group[0])); "ONCE MORE $($one.Words)"; continue }
    # Twice is no chance any more. The run ends with the name of the part, so that nobody takes the pictures for a whole set.
    if ($one.Process.ExitCode -eq 99) { [Screens]::Back(); throw "TWICE TOO SLOW: $($one.Words). The report says in which screen." }
    [IO.File]::AppendAllLines($did, [string[]]@($group[0])); $done += $group[0]
}
if ($planted) { $planted.Kill(); throw 'A window lay over the app on purpose, and nobody noticed it.' }
# What comes next on this desktop finds the screen as it was. Between two calls it stays, because each change is one that Windows can refuse.
if (!@($all | Where-Object { $_[0] -notin $done }).Count) { [Screens]::Back() }
# The pictures of the screens are fetched as soon as they are there. The rest goes on after that.
if ((Test-Path "$out\review\*") -and !(Test-Path "$here\review.zip") -and !@($all | Where-Object { $_[0] -like 'review *' -and $_[0] -notin $done }).Count) { Compress-Archive "$out\review\*" "$here\review.zip"; 'REVIEW READY' }
# The first ones are looked at before an hour of others follows, and the list of Linux systems is the picture of the README.
else {
    if ((Test-Path "$out\review\*") -and !(Test-Path "$here\first.zip")) { Compress-Archive "$out\review\*" "$here\first.zip"; 'FIRST READY' }
    if ((Test-Path "$out\review\List-dark.png") -and (Test-Path "$out\review\ListCalm-dark.png") -and !(Test-Path "$here\lists.zip")) { Compress-Archive "$out\review\List*" "$here\lists.zip"; 'LISTS READY' }
}
if (@($all | Where-Object { $_[0] -notin $done }).Count) { 'GOING ON' } else { Compress-Archive "$out\*" "$here\pictures.zip" -Force; 'ALL DONE' }
if ($bad) { exit 1 }
