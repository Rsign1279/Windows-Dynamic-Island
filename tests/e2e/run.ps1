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
    # Something on the image starts wsl.exe at random. Its elevated window asks to install WSL and takes the keyboard, which
    # closes our panel in the middle of a scenario. Here systray.exe runs in its place, which ends at once without a window.
    New-Item 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\wsl.exe' -Force |
        New-ItemProperty -Name Debugger -Value "$env:SystemRoot\System32\systray.exe" -Force | Out-Null
    # Edge opens its welcome window by itself, some time after the start.
    New-Item 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -Force | Out-Null
    'HideFirstRunExperience', 'StartupBoostEnabled', 'BackgroundModeEnabled' | ForEach-Object {
        New-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -Name $_ -Value ([int]($_ -like 'Hide*')) -Force | Out-Null
    }
    (New-Object -ComObject Shell.Application).MinimizeAll()
}
dotnet build "$root/tests/Island.E2E" -c Release -v q --nologo
if ($LASTEXITCODE) { exit 1 }
$player = "$root/tests/Island.TestMediaPlayer"
if (Test-Path $player) { dotnet build $player -c Release -v q --nologo; if ($LASTEXITCODE) { exit 1 } }
$exe = Get-ChildItem "$root/tests/Island.E2E/bin/Release" -Recurse -Filter Island.E2E.exe | Select-Object -First 1
# Everything that starts meanwhile, with its parent: when a panel closes unexpectedly, this tells who took the front.
if ($env:GITHUB_ACTIONS) { Register-CimIndicationEvent -ClassName Win32_ProcessStartTrace -SourceIdentifier started }
& $exe.FullName (Resolve-Path $AppDir) (Resolve-Path $OutDir) $Only
$result = $LASTEXITCODE
if ($env:GITHUB_ACTIONS) {
    $names = @{}
    Get-Process | ForEach-Object { $names[[uint32]$_.Id] = $_.ProcessName }
    $events = @(Get-Event -SourceIdentifier started -ErrorAction SilentlyContinue | ForEach-Object { $_.SourceEventArgs.NewEvent })
    $events | ForEach-Object { $names[$_.ProcessID] = $_.ProcessName }
    $events | ForEach-Object {
        '{0:HH:mm:ss.fff} {1} ({2}) from {3} ({4})' -f [DateTime]::FromFileTime($_.TIME_CREATED), $_.ProcessName, $_.ProcessID, $names[$_.ParentProcessID], $_.ParentProcessID
    } | Set-Content "$OutDir/processes.log"
}
exit $result
