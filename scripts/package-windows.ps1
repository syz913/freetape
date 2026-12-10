param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')]
    [string] $Version = '0.1.1'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$output = Join-Path $root 'artifacts'
$zip = Join-Path $output 'FreeTape-win-x64.zip'
$setup = Join-Path $output 'FreeTape-win-x64-Setup.exe'
if ((Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath $setup)) {
    throw 'Move the existing Windows packages out of artifacts before packaging again.'
}
$compiler = Get-Command ISCC.exe -ErrorAction SilentlyContinue
$iscc = if ($compiler) { $compiler.Source } else { Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe' }
if (-not (Test-Path -LiteralPath $iscc -PathType Leaf)) { throw 'Install Inno Setup 6 and put ISCC.exe on PATH.' }

$stage = Join-Path $output ('.package-win-' + [Guid]::NewGuid().ToString('N'))
$publish = Join-Path $stage 'publish'
New-Item -Path $stage -ItemType Directory | Out-Null
try {
    dotnet publish (Join-Path $root 'src/FreeTape/FreeTape.csproj') -c Release -r win-x64 --self-contained true "-p:Version=$Version" -p:DebugType=None -o $publish
    if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
    Compress-Archive -Path (Join-Path $publish '*') -DestinationPath (Join-Path $stage 'FreeTape-win-x64.zip')
    & $iscc "/DAppVersion=$Version" "/DPublishDir=$publish" "/DOutputDir=$stage" (Join-Path $PSScriptRoot 'FreeTape.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup compilation failed' }
    Move-Item -LiteralPath (Join-Path $stage 'FreeTape-win-x64.zip') -Destination $zip
    Move-Item -LiteralPath (Join-Path $stage 'FreeTape-win-x64-Setup.exe') -Destination $setup
}
finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
