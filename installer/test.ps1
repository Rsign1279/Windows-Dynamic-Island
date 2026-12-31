<#
.SYNOPSIS
  Installs, launches, upgrades and uninstalls a built setup silently, and checks what it leaves behind.
.DESCRIPTION
  Meant for a disposable machine (CI): it replaces an existing ISLAND installation.
  -RequireLaunch makes it an error when the installed app does not stay running.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Published, [switch]$RequireLaunch)
$ErrorActionPreference = 'Stop'
trap { Write-Host "::error title=installer/test.ps1::$_"; exit 1 }

$app = "$env:LOCALAPPDATA\Programs\ISLAND"
$exe = "$app\Island.exe"
$data = "$env:LOCALAPPDATA\Island"
$shortcut = "$([Environment]::GetFolderPath('Programs'))\ISLAND.lnk"
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$logs = New-Item "$PWD\artifacts\installer-logs" -ItemType Directory -Force

function Assert($condition, $what) { if ($condition) { "ok: $what" } else { throw "Failed: $what" } }
function RunValue { (Get-ItemProperty $runKey -Name ISLAND -ErrorAction Ignore).ISLAND }
function Running { Get-Process Island -ErrorAction Ignore | Where-Object Path -eq $exe }
function WaitFor([scriptblock]$condition, [int]$seconds) {
    for ($i = 0; $i -lt $seconds * 4; $i++) { if (& $condition) { return $true }; Start-Sleep -Milliseconds 250 }
    return $false
}
# A handle kept open here would make the next instance believe that ISLAND is already running.
function HoldsMutex {
    $mutex = $null
    if (-not [Threading.Mutex]::TryOpenExisting('Local\IslandApp', [ref]$mutex)) { return $false }
    $mutex.Dispose()
    return $true
}
# Start-Process -Wait would also wait for the app that the setup starts.
function Install($log, [string[]]$more) {
    $process = Start-Process $Setup (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$logs\$log.log`"") + $more) -PassThru
    if (-not $process.WaitForExit(180000)) { throw "$log did not finish in 3 minutes" }
    Assert ($process.ExitCode -eq 0) "$log exits 0 (was $($process.ExitCode))"
}

Install 'install' '/TASKS=startup'
$different = Get-ChildItem $Published -Recurse -File | Where-Object {
    $installed = Join-Path $app ([IO.Path]::GetRelativePath($Published, $_.FullName))
    -not (Test-Path -LiteralPath $installed) -or (Get-FileHash -LiteralPath $installed).Hash -ne (Get-FileHash -LiteralPath $_.FullName).Hash
}
Assert (-not $different) "installed files match the published folder $different"
Assert (Test-Path $shortcut) 'Start menu entry exists'
Assert ((RunValue) -eq "`"$exe`"") 'sign-in entry points at the installed app'
$entry = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\*' | Where-Object DisplayName -like 'ISLAND *'
Assert ($entry.InstallLocation.TrimEnd('\') -eq $app) 'registered for this user only'
Assert (-not (Running)) 'a silent first install does not start the app'

Start-Process $exe
$launched = (WaitFor { HoldsMutex } 30) -and (Running)
if ($launched) { 'ok: the installed app runs' }
elseif ($RequireLaunch) { throw 'The installed app did not stay running' }
else { Write-Host '::warning title=installer/test.ps1::The app does not stay running yet, so closing it during an upgrade was not tested' }

# The user turned the setting off in the app; an upgrade must respect that and must close and reopen the app.
Remove-ItemProperty $runKey -Name ISLAND
$before = (Running).Id
Install 'upgrade' '/TASKS=startup'
Assert ($null -eq (RunValue)) 'an upgrade does not turn start at sign-in back on'
if ($launched) {
    Assert (WaitFor { (Running) -and (Running).Id -ne $before } 30) 'an upgrade closes the running app and starts the new one'
    Assert ((Get-Content "$logs\upgrade.log" -Raw) -match 'it has exited: 1') 'the running app quit when asked, without being ended'
}

Set-ItemProperty $runKey -Name ISLAND -Value "`"$exe`""
$hadData = Test-Path $data
New-Item "$data\installer-test.txt" -ItemType File -Force | Out-Null
$uninstaller = $entry.UninstallString.Trim('"')
Start-Process $uninstaller '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$logs\uninstall.log`""
Assert (WaitFor { -not (Test-Path $app) } 60) 'uninstall removes the program folder'
Assert (WaitFor { (Get-Content "$logs\uninstall.log" -Raw) -match 'Uninstallation process succeeded' } 10) 'uninstall succeeds'
Assert (-not (Running)) 'uninstall closes the app'
Assert ($null -eq (RunValue)) 'uninstall removes the sign-in entry'
Assert (-not (Test-Path $shortcut)) 'uninstall removes the Start menu entry'
Assert (-not (Test-Path $entry.PSPath)) 'uninstall removes its registration'
Assert ((Get-Content "$logs\uninstall.log" -Raw) -match 'Removing agent integrations: exit code 0') 'uninstall removes agent integrations'
Assert (Test-Path "$data\installer-test.txt") 'a silent uninstall keeps user data'
Remove-Item "$data\installer-test.txt"
if (-not $hadData) { Remove-Item $data -Recurse }
