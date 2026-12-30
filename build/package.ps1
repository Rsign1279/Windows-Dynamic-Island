<#
.SYNOPSIS
  Turns artifacts/publish/<platform> into artifacts/package/ISLAND-<version>-<platform>-portable.zip and -setup.exe.
.DESCRIPTION
  Run build/publish.ps1 first. Needs Inno Setup 6.3 or later. -Sign signs the binaries, the installer and the uninstaller.
#>
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateSet('x64', 'ARM64')][string]$Platform, [switch]$Sign)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
trap { Write-Host "::error title=package.ps1::$_"; exit 1 }
Set-Location (Split-Path $PSScriptRoot)

$version = ([xml](Get-Content Directory.Build.props)).SelectSingleNode('//Version').InnerText
$source = "$PWD\artifacts\publish\$Platform"
$output = (New-Item "$PWD\artifacts\package" -ItemType Directory -Force).FullName
$name = "ISLAND-$version-$($Platform.ToLowerInvariant())"

$signArguments = @()
if ($Sign) {
    & "$PSScriptRoot\sign.ps1" (Get-ChildItem $source -Recurse -Include *.exe, *.dll).FullName
    $signArguments = '/DSign', "/Sisland=pwsh.exe -NoProfile -File `$q$PSScriptRoot\sign.ps1`$q `$f"
}

$staging = "$PWD\artifacts\staging\$Platform"
Remove-Item $staging, "$output\$name-*" -Recurse -Force -ErrorAction Ignore
Copy-Item $source "$staging\ISLAND" -Recurse
Compress-Archive "$staging\ISLAND" "$output\$name-portable.zip" -CompressionLevel Optimal

# The Windows App SDK may only be redistributed to users who agree to its terms, so the setup page shows both licenses.
$license = "$staging\license.txt"
@(
    'ISLAND is distributed under the MIT License. It includes the Microsoft Windows App SDK, which has its own terms; both follow.'
    "`r`n==== ISLAND ====`r`n", (Get-Content LICENSE -Raw)
    "`r`n==== Microsoft Windows App SDK ====`r`n", (Get-Content "$source\licenses\microsoft.windowsappsdk.winui\license.txt" -Raw)
) | Set-Content $license -Encoding utf8BOM

$iscc = (Get-Command ISCC.exe -ErrorAction Ignore)?.Source ?? "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
& $iscc /Qp "/DVersion=$version" "/DPlatform=$Platform" "/DSource=$source" "/DLicense=$license" "/O$output" "/F$name-setup" @signArguments installer\island.iss

Get-ChildItem "$output\$name-*" | ForEach-Object { '{0}: {1:n1} MB' -f $_.Name, ($_.Length / 1MB) }
