[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$CompilerPath,
    [Parameter(Mandatory)][string]$AppSource,
    [string]$PreviousAppSource
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Compile a distinct identity. Never install a production setup in a test.
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$testName = 'WeekCalendarTray.SetupTest'
$registration = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\Achiee7.WeekCalendarTray.SetupTest_is1'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Week Calendar Tray Setup Test.lnk'
function Get-TestStartup {
    if (Test-Path -LiteralPath $runKey) { (Get-Item -LiteralPath $runKey).GetValue($testName) }
}
if ((Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath $shortcut) -or $null -ne (Get-TestStartup)) {
    throw 'A previous installer test is still registered. Use a clean test profile.'
}

$root = Join-Path ([IO.Path]::GetTempPath()) ('WeekCalendarSetup-' + [Guid]::NewGuid().ToString('N'))
$folder = Join-Path $root 'Custom folder'
$exe = Join-Path $folder 'WeekCalendarTray.exe'
$startup = '"' + $exe + '"'
$setup = Join-Path $root "$testName-Setup-win-x64.exe"
$uninstall = Join-Path $folder 'unins000.exe'
$sentinel = Join-Path $folder 'keep.txt'
$source = (Resolve-Path -LiteralPath $AppSource).ProviderPath
$installerScript = Join-Path $PSScriptRoot 'WeekCalendarTray.iss'
function Invoke-TestSetup {
    param([string]$Program, [string]$Options = '')
    $process = Start-Process -FilePath $Program -ArgumentList "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART $Options" -Wait -WindowStyle Hidden -PassThru
    if ($process.ExitCode -ne 0) { throw "Setup test failed with exit code $($process.ExitCode)." }
}
New-Item -ItemType Directory -Path $root | Out-Null
try {
    $first = if ($PreviousAppSource) { (Resolve-Path -LiteralPath $PreviousAppSource).ProviderPath } else { $source }
    & $CompilerPath '/Q' "/DAppSource=$first" "/O$root" '/DTestBuild' $installerScript
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $setup)) { throw 'Test setup compilation failed.' }

    Invoke-TestSetup $setup ('/DIR="' + $folder + '"')
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $first).Hash -or
        !(Test-Path -LiteralPath $shortcut) -or !(Test-Path -LiteralPath $registration) -or
        (Get-TestStartup) -ne $startup) { throw 'Custom installation did not match expected files or startup.' }
    Set-Content -LiteralPath $sentinel -Value 'preserve'
    if ($PreviousAppSource) {
        & $CompilerPath '/Q' "/DAppSource=$source" "/O$root" '/DTestBuild' $installerScript
        if ($LASTEXITCODE -ne 0) { throw 'Upgrade setup compilation failed.' }
    }
    Invoke-TestSetup $setup
    if ((Get-FileHash -LiteralPath $exe).Hash -ne (Get-FileHash -LiteralPath $source).Hash) {
        throw 'Upgrade did not replace the previous executable.'
    }
    if ((Get-TestStartup) -ne $startup) { throw 'Upgrade lost the custom path or startup setting.' }
    Remove-ItemProperty -LiteralPath $runKey -Name $testName
    Invoke-TestSetup $setup
    if ($null -ne (Get-TestStartup)) { throw 'Upgrade re-enabled disabled startup.' }
    New-ItemProperty -LiteralPath $runKey -Name $testName -Value $startup -PropertyType String | Out-Null
    Write-Host 'Custom installation and upgrades with startup enabled and disabled passed.'
}
finally {
    if (Test-Path -LiteralPath $uninstall -PathType Leaf) { Invoke-TestSetup $uninstall }
}
if ((Test-Path -LiteralPath $registration) -or (Test-Path -LiteralPath $shortcut) -or
    (Test-Path -LiteralPath $exe) -or $null -ne (Get-TestStartup) -or
    (Get-Content -LiteralPath $sentinel) -ne 'preserve') {
    throw 'Uninstall failed to remove its own entries or preserve user files.'
}
Write-Host 'Uninstall removed the test installation and preserved unrelated files.'
Remove-Item -LiteralPath $sentinel, $setup
[IO.Directory]::Delete($folder)
[IO.Directory]::Delete($root)
