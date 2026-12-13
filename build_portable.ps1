param(
    [string]$PythonExe = '',
    [switch]$BuildOnly
)

$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:PYINSTALLER_CONFIG_DIR = Join-Path $PSScriptRoot 'build/pyinstaller-cache'
$env:TEMP = Join-Path $PSScriptRoot 'jobs/build-temp'
$env:TMP = $env:TEMP
New-Item -ItemType Directory -Force -Path $env:TEMP, $env:PYINSTALLER_CONFIG_DIR | Out-Null
$version = (Get-Content -LiteralPath VERSION -Raw).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') { throw 'Invalid application version' }
$sourceChanges = git status --porcelain
if ($LASTEXITCODE -ne 0 -or $sourceChanges) { throw 'Commit source before building' }
$sourceCommit = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot identify build commit' }
$candidate = Join-Path $PSScriptRoot "build/staging/v$version"
if ($BuildOnly) { $candidate = Join-Path $PSScriptRoot "build/local/v$version" }
if (Test-Path -LiteralPath $candidate) { throw 'Candidate exists; preserve it and inspect before rebuilding' }
# Resolve once, then reuse the exact executable for every Python stage. An
# explicit venv path may contain spaces/Unicode; invoke it as an argument.
if ([string]::IsNullOrWhiteSpace($PythonExe)) {
    $PythonExe = & py -3.12 -c 'import sys; print(sys.executable)'
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Python 3.12 with py launcher' }
    $PythonExe = "$PythonExe".Trim()
}
if (-not (Test-Path -LiteralPath $PythonExe -PathType Leaf)) { throw 'PythonExe must name an existing Python executable' }
$resolvedPythonExe = (Resolve-Path -LiteralPath $PythonExe).ProviderPath
& $resolvedPythonExe -c 'import sys; sys.exit(int(sys.version_info[:2] != (3, 12) or sys.maxsize <= 2**32))'
if ($LASTEXITCODE -ne 0) { throw 'Unsupported build interpreter' }
if (-not (Test-Path -LiteralPath 'data/Mono.Cecil/lib/net40/Mono.Cecil.dll' -PathType Leaf)) {
    throw 'Place Mono.Cecil 0.11.5 net40 at data/Mono.Cecil/lib/net40/Mono.Cecil.dll'
}
if (-not $BuildOnly) {
    & $resolvedPythonExe tools/run_validation.py
    if ($LASTEXITCODE -ne 0) { throw 'Validation failed' }
}
& $resolvedPythonExe -m PyInstaller --clean --noconfirm --distpath "$candidate/package" --workpath "build/pyinstaller/v$version" CIM2_Modifier.spec
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Copy-Item -LiteralPath README.md -Destination "$candidate/package/README.md"
$buildRecord = [ordered]@{
    commit = $sourceCommit
    application_version = $version
    artifacts = @(
        [ordered]@{ file = 'Cimod.exe'; sha256 = (Get-FileHash -LiteralPath "$candidate/package/Cimod.exe").Hash.ToLowerInvariant() }
        [ordered]@{ file = 'README.md'; sha256 = (Get-FileHash -LiteralPath "$candidate/package/README.md").Hash.ToLowerInvariant() }
    )
}
$buildRecord | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath "$candidate/build.json" -Encoding UTF8
if ($BuildOnly) {
    Write-Host "Local build: $candidate/package/Cimod.exe (release validation not run)"
    exit 0
}
$smoke = Join-Path $PSScriptRoot "jobs/test_workspace/packaged-$version"
New-Item -ItemType Directory -Force -Path $smoke | Out-Null
Copy-Item -LiteralPath data/test_Assembly-CSharp.dll -Destination "$smoke/Assembly-CSharp.dll"
Copy-Item -LiteralPath data/fixtures/GameRuntimeSource.dll -Destination "$smoke/GameRuntimeSource.dll"
Copy-Item -LiteralPath data/fixtures/GameRuntimeSource.dll.cim2mod.json -Destination "$smoke/GameRuntimeSource.dll.cim2mod.json"
$process = Start-Process -FilePath "$candidate/package/Cimod.exe" -ArgumentList '--packaged-smoke-test', "`"$smoke/Assembly-CSharp.dll`"" -WindowStyle Hidden -PassThru -Wait
if ($process.ExitCode -ne 0) { throw 'Packaged smoke test failed' }
& $resolvedPythonExe src/test_arrival_margin.py --existing "$smoke/Assembly-CSharp.dll" *> "$smoke/arrival_runtime.log"
if ($LASTEXITCODE -ne 0) { throw 'EXE-produced arrival runtime regression failed' }
& $resolvedPythonExe src/test_transit_independent.py "$smoke/TransitOnly.dll" '2' *> "$smoke/independent_transit.log"
if ($LASTEXITCODE -ne 0) { throw 'EXE-produced independent transit regression failed' }
& $resolvedPythonExe src/release_checks.py prepare $candidate
if ($LASTEXITCODE -ne 0) { throw 'Candidate verification failed' }
Write-Host "Verified candidate: $candidate"
