# Builds the app and puts the ZIP in artifacts/release. The app for Windows is built on Linux. The tests have a run of their own, workflows/complete.yml.
param([Parameter(Mandatory)][ValidateSet('win-x64')][string]$Runtime)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
Set-Location "$PSScriptRoot/.."

bash app/build.sh
bash app/pack.sh artifacts/release
