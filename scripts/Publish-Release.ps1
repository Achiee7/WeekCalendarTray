[CmdletBinding()]
param(
    [ValidateSet('win-x64')]
    [string]$Runtime = "win-x64",
    [Alias('NoZip')][switch]$AppOnly,
    [string]$CompilerPath,
    [ValidatePattern('^[0-9A-Fa-f]{40}$')]
    [string]$SigningCertificateThumbprint,
    [ValidatePattern('^https?://')]
    [string]$TimestampServer = "http://timestamp.acs.microsoft.com"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Get-NormalizedPath {
    param([Parameter(Mandatory)][string]$Path)

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $root = [System.IO.Path]::GetPathRoot($fullPath)
    if ($fullPath.Length -gt $root.Length) {
        return $fullPath.TrimEnd([char[]]@('\', '/'))
    }

    return $fullPath
}

function Assert-SafeChildPath {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Parent
    )

    $candidate = Get-NormalizedPath $Path
    $parentPath = Get-NormalizedPath $Parent
    $prefix = $parentPath + [System.IO.Path]::DirectorySeparatorChar
    if (-not $candidate.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing file operation outside '$parentPath': '$candidate'."
    }

    return $candidate
}

function Remove-SafeDirectory {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Parent
    )

    $safePath = Assert-SafeChildPath -Path $Path -Parent $Parent
    if (Test-Path -LiteralPath $safePath) {
        $item = Get-Item -LiteralPath $safePath -Force
        if (-not $item.PSIsContainer) {
            throw "Refusing recursive delete because '$safePath' is not a directory."
        }

        Remove-Item -LiteralPath $safePath -Recurse -Force
    }
}

function Remove-SafeFile {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Parent
    )

    $safePath = Assert-SafeChildPath -Path $Path -Parent $Parent
    if (Test-Path -LiteralPath $safePath) {
        $item = Get-Item -LiteralPath $safePath -Force
        if ($item.PSIsContainer) {
            throw "Refusing file delete because '$safePath' is a directory."
        }

        Remove-Item -LiteralPath $safePath -Force
    }
}

function Move-SafeItem {
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination,
        [Parameter(Mandatory)][string]$Parent
    )

    $safeSource = Assert-SafeChildPath -Path $Source -Parent $Parent
    $safeDestination = Assert-SafeChildPath -Path $Destination -Parent $Parent
    if (-not (Test-Path -LiteralPath $safeSource)) {
        throw "Move source does not exist: '$safeSource'."
    }

    if (Test-Path -LiteralPath $safeDestination) {
        throw "Move destination already exists: '$safeDestination'."
    }

    Move-Item -LiteralPath $safeSource -Destination $safeDestination
}

function Get-CodeSigningCertificate {
    param([Parameter(Mandatory)][string]$Thumbprint)

    $normalizedThumbprint = $Thumbprint.Replace(" ", "").ToUpperInvariant()
    $certificate = Get-Item -LiteralPath "Cert:\CurrentUser\My\$normalizedThumbprint" -ErrorAction SilentlyContinue
    if ($null -eq $certificate) {
        $certificate = Get-Item -LiteralPath "Cert:\LocalMachine\My\$normalizedThumbprint" -ErrorAction SilentlyContinue
    }

    if ($null -eq $certificate) {
        throw "Code-signing certificate '$normalizedThumbprint' was not found in Cert:\CurrentUser\My or Cert:\LocalMachine\My."
    }
    if (-not $certificate.HasPrivateKey) {
        throw "Code-signing certificate '$normalizedThumbprint' does not have an accessible private key."
    }
    $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($certificate)
    if ($null -eq $rsa) {
        throw "Code-signing certificate '$normalizedThumbprint' is not RSA. Smart App Control requires RSA signatures."
    }

    $rsa.Dispose()
    return $certificate
}

function Sign-PackageFiles {
    param(
        [Parameter(Mandatory)][string[]]$Files,
        [Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate,
        [Parameter(Mandatory)][string]$TimestampUrl
    )

    $signTool = Get-Command signtool.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1
    $options = @('sign', '/sha1', $Certificate.Thumbprint, '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256')
    if (-not (Test-Path -LiteralPath "Cert:\CurrentUser\My\$($Certificate.Thumbprint)")) {
        $options += '/sm'
    }
    & $signTool.Source @options @Files
    if ($LASTEXITCODE -ne 0) { throw "SignTool failed with exit code $LASTEXITCODE." }
    & (Join-Path $PSScriptRoot 'Assert-ReleaseSignature.ps1') -Path $Files
}

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).ProviderPath
$projectPath = Join-Path $repoRoot "src\WeekCalendarTray\WeekCalendarTray.csproj"
$distRoot = Join-Path $repoRoot "dist"
$publishDir = Join-Path $distRoot "WeekCalendarTray"
$setupPath = Join-Path $distRoot "WeekCalendarTray-Setup-$Runtime.exe"
$operationId = [Guid]::NewGuid().ToString("N")
$stageRoot = Join-Path $distRoot ".publish-stage-$operationId"
$stagedApp = Join-Path $stageRoot "WeekCalendarTray"
$stagedSetup = Join-Path $stageRoot "WeekCalendarTray-Setup-$Runtime.exe"
$publishBackup = Join-Path $distRoot ".publish-backup-$operationId"
$setupBackup = Join-Path $distRoot ".setup-backup-$operationId.exe"
$signingCertificate = $null
if (-not [string]::IsNullOrWhiteSpace($SigningCertificateThumbprint)) {
    $signingCertificate = Get-CodeSigningCertificate -Thumbprint $SigningCertificateThumbprint
}

