<#
.SYNOPSIS
  Publishes ISLAND for one architecture as a self-contained folder: artifacts/publish/<x64|ARM64>.
.DESCRIPTION
  Needs Windows. island-hook.exe is compiled to native code, so the Visual Studio C++ build tools for the target
  architecture must be installed.
#>
[CmdletBinding()]
param(
    [ValidateSet('x64', 'ARM64')][string]$Platform = $(if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'ARM64' } else { 'x64' })
)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
trap { Write-Host "::error title=publish.ps1::$_"; exit 1 }
Set-Location (Split-Path $PSScriptRoot)

$rid = "win-$($Platform.ToLowerInvariant())"
$out = "$PWD\artifacts\publish\$Platform"
$hook = "$PWD\artifacts\hook\$Platform"
Remove-Item $out, $hook -Recurse -Force -ErrorAction Ignore

dotnet publish src/Island.App -c Release "-p:Platform=$Platform" -p:DebugType=none -o $out
dotnet publish src/Island.Hook -c Release -r $rid -p:DebugType=none -o $hook
Copy-Item "$hook\island-hook.exe" $out

# Ship the terms of everything redistributed in the folder. Packages without a license file are covered by THIRD-PARTY-NOTICES.
$licenses = New-Item "$out\licenses" -ItemType Directory
Copy-Item LICENSE "$out\LICENSE.txt"
Copy-Item THIRD-PARTY-NOTICES.md "$out\THIRD-PARTY-NOTICES.txt"
$assets = Get-Content src/Island.App/obj/project.assets.json -Raw | ConvertFrom-Json -AsHashtable
$root = @($assets.packageFolders.Keys)[0]
$packages = @($assets.libraries.Values | Where-Object type -eq 'package' | ForEach-Object path | Where-Object { $_ -notmatch 'buildtools' })
$runtime = (Get-Content "$out\Island.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
$packages += $runtime | ForEach-Object { "$($_.name.ToLowerInvariant()).runtime.$rid/$($_.version)" }
foreach ($package in $packages) {
    foreach ($file in Get-ChildItem "$root$package" -File | Where-Object Name -Match '^(license|notice|third-party-notices)\.txt$') {
        $target = New-Item "$licenses\$(($package -split '/')[0])" -ItemType Directory -Force
        Copy-Item $file $target
    }
}
foreach ($required in 'Island.exe', 'island-hook.exe', 'e_sqlite3.dll', 'Microsoft.ui.xaml.dll', 'licenses\microsoft.windowsappsdk.winui\license.txt',
    "licenses\microsoft.netcore.app.runtime.$rid\LICENSE.TXT") {
    if (-not (Test-Path "$out\$required")) { throw "The published folder has no $required" }
}

$files = Get-ChildItem $out -Recurse -File
'{0}: {1} files, {2:n1} MB' -f $Platform, $files.Count, (($files | Measure-Object Length -Sum).Sum / 1MB)
