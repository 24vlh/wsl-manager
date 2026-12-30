if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# Two USB sticks. Each is a partition of its own at the end of drive C of this test VM, and both have the letter S when they are in. A virtual disk inside of a virtual disk would be simpler, but WSL is refused every disk that lies on one (seen in run 6).
# It runs as a task of the system, because this needs rights that the engine does not have.
# work.ps1 writes what it wants to do.txt: "in A 400" plugs stick A in after 400 ms, "out" pulls out whatever is in, also when a program reads from it, "simple" gives the one that is in the file system that most sticks have in a shop. Every line of done.txt is one that was done, with its time.
$ErrorActionPreference = 'Continue'; $ProgressPreference = 'SilentlyContinue'
$home2 = 'C:\Trial\Stick'; $null = New-Item -ItemType Directory $home2 -Force
function Say($text) { [IO.File]::AppendAllText("$home2\done.txt", ('{0:HH:mm:ss.fff} {1}' -f (Get-Date), $text) + "`r`n") }
function Disk-Part([string[]]$lines) { [IO.File]::WriteAllText("$home2\make.txt", ($lines -join "`r`n") + "`r`n"); $said = diskpart.exe /s "$home2\make.txt"; if ($LASTEXITCODE) { Say "diskpart $LASTEXITCODE $(($said -join ' ') -replace '\s+', ' ')" } }
$c = Get-Partition -DriveLetter C; $number = @{}; $isIn = ''
function Out-All { if ($script:isIn) { Disk-Part "select disk $($c.DiskNumber)", "select partition $($number[$script:isIn])", 'remove letter=S dismount'; $script:isIn = '' } }
function In-One($one) { Disk-Part "select disk $($c.DiskNumber)", "select partition $($number[$one])", 'online volume noerr', 'assign letter=S'; $script:isIn = $one }
if (Test-Path "$home2\numbers.txt") { Get-Content "$home2\numbers.txt" | ForEach-Object { $one, $at = $_ -split ' '; $number[$one] = [int]$at } }
else {
    Disk-Part "select disk $($c.DiskNumber)", "select partition $($c.PartitionNumber)", 'shrink desired=30000 minimum=20000'
    $free = (Get-Disk $c.DiskNumber).LargestFreeExtent; Say ('room for the sticks: {0:0.0} GB' -f ($free / 1GB))
    foreach ($one in 'A', 'B') {
        $part = New-Partition -DiskNumber $c.DiskNumber -Size ([math]::Floor($free / 2MB) * 1MB - 4MB)
        $null = $part | Format-Volume -FileSystem NTFS -NewFileSystemLabel "STICK-$one" -Force -Confirm:$false
        $number[$one] = $part.PartitionNumber; [IO.File]::AppendAllText("$home2\numbers.txt", "$one $($part.PartitionNumber)`r`n"); Say "made $one $($part.PartitionNumber)"
    }
}
Say 'ready'
while ($true) {
    if (Test-Path "$home2\do.txt") {
        try { $want = [IO.File]::ReadAllText("$home2\do.txt").Trim(); [IO.File]::Delete("$home2\do.txt") } catch { Start-Sleep -Milliseconds 20; continue }
        $what, $one, $later = $want -split ' '
        if ($later) { Start-Sleep -Milliseconds ([int]$later) }
        try { if ($what -eq 'in') { In-One $one } elseif ($what -eq 'simple') { $null = Format-Volume -DriveLetter S -FileSystem exFAT -Force -Confirm:$false } else { Out-All } ; Say $want } catch { Say "FAILED $want $_" }
    }
    Start-Sleep -Milliseconds 20
}
