if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# With normal rights, after the restart. Nobody presses anything: Windows has started the engine by itself, and it installs.
$here = $PSScriptRoot; $trial = 'C:\Trial'; $app = "$trial\App\wsl-manager.exe"; $end = (Get-Date).AddSeconds(215); $env:WSL_UTF8 = '1'
function Say($text) { Add-Content "$here\fresh.txt" $text -Encoding UTF8; $text }
function Is($what, $good, $more = '') { Say "$(if ($good) { '  good  ' } else { '  WRONG ' }) $what$(if (!$good) { "  $more" })" }
function Jobs { (& $app jobs 2>&1 | Out-String).Trim() }
while ((Get-Date) -lt $end -and ((Get-Process wsl-manager -ErrorAction SilentlyContinue) -or (Jobs) -match 'Running')) { Start-Sleep 3 }
if (Get-Process wsl-manager -ErrorAction SilentlyContinue) { 'GOING ON'; exit 3 }
$jobs = Jobs; Say "jobs after the restart: $jobs"; $list = & wsl.exe --list --verbose 2>&1 | Out-String
Is 'Debian is there, and nobody pressed anything' ($list -match 'Debian') $list
$who = & wsl.exe -d Debian --exec sh -c 'id -un; sudo -n id -un' 2>&1 | Out-String
Is 'it opens with its login, and sudo works' (($who -split '\s+' | Where-Object { $_ }) -join ' ' -eq 'alex root') $who
$left = @((Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\RunOnce' -ErrorAction SilentlyContinue).PSObject.Properties | Where-Object Name -Like 'WSL Manager*')
Is 'nothing is left for the next login' ($left.Count -eq 0) $left.Value
Get-ChildItem "$trial\App\Data\Jobs" -Filter *.json | ForEach-Object { Say (Get-Content $_.FullName -Raw) }
Copy-Item "$trial\install.txt" "$here\install.txt"
Compress-Archive "$here\fresh.txt", "$here\install.txt" "$here\result.zip" -Force
'FINISHED'
