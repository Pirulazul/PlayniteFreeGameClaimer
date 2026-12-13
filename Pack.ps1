param(
    [string]$Toolbox = (Join-Path $env:LOCALAPPDATA 'Playnite\Toolbox.exe'),
    [string]$PackageSource
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Toolbox -PathType Leaf)) {
    throw 'Pass the path to the Playnite Toolbox.exe using -Toolbox.'
}

$buildArgs = @('build', (Join-Path $PSScriptRoot 'PlayniteFreeGameClaimer.csproj'), '-c', 'Release')
if ($PackageSource) {
    $buildArgs += @('--source', $PackageSource, '-p:AutomaticallyUseReferenceAssemblyPackages=false')
}
dotnet @buildArgs
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

$build = Join-Path $PSScriptRoot 'bin\Release\net462'
$manifest = Get-Content -LiteralPath (Join-Path $build 'extension.yaml') -Raw
$version = [regex]::Match($manifest, '(?m)^Version:\s*(\d+\.\d+\.\d+)\s*$').Groups[1].Value
if (-not $version) { throw 'The extension manifest has no valid version.' }
$stage = Join-Path $PSScriptRoot ('obj\Package-' + [guid]::NewGuid().ToString('N'))
$packed = $stage + '-Output'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $stage, $packed, $dist | Out-Null
try {
    foreach ($file in 'PlayniteFreeGameClaimer.dll', 'extension.yaml', 'icon.png', 'LICENSE', 'NOTICE.md', 'README.md', 'CHANGELOG.md') {
        Copy-Item -LiteralPath (Join-Path $build $file) -Destination $stage
    }
    Copy-Item -LiteralPath (Join-Path $build 'Localization') -Destination $stage -Recurse
    & $Toolbox pack $stage $packed
    if ($LASTEXITCODE -ne 0) { throw 'Playnite Toolbox failed to package the extension.' }
    $package = @(Get-ChildItem -LiteralPath $packed -Filter '*.pext' -File)
    if ($package.Count -ne 1) { throw 'Expected exactly one Playnite package.' }
    $destination = Join-Path $dist "FreeGamesClaimer_v$version.pext"
    Copy-Item -LiteralPath $package[0].FullName -Destination $destination -Force
    Write-Output $destination
}
finally {
    Get-ChildItem -LiteralPath $packed -File | Remove-Item
    Remove-Item -LiteralPath $packed
    $languages = Join-Path $stage 'Localization'
    if (Test-Path -LiteralPath $languages) {
        Get-ChildItem -LiteralPath $languages -File | Remove-Item
        Remove-Item -LiteralPath $languages
    }
    Get-ChildItem -LiteralPath $stage -File | Remove-Item
    Remove-Item -LiteralPath $stage
}
