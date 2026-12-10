param(
    [string]$PythonExe = ''
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path -LiteralPath $PSScriptRoot).Path
Set-Location -LiteralPath $repo
function Assert-RepositoryChild([string]$Path) {
    $absolute = [IO.Path]::GetFullPath($Path)
    $prefix = $repo.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $absolute.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Publish path is outside repository: $absolute"
    }
    # Junctions or symlinks could send a lexically safe path outside the checkout.
    $ancestor = $absolute
    while ($ancestor -and $ancestor -ne $repo) {
        if (Test-Path -LiteralPath $ancestor) {
            $item = Get-Item -LiteralPath $ancestor -Force
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Publish path contains a reparse point: $ancestor"
            }
        }
        $ancestor = Split-Path -Parent $ancestor
    }
    return $absolute
}
function Get-PackageHash([string]$Path) {
    $stream = [IO.File]::OpenRead($Path)
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $algorithm.Dispose() }
}
if ([string]::IsNullOrWhiteSpace($PythonExe)) {
    $PythonExe = & py -3.12 -c 'import sys; print(sys.executable)'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Python 3.12 with py launcher' }
    $PythonExe = "$PythonExe".Trim()
}
if (-not (Test-Path -LiteralPath $PythonExe -PathType Leaf)) { throw 'PythonExe must name an existing Python executable' }
$resolvedPythonExe = (Resolve-Path -LiteralPath $PythonExe).ProviderPath
& $resolvedPythonExe -c 'import sys; sys.exit(int(sys.version_info[:2] != (3, 12) or sys.maxsize <= 2**32))'
if ($LASTEXITCODE -ne 0) { throw 'Unsupported publish interpreter' }
$version = (Get-Content -LiteralPath VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid version' }
$candidate = Assert-RepositoryChild (Join-Path $repo "build/staging/v$version")
$archive = Assert-RepositoryChild (Join-Path $repo "archive/versions/v$version")
if (Test-Path -LiteralPath $archive) { throw 'Release archive already exists; never overwrite' }
& $resolvedPythonExe src/release_checks.py verify $candidate
if ($LASTEXITCODE -ne 0) { throw 'Candidate verification failed' }
$dist = Assert-RepositoryChild (Join-Path $repo 'dist')
$hadDist = Test-Path -LiteralPath $dist
$previousVersion = 'empty'
if ($hadDist) {
    if (-not (Test-Path -LiteralPath $dist -PathType Container)) { throw 'dist must be a directory' }
    if (@(Get-ChildItem -LiteralPath $dist -Force).Count -gt 0) {
        & $resolvedPythonExe src/release_checks.py previous-package $dist
        if ($LASTEXITCODE -ne 0) { throw 'Unexpected current dist contents' }
        $old = Get-Content -LiteralPath "$dist/VERSION.json" -Raw | ConvertFrom-Json
        if ($old.version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid previous release version' }
        $previousVersion = $old.version
        $oldArchive = Assert-RepositoryChild (Join-Path $repo "archive/versions/v$previousVersion/package")
        foreach ($name in @($old.sha256.PSObject.Properties.Name) + 'VERSION.json') {
            if ((Get-PackageHash "$dist/$name") -ne (Get-PackageHash "$oldArchive/$name")) { throw 'Current release is not archived exactly' }
        }
    }
}
$prepared = Assert-RepositoryChild (Join-Path $repo "build/publish/v$version")
$previous = Assert-RepositoryChild (Join-Path $repo "build/publish/previous-$previousVersion")
$failed = Assert-RepositoryChild (Join-Path $repo "build/publish/failed-$version")
if ((Test-Path -LiteralPath $prepared) -or (Test-Path -LiteralPath $previous)) { throw 'Publish staging already exists' }
if (Test-Path -LiteralPath $failed) { throw 'Failed publish material already exists; preserve it' }
New-Item -ItemType Directory -Force -Path $prepared | Out-Null
Copy-Item -LiteralPath "$candidate/package" -Destination "$prepared/package" -Recurse
Copy-Item -LiteralPath "$candidate/validation.json" -Destination "$prepared/validation.json"
Copy-Item -LiteralPath "$candidate/evidence" -Destination "$prepared/evidence" -Recurse
& $resolvedPythonExe tools/export_public_source.py "$prepared/source.zip"
if ($LASTEXITCODE -ne 0) { throw 'Source archive failed' }
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $archive) | Out-Null
# Resolve and check every move target immediately before the recursive moves.
$prepared = Assert-RepositoryChild $prepared
$archive = Assert-RepositoryChild $archive
$dist = Assert-RepositoryChild $dist
$previous = Assert-RepositoryChild $previous
Move-Item -LiteralPath $prepared -Destination $archive
if ($hadDist) { Move-Item -LiteralPath $dist -Destination $previous }
try {
    Copy-Item -LiteralPath "$archive/package" -Destination $dist -Recurse
    & $resolvedPythonExe src/release_checks.py package $dist
    if ($LASTEXITCODE -ne 0) { throw 'Published package verification failed' }
} catch {
    if (Test-Path -LiteralPath $dist) {
        $dist = Assert-RepositoryChild $dist
        $failed = Assert-RepositoryChild $failed
        Move-Item -LiteralPath $dist -Destination $failed
    }
    if ($hadDist) {
        $previous = Assert-RepositoryChild $previous
        $dist = Assert-RepositoryChild $dist
        Move-Item -LiteralPath $previous -Destination $dist
    }
    throw
}
Write-Host "Published locally: $dist; immutable archive: $archive"
