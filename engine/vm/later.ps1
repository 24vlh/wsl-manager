if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# With normal rights, after the restart that the window itself began. One part after the other, also when one goes wrong.
# It runs once, to the end of all parts, and shown.ps1 reads the report meanwhile. A new call every four minutes would open a window of PowerShell each time, and that closes a menu that is open just then.
$trial = 'C:\Trial'; $out = "$trial\Out"
# shown.ps1 reads the report meanwhile, and Add-Content fails as long as it does. See Note in drive.ps1.
function Wrong($what) {
    for ($try = 1; ; $try++) {
        try {
            $to = New-Object IO.StreamWriter((New-Object IO.FileStream "$out\report.txt", 'Append', 'Write', 'ReadWrite'), (New-Object Text.UTF8Encoding $false))
            try { $to.WriteLine("         WRONG  $what") } finally { $to.Dispose() }
            return
        } catch { if ($try -ge 50) { throw }; Start-Sleep -Milliseconds 200 }
    }
}
# parts.txt can name fewer of them. "after" always comes first.
$parts = if (Test-Path "$PSScriptRoot\parts.txt") { @('after') + (Get-Content "$PSScriptRoot\parts.txt").Split(',') } else { 'after', 'work', 'others', 'stops', 'newer', 'last', 'three', 'held', 'message', 'folder', 'voice', 'locked' }
# only-PART.txt can name fewer points of one part. drive.ps1 looks for it beside itself.
Copy-Item "$PSScriptRoot\only-*.txt" $trial
foreach ($part in $parts) {
    if (Test-Path "$out\no-restart") { break }
    $script = if ($part -eq 'broken') { "$trial\broken.ps1" } else { "$trial\drive.ps1" }
    if (!(Test-Path "$out\$part.begun")) { New-Item -ItemType File "$out\$part.begun" | Out-Null; Start-Process powershell.exe "-NoLogo -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File $script $part" }
    $till = (Get-Item "$out\$part.begun").CreationTime.AddMinutes(75); $gone = 0
    while (!(Test-Path "$out\$part.ended")) {
        Start-Sleep 2
        # A part that hangs, or whose script is gone, ends here. The next one goes on all the same.
        $run = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" | Where-Object CommandLine -Like "*-File $script $part*"); $gone = if ($run) { 0 } else { $gone + 1 }
        $why = if ((Get-Date) -gt $till) { 'had no end after 75 minutes' } elseif ($gone -gt 5) { 'has no script any more, and it did not say its end' }
        if (!$why -or (Test-Path "$out\$part.ended")) { continue }
        $run | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }
        Wrong "$part $why"; New-Item -ItemType File "$out\$part.ended" | Out-Null
    }
    if (Test-Path "$out\$part.silent") { Wrong "$part broke off and could not say why: $(Get-Content "$out\$part.silent" -Raw)" }
}
# A folder that is there already would get the newer one inside it.
Remove-Item -LiteralPath "$out\data" -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item "$trial\App\Data" "$out\data" -Recurse -Force -Exclude '*.wsl', '*.lock' -ErrorAction SilentlyContinue
Compress-Archive (Get-ChildItem $out -Exclude '*.lock').FullName "$PSScriptRoot\result.zip" -Force
if (Test-Path "$out\no-restart") { 'THE RESTART DID NOT COME' } else { 'FINISHED' }
