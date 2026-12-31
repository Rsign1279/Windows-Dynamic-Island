# Runs the end-to-end scenarios against a published build on the current desktop.
# It moves the mouse and types, so do not use the PC while it runs.
param(
    [Parameter(Mandatory)][string]$AppDir,   # folder with Island.exe
    [Parameter(Mandatory)][string]$OutDir,   # screenshots, results.md, measurements.txt
    [string]$Only = ''                       # run scenarios whose name contains one of these, separated by |
)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $OutDir | Out-Null
$root = Resolve-Path "$PSScriptRoot/../.."
if ($env:GITHUB_ACTIONS) {
    # A fresh runner covers the desktop with first-run and server dialogs.
    'WWAHost', 'UserOOBEBroker', 'ServerManager', 'msedge', 'wsl' | ForEach-Object { Stop-Process -Name $_ -Force -ErrorAction SilentlyContinue }
    # Restarting Explorer would bring the privacy page back.
    New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\OOBE' -Force | New-ItemProperty -Name DisablePrivacyExperience -Value 1 -Force | Out-Null
    (New-Object -ComObject Shell.Application).MinimizeAll()
}
dotnet build "$root/tests/Island.E2E" -c Release -v q --nologo
if ($LASTEXITCODE) { exit 1 }
$player = "$root/tests/Island.TestMediaPlayer"
if (Test-Path $player) { dotnet build $player -c Release -v q --nologo; if ($LASTEXITCODE) { exit 1 } }
$exe = Get-ChildItem "$root/tests/Island.E2E/bin/Release" -Recurse -Filter Island.E2E.exe | Select-Object -First 1
& $exe.FullName (Resolve-Path $AppDir) (Resolve-Path $OutDir) $Only
exit $LASTEXITCODE