$requiredSources = @(
    $projectPath,
    (Join-Path $PSScriptRoot "WeekCalendarTray.iss"),
    (Join-Path $PSScriptRoot "Build-Installer.ps1"),
    (Join-Path $PSScriptRoot "Assert-ReleaseSignature.ps1")
)

foreach ($requiredSource in $requiredSources) {
    if (-not (Test-Path -LiteralPath $requiredSource -PathType Leaf)) {
        throw "Required release input is missing: '$requiredSource'."
    }
}

New-Item -ItemType Directory -Path $distRoot -Force | Out-Null
Assert-SafeChildPath -Path $stageRoot -Parent $distRoot | Out-Null
New-Item -ItemType Directory -Path $stagedApp -Force | Out-Null

$publishArguments = @(
    "publish",
    $projectPath,
    "-c", "Release",
    "-r", $Runtime,
    "--self-contained", "true",
    "--nologo",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=None",
    "-p:DebugSymbols=false",
    "-o", $stagedApp
)

$publishPlaced = $false
$publishBackedUp = $false
$setupPlaced = $false
$setupBackedUp = $false
$completed = $false

try {
    & dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE. Existing release output was not replaced."
    }

    Get-ChildItem -LiteralPath $stagedApp -Filter "*.pdb" -File -Recurse -ErrorAction SilentlyContinue |
        Remove-Item -Force

    $stagedExe = Join-Path $stagedApp "WeekCalendarTray.exe"
    if (-not (Test-Path -LiteralPath $stagedExe -PathType Leaf)) {
        throw "Published package is missing WeekCalendarTray.exe. Existing release output was not replaced."
    }

    if ((Get-Item -LiteralPath $stagedExe).Length -le 0) {
        throw "Published WeekCalendarTray.exe is empty. Existing release output was not replaced."
    }

    if (-not $AppOnly) {
        if (-not $CompilerPath) { $CompilerPath = & (Join-Path $PSScriptRoot 'Get-SetupCompiler.ps1') -Parent $stageRoot }
        $installer = Join-Path $PSScriptRoot 'Build-Installer.ps1'
        $inputs = @{CompilerPath=$CompilerPath; AppSource=$stagedExe; OutputDirectory=$stageRoot}
        if ($null -eq $signingCertificate) {
            & $installer @inputs
        }
        else {
            & $installer @inputs -Mode PrepareSigning
            $uninstaller = Get-ChildItem -LiteralPath (Join-Path $stageRoot 'uninstaller') -File -Filter 'uninst-*.e32.exe'
            Sign-PackageFiles -Files @($stagedExe, $uninstaller.FullName) -Certificate $signingCertificate -TimestampUrl $TimestampServer
            & $installer @inputs -Mode EmbedSigned
            Sign-PackageFiles -Files $stagedSetup -Certificate $signingCertificate -TimestampUrl $TimestampServer
        }
    }
    elseif ($null -ne $signingCertificate) {
        Sign-PackageFiles -Files $stagedExe -Certificate $signingCertificate -TimestampUrl $TimestampServer
    }

    if (Test-Path -LiteralPath $publishDir) {
        Move-SafeItem -Source $publishDir -Destination $publishBackup -Parent $distRoot
        $publishBackedUp = $true
    }

    Move-SafeItem -Source $stagedApp -Destination $publishDir -Parent $distRoot
    $publishPlaced = $true

    if (-not $AppOnly) {
        if (Test-Path -LiteralPath $setupPath) {
            Move-SafeItem -Source $setupPath -Destination $setupBackup -Parent $distRoot
            $setupBackedUp = $true
        }

        Move-SafeItem -Source $stagedSetup -Destination $setupPath -Parent $distRoot
        $setupPlaced = $true
    }

    $completed = $true
}
catch {
    $originalError = $_
    try {
        if ($setupPlaced) {
            Remove-SafeFile -Path $setupPath -Parent $distRoot
        }
        if ($setupBackedUp -and (Test-Path -LiteralPath $setupBackup)) {
            Move-SafeItem -Source $setupBackup -Destination $setupPath -Parent $distRoot
        }
        if ($publishPlaced) {
            Remove-SafeDirectory -Path $publishDir -Parent $distRoot
        }
        if ($publishBackedUp -and (Test-Path -LiteralPath $publishBackup)) {
            Move-SafeItem -Source $publishBackup -Destination $publishDir -Parent $distRoot
        }
    }
    catch {
        Write-Warning "Release rollback was incomplete. Preserved backup paths may remain in '$distRoot'. $($_.Exception.Message)"
    }

    throw $originalError
}
finally {
    if ($completed) {
        Remove-SafeDirectory -Path $publishBackup -Parent $distRoot
        Remove-SafeFile -Path $setupBackup -Parent $distRoot
    }

    Remove-SafeDirectory -Path $stageRoot -Parent $distRoot
}

Write-Host "Release created at: $publishDir"
if (-not $AppOnly) {
    Write-Host "Setup wizard created at: $setupPath"
}
