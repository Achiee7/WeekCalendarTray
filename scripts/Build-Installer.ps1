[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CompilerPath,
    [Parameter(Mandatory)][string]$AppSource,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Unsigned', 'PrepareSigning', 'EmbedSigned')][string]$Mode = 'Unsigned'
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $AppSource).ProviderPath
if ([IO.Path]::GetFileName($source) -ne 'WeekCalendarTray.exe') { throw 'Unexpected app filename.' }
$output = (Resolve-Path -LiteralPath $OutputDirectory).ProviderPath
$setup = Join-Path $output 'WeekCalendarTray-Setup-win-x64.exe'
if (Test-Path -LiteralPath $setup) { throw 'Provide a fresh installer staging directory.' }
$arguments = @('/Q', "/DAppSource=$source", "/O$output")
$signing = Join-Path $output 'uninstaller'
if ($Mode -ne 'Unsigned') {
    $arguments += "/DSigningDir=$signing"
    if ($Mode -eq 'PrepareSigning') {
        New-Item -ItemType Directory -Path $signing | Out-Null
    } else {
        $signed = @(Get-ChildItem -LiteralPath $signing -File -Filter 'uninst-*.e32.exe')
        if ($signed.Count -ne 1) { throw 'Expected one signed uninstaller.' }
        & (Join-Path $PSScriptRoot 'Assert-ReleaseSignature.ps1') -Path @($source, $signed[0].FullName)
        # ISCC looks up the signed uninstaller using its original, compiler-derived name.
        Move-Item -LiteralPath $signed[0].FullName -Destination (Join-Path $signing $signed[0].BaseName)
    }
}
$arguments += Join-Path $PSScriptRoot 'WeekCalendarTray.iss'
if ($Mode -eq 'PrepareSigning') {
    # With SignedUninstaller=yes and no SignTool, pass 1 intentionally stops
    # after emitting the uninstaller. Never accept another compiler failure.
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        # Windows PowerShell wraps native stderr in non-terminating errors.
        $ErrorActionPreference = 'Continue'
        $log = & $CompilerPath @arguments 2>&1
    }
    finally { $ErrorActionPreference = 'Stop' }
    $uninstaller = @(Get-ChildItem -LiteralPath $signing -File -Filter 'uninst-*.e32')
    if ($LASTEXITCODE -ne 2 -or $uninstaller.Count -ne 1 -or $uninstaller[0].Length -eq 0 -or
        (Test-Path -LiteralPath $setup) -or ($log -join ' ') -notmatch 'Signed uninstaller mode is enabled') {
        throw "Could not prepare the uninstaller for signing. $log"
    }
    # Present the PE file with an .exe extension for Authenticode tooling.
    Move-Item -LiteralPath $uninstaller[0].FullName -Destination ($uninstaller[0].FullName + '.exe')
    $global:LASTEXITCODE = 0
    return
}

& $CompilerPath @arguments
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup -PathType Leaf) -or
    (Get-Item -LiteralPath $setup).Length -lt (Get-Item -LiteralPath $source).Length) {
    throw "Failed to build the Windows setup wizard. Exit code $LASTEXITCODE."
}
