# Release SuperClipboard Sync (cross-device extension): build -> smoke -> zip -> git tag
# Usage: powershell -ExecutionPolicy Bypass -File ext\cross-device\release.ps1 [-SkipTests] [-NoZip] [-NoTag]
# Convention: bump ext\cross-device\VERSION + ext\cross-device\CHANGELOG.md, commit, then run this script.
# Tags use the sync-v prefix so they never collide with the core app's vX.Y.Z tags.
param(
    [switch]$SkipTests,
    [switch]$NoZip,
    [switch]$NoTag
)
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$Repo = (Resolve-Path (Join-Path $Root '..\..')).Path
Set-Location $Repo

$version = ([System.IO.File]::ReadAllText((Join-Path $Root 'VERSION'), [System.Text.Encoding]::UTF8)).Trim()
$tag = "sync-v$version"
Write-Host ("== release " + $tag + " ==")

# 1. version bookkeeping
$changelog = [System.IO.File]::ReadAllText((Join-Path $Root 'CHANGELOG.md'), [System.Text.Encoding]::UTF8)
if ($changelog -notmatch ("(?m)^## \[{0}\]" -f [regex]::Escape($version))) {
    throw "CHANGELOG.md has no '## [$version]' section - add release notes first"
}
if (-not $NoTag) {
    $dirty = git status --porcelain
    if ($dirty) { throw "working tree is not clean - commit your changes first:`n$dirty" }
    $existing = git tag --list $tag
    if ($existing) { throw "tag $tag already exists" }
}

# 2. build
& (Join-Path $Root 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw "build failed" }
$exe = Join-Path $Root 'dist\SuperClipboard.Sync.exe'
if (-not (Test-Path $exe)) { throw "exe not found: $exe" }
$verOut = (& $exe --version | Out-String).Trim()
if (-not ($verOut -match [regex]::Escape($version))) { throw "exe reports '$verOut', expected $version" }
Write-Host ("exe: " + $verOut)

# 3. smoke test (needs an interactive desktop + curl.exe)
if (-not $SkipTests) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root 'tests\smoke.ps1')
    if ($LASTEXITCODE -ne 0) { throw "smoke test failed" }
}

# 4. package
if (-not $NoZip) {
    $stage = Join-Path $Root 'obj\pkg'
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item $exe $stage
    Copy-Item (Join-Path $Root 'README.md') $stage
    Copy-Item (Join-Path $Root 'CHANGELOG.md') $stage
    $license = Join-Path $Repo 'LICENSE'
    if (Test-Path $license) { Copy-Item $license $stage }
    $zip = Join-Path $Root ("dist\SuperClipboard.Sync-v" + $version + ".zip")
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host ("zip: " + $zip + "  " + [math]::Round((Get-Item $zip).Length / 1KB, 1) + " KB")
}

# 5. tag
if (-not $NoTag) {
    git tag -a $tag -m ("SuperClipboard Sync " + $version)
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
    Write-Host ("tagged " + $tag + " -> push with: git push origin main --tags")
}
Write-Host ("== done " + $tag + " ==")
