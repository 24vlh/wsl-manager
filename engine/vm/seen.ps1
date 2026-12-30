if ((Get-CimInstance Win32_ComputerSystem).Model -ne 'Virtual Machine') { throw 'Only for the test VM.' }
# Is a person signed in, with the desktop there and no lock before it?
$person = (Get-CimInstance Win32_ComputerSystem).UserName; $shell = @(Get-Process explorer -ErrorAction SilentlyContinue | Where-Object SessionId -gt 0).Count; $lock = @(Get-Process LogonUI -ErrorAction SilentlyContinue).Count
"signed in: $([bool]$person), desktop: $shell, lock: $lock"
if (!$person -or !$shell -or $lock) { exit 3 }
