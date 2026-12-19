# Release SuperClipboard: build -> (smoke test) -> zip package -> git tag
# Usage: powershell -ExecutionPolicy Bypass -File release.ps1 [-SkipTests] [-NoZip] [-NoTag]
# Convention: bump VERSION + CHANGELOG.md, commit, then run this script.
param(
    [switch]$SkipTests,
    [switch]$NoZip,
    [switch]$NoTag
)
$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
Set-Location $Root

$version = ([System.IO.File]::ReadAllText((Join-Path $Root 'VERSION'), [System.Text.Encoding]::UTF8)).Trim()
$tag = "v$version"
Write-Host ("== release " + $tag + " ==")

# 1. version bookkeeping must be complete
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
$exe = (Get-ChildItem (Join-Path $Root 'dist') -Filter *.exe | Select-Object -First 1).FullName
$verOut = (& $exe --version | Out-String).Trim()
if (-not ($verOut -match [regex]::Escape($version))) { throw "exe reports '$verOut', expected $version" }
Write-Host ("exe: " + $verOut)

# 3. smoke test (needs an interactive desktop; kills/restarts the running app)
if (-not $SkipTests) {
    & powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File (Join-Path $Root 'tests\smoke.ps1')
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
    if (Test-Path (Join-Path $Root 'LICENSE')) { Copy-Item (Join-Path $Root 'LICENSE') $stage }
    $zip = Join-Path $Root ("dist\SuperClipboard-" + $tag + ".zip")
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $zip -CompressionLevel Optimal
    Write-Host ("zip: " + $zip + "  " + [math]::Round((Get-Item $zip).Length / 1KB, 1) + " KB")
}

# 5. tag
if (-not $NoTag) {
    git tag -a $tag -m ("SuperClipboard " + $tag)
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
    Write-Host ("tagged " + $tag + " -> push with: git push origin main --tags")
}
Write-Host ("== done " + $tag + " ==")
