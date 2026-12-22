[CmdletBinding()]
param([string]$Parent = [IO.Path]::GetTempPath())

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
# Install no development tools system-wide. Use a fresh, checksum-pinned portable
# compiler under the user's staging directory or the CI runner's temporary directory.
$work = Join-Path (Resolve-Path -LiteralPath $Parent).ProviderPath ('CalendarCompiler-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$download = Join-Path $work 'innosetup-6.7.4.exe'
$tool = Join-Path $work 'compiler'
$uri = 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe'
try {
    Invoke-WebRequest -Uri $uri -OutFile $download
    if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne 'a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c') {
        throw 'Inno Setup compiler checksum mismatch.'
    }
    $options = '/PORTABLE=1 /CURRENTUSER /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOICONS /TASKS="" /DIR="' + $tool + '"'
    $process = Start-Process -FilePath $download -WindowStyle Hidden -ArgumentList $options -Wait -PassThru
    $compiler = Join-Path $tool 'ISCC.exe'
    if ($process.ExitCode -ne 0 -or !(Test-Path -LiteralPath $compiler -PathType Leaf)) {
        throw "Failed to extract the portable compiler. Exit code $($process.ExitCode)."
    }
}
finally {
    if (Test-Path -LiteralPath $download -PathType Leaf) { Remove-Item -LiteralPath $download }
}
return $compiler
