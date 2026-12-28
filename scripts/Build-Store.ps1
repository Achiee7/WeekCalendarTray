# Windows, .NET 8+ SDK, Windows 10/11 SDK. No signing, installation or upload.
[CmdletBinding(DefaultParameterSetName='Partner')]
param(
    [Parameter(Mandatory, ParameterSetName='Check')][switch]$ValidationOnly,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$StoreVersion,
    [Parameter(Mandatory, ParameterSetName='Partner')][ValidatePattern('^[a-zA-Z0-9.-]{3,50}$')][string]$IdentityName,
    [Parameter(Mandatory, ParameterSetName='Partner')][ValidatePattern('^CN=[0-9a-fA-F-]{36}$')][string]$Publisher,
    [Parameter(Mandatory, ParameterSetName='Partner')][ValidateNotNullOrEmpty()][string]$PublisherDisplayName,
    [Parameter(ParameterSetName='Partner')][switch]$OutlookOnly,
    [Parameter(Mandatory, ParameterSetName='Partner')][string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\WeekCalendarTray\WeekCalendarTray.csproj'
[xml]$projectXml = Get-Content -LiteralPath $project -Raw
Add-Type -AssemblyName System.Drawing
$version = $null
if (![version]::TryParse($projectXml.Project.PropertyGroup.Version, [ref]$version)) { throw 'Expected a numeric Store version.' }
if ($StoreVersion) {
    $requested = $null
    if (![version]::TryParse($StoreVersion, [ref]$requested) -or $requested -lt $version -or
        $requested.Major -ne $version.Major -or $requested.Minor -ne $version.Minor -or $requested.Build -gt 65535) {
        throw 'Use the current app version or a higher patch number in the same release series.'
    }
    $version = $requested
}
if ($version.Build -lt 0 -or $version.Revision -ne -1) { throw 'Expected a three-part app version.' }
$packageVersion = "$version.0"
[xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'StoreManifest.xml') -Raw
$manifest.Package.Identity.Version = $packageVersion
$previous = $env:CalendarOAuthConfig
if (!$ValidationOnly) {
    if ($IdentityName -eq $manifest.Package.Identity.Name -or
        [guid]::Parse($Publisher.Substring(3)) -eq [guid]::Empty -or
        $PublisherDisplayName -eq 'Validation' -or [string]::IsNullOrWhiteSpace($PublisherDisplayName)) { throw 'Use Partner Center identity fields.' }
    $manifest.Package.Identity.Name = $IdentityName
    $manifest.Package.Identity.Publisher = $Publisher
    $manifest.Package.Properties.PublisherDisplayName = $PublisherDisplayName
    try {
        $configFile = (Resolve-Path -LiteralPath $previous).ProviderPath
        $config = Get-Content -LiteralPath $configFile -Raw | ConvertFrom-Json
        $fields = @($config.PSObject.Properties.Name)
        $full = $fields.Count -eq 3 -and $config.GoogleId -is [string] -and $config.GoogleDesktopSecret -is [string]
        $valid = $fields -contains 'MicrosoftId' -and $config.MicrosoftId -is [string] -and
            [guid]$config.MicrosoftId -ne [guid]::Empty -and
            (($OutlookOnly -and ($fields.Count -eq 1 -or $full)) -or
                ($full -and $config.GoogleId -cmatch '^[a-z0-9-]+\.apps\.googleusercontent\.com$' -and
                    ![string]::IsNullOrWhiteSpace($config.GoogleDesktopSecret)))
    } catch { $valid = $false }
    if (!$valid) { throw 'Use the three desktop client fields, or just MicrosoftId with -OutlookOnly.' }
    $output = Join-Path $OutputDirectory "WeekCalendarTray-$packageVersion-x64.msix"
    if (Test-Path -LiteralPath $output) { throw "Output already exists. Use a fresh directory." }
}
$kits = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows Kits\Installed Roots').KitsRoot10
$tool = Get-ChildItem (Join-Path $kits 'bin\10.*\x64\makeappx.exe') |
    Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1
if (!$tool) { throw 'Install Windows SDK with MakeAppx.' }

$temp = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$work = Join-Path $temp ("WCT-" + [guid]::NewGuid().ToString('N'))
$payload = Join-Path $work 'payload'
$msix = Join-Path $work 'package.msix'
$check = Join-Path $work 'unpacked'
$logos = @{ StoreLogo = 50; Square44 = 44; Square150 = 150 }
$null = New-Item -ItemType Directory -Path $work
try {
    if ($ValidationOnly) { $env:CalendarOAuthConfig = $null }
    elseif ($OutlookOnly) {
        # Never pass the combined resource to MSBuild for a Microsoft-only release.
        $configFile = Join-Path $work 'CalendarOAuth.json'
        $json = @{ MicrosoftId = ([guid]$config.MicrosoftId).ToString('D') } | ConvertTo-Json -Compress
        [IO.File]::WriteAllText($configFile, $json + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
        $env:CalendarOAuthConfig = $configFile
    }
    else { $env:CalendarOAuthConfig = $configFile }
    dotnet publish $project -c Release -r win-x64 --self-contained true -o $payload --artifacts-path (Join-Path $work 'obj') `
        -p:StoreBuild=true -p:Version=$version -p:FileVersion=$packageVersion -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false
    if ($LASTEXITCODE) { throw 'Store publish failed.' }

    $manifest.Save((Join-Path $payload 'AppxManifest.xml'))
    $null = New-Item -ItemType Directory -Path (Join-Path $payload 'Assets')
    foreach ($name in $logos.Keys) {
        & (Join-Path $PSScriptRoot 'New-StoreLogo.ps1') -Path (Join-Path $payload "Assets\$name.png") -Size $logos[$name]
    }
    & $tool.FullName pack /d $payload /p $msix /o *> (Join-Path $work 'pack.log')
    if ($LASTEXITCODE) { Get-Content (Join-Path $work 'pack.log') -Tail 12; throw 'MakeAppx pack failed.' }
    & $tool.FullName unpack /p $msix /d $check /o *> (Join-Path $work 'unpack.log')
    if ($LASTEXITCODE) { Get-Content (Join-Path $work 'unpack.log') -Tail 12; throw 'MakeAppx unpack failed.' }

    [xml]$actual = Get-Content -LiteralPath (Join-Path $check 'AppxManifest.xml') -Raw
    $id = $actual.Package.Identity
    $app = $actual.Package.Applications.Application
    $extension = $app.Extensions.Extension
    $settings = Get-Content (Join-Path $root 'src\WeekCalendarTray\SettingsWindow.Store.cs') -Raw
    if ($id.Name -cne $manifest.Package.Identity.Name -or $id.Publisher -cne $manifest.Package.Identity.Publisher -or
        $actual.Package.Properties.PublisherDisplayName -cne $manifest.Package.Properties.PublisherDisplayName -or
        $id.Version -cne $packageVersion -or $id.ProcessorArchitecture -cne 'x64' -or
        $app.Executable -cne 'WeekCalendarTray.exe' -or !(Test-Path -LiteralPath (Join-Path $check $app.Executable)) -or
        $extension.Executable -cne $app.Executable -or $extension.Category -cne 'windows.startupTask' -or
        $extension.StartupTask.Enabled -cne 'false' -or !$settings.Contains(('StartupId = "{0}"' -f $extension.StartupTask.TaskId))) {
        throw 'Unexpected Store identity, version, executable or startup task.'
    }
    $versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $check $app.Executable))
    if ($versionInfo.FileVersion -ne $packageVersion) { throw 'Executable and Store package versions differ.' }
    $paths = @($actual.Package.Properties.Logo, $app.VisualElements.Square44x44Logo, $app.VisualElements.Square150x150Logo)
    foreach ($name in $logos.Keys) {
        $asset = "Assets\$name.png"
        if ($asset -cnotin $paths) { throw "Missing $asset reference." }
        $image = [Drawing.Image]::FromFile((Join-Path $check $asset))
        try {
            if ($image.Width -ne $logos[$name] -or $image.Height -ne $logos[$name]) { throw "Invalid $asset size." }
        } finally { $image.Dispose() }
    }
    if (Get-ChildItem $check -Recurse -File | Where-Object { $_.Name -match '\.(dpapi|pfx|pdb|ics|log)$|^CalendarOAuth.*\.json$|^local-events|^sync-settings|^events-cache' }) {
        throw 'Unexpected development or user files in payload.'
    }
    $bytes = [Text.Encoding]::GetEncoding(28591)
    $assembly = $bytes.GetString([IO.File]::ReadAllBytes((Join-Path $check 'WeekCalendarTray.dll')))
    $core = $bytes.GetString([IO.File]::ReadAllBytes((Join-Path $check 'WeekCalendarTray.Core.dll')))
    if ($core.Contains('GitHubUpdateClient') -or $assembly.Contains('StartupManager')) { throw 'Unexpected desktop-only code.' }
    if ($ValidationOnly) {
        if ($assembly.Contains('CalendarOAuth.json')) { throw 'Validation must exclude client metadata.' }
        Write-Output 'Store validation passed. Disposable test package only.'
    } else {
        if (!$assembly.Contains('CalendarOAuth.json') -or !$assembly.Contains($bytes.GetString([IO.File]::ReadAllBytes($configFile)))) {
            throw 'Missing embedded desktop client configuration.'
        }
        if ($OutlookOnly -and $full) {
            $excluded = @($config.GoogleId, $config.GoogleDesktopSecret) | Where-Object { ![string]::IsNullOrWhiteSpace($_) }
            foreach ($file in Get-ChildItem -LiteralPath $check -File -Recurse) {
                $content = $bytes.GetString([IO.File]::ReadAllBytes($file.FullName))
                foreach ($value in $excluded) {
                    if ($content.Contains($value) -or $content.Contains($bytes.GetString([Text.Encoding]::Unicode.GetBytes($value)))) {
                        throw 'Unexpected Google client data in the Outlook-only package.'
                    }
                }
            }
        }
        $null = New-Item -ItemType Directory -Path $OutputDirectory -Force
        [IO.File]::Copy($msix, $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($output), $false)
        Get-FileHash -LiteralPath $output -Algorithm SHA256 | Format-List
    }
} finally {
    $env:CalendarOAuthConfig = $previous
    $resolved = (Resolve-Path -LiteralPath $work).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolved) -eq $temp.TrimEnd('\') -and [IO.Path]::GetFileName($resolved) -match '^WCT-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
