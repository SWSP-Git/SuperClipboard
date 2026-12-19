# Smoke tests for the SuperClipboard Sync extension.
# Run with Windows PowerShell:  powershell -NoProfile -ExecutionPolicy Bypass -File tests\smoke.ps1
# (needs Req.exe, present on Windows 10 1803+)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'dist\SuperClipboard.Sync.exe'
$version = ([System.IO.File]::ReadAllText((Join-Path $root 'VERSION'), [System.Text.Encoding]::UTF8)).Trim()
$utf8 = New-Object System.Text.UTF8Encoding $false

$script:pass = 0
$script:fail = 0
function Check([string]$name, [bool]$cond, [string]$detail = '') {
    if ($cond) { $script:pass++; Write-Host ("PASS  " + $name) }
    else {
        $script:fail++
        if ($detail) { Write-Host ("FAIL  " + $name + "  [" + $detail + "]") } else { Write-Host ("FAIL  " + $name) }
    }
}

if (-not (Test-Path $exe)) { throw "exe not found: $exe (run build.ps1 first)" }

# ---------- version ----------
$verOut = (& $exe --version | Out-String).Trim()
Check 'version' ($verOut -eq ('SuperClipboard Sync v' + $version)) $verOut

# ---------- QR regression vectors (validated against zxing-cpp decoding) ----------
$qrDir = Join-Path $PSScriptRoot 'qr'
foreach ($f in (Get-ChildItem -Path $qrDir -Filter *.txt | Sort-Object Name)) {
    $lines = [System.IO.File]::ReadAllLines($f.FullName, [System.Text.Encoding]::UTF8)
    $text = $lines[0]
    $expected = (@($lines[1..($lines.Length - 1)] | Where-Object { $_.Length -gt 0 })) -join "`n"
    $raw = (& $exe --qr $text | Out-String)
    $actual = (@($raw -split "`r?`n" | Where-Object { $_.Length -gt 0 })) -join "`n"
    Check ("qr vector " + $f.BaseName) ($actual -eq $expected) ("len=" + $actual.Length)
}

# ---------- HTTP / clipboard round trip ----------
$origClip = $null
try { $origClip = [System.Windows.Forms.Clipboard]::GetText() } catch { }
$tmpBody = Join-Path $env:TEMP ('sync_smoke_body_' + [guid]::NewGuid().ToString('N') + '.txt')

function Req([string]$url, [string]$method = 'GET', [string]$bodyFile = $null, [string]$extraHeader = $null) {
    $cargs = @('-s', '-m', '5', '-w', '|%{http_code}', '-X', $method)
    if ($extraHeader) { $cargs += @('-H', $extraHeader) }
    if ($bodyFile) { $cargs += @('-H', 'Content-Type: text/plain; charset=utf-8', '--data-binary', ('@' + $bodyFile)) }
    $cargs += $url
    $out = (& curl.exe @cargs | Out-String).TrimEnd("`r", "`n")
    $idx = $out.LastIndexOf('|')
    $code = 0
    if ($idx -ge 0) { [void][int]::TryParse($out.Substring($idx + 1).Trim(), [ref]$code) }
    $body = if ($idx -ge 0) { $out.Substring(0, $idx) } else { $out }
    return @{ Code = $code; Body = $body }
}

$tok = 'smoke-' + [guid]::NewGuid().ToString('N').Substring(0, 16)
$tl = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
$tl.Start(); $port = $tl.LocalEndpoint.Port; $tl.Stop()
$base = "http://127.0.0.1:$port"

$proc = Start-Process -FilePath $exe -ArgumentList @('--headless', '--host', 'loopback', '--port', "$port", '--token', $tok, '--ttl', '3') -PassThru
try {
    $ready = $false
    for ($i = 0; $i -lt 25; $i++) {
        Start-Sleep -Milliseconds 200
        $r = Req ($base + "/?t=" + $tok)
        if ($r.Code -eq 200) { $ready = $true; break }
    }
    Check 'server ready' $ready ("port=" + $port)

    Check 'no token -> 401' ((Req ($base + '/')).Code -eq 401)
    Check 'bad token -> 401' ((Req ($base + '/?t=bad')).Code -eq 401)
    Check 'api without token -> 401' ((Req ($base + '/api/items')).Code -eq 401)

    $page = Req ($base + '/?t=' + $tok)
    Check 'page 200' ($page.Code -eq 200)
    Check 'page has title' ($page.Body -match '跨设备')
    Check 'page embeds token' ($page.Body -match [regex]::Escape($tok))
    Check 'page has send button' ($page.Body -match '发送到电脑')
    Check 'page has no external assets' (-not ($page.Body -match 'https?://'))

    Check 'X-Token header works' ((Req ($base + '/api/items') 'GET' $null ('X-Token: ' + $tok)).Code -eq 200)

    $phoneText = '来自手机-smoke 中文 "引号"'
    [System.IO.File]::WriteAllText($tmpBody, $phoneText, $utf8)
    $send = Req ($base + '/api/send?t=' + $tok) 'POST' $tmpBody
    Check 'send 200 ok' ($send.Code -eq 200 -and $send.Body -match '"ok":true') $send.Body
    Start-Sleep -Milliseconds 200
    $clip = [System.Windows.Forms.Clipboard]::GetText()
    Check 'phone text reached clipboard' ($clip -eq $phoneText) $clip

    [System.IO.File]::WriteAllText($tmpBody, '   ', $utf8)
    Check 'empty send -> 400' ((Req ($base + '/api/send?t=' + $tok) 'POST' $tmpBody).Code -eq 400)

    $pcText = "电脑复制-smoke`n第二行 `"quoted`""
    [System.Windows.Forms.Clipboard]::SetText($pcText)
    Start-Sleep -Milliseconds 600
    $items = Req ($base + '/api/items?t=' + $tok)
    $parsed = $null
    try { $parsed = $items.Body | ConvertFrom-Json } catch { }
    $found = $false
    if ($parsed -and $parsed.items) {
        foreach ($it in $parsed.items) { if ($it.text -eq $pcText) { $found = $true } }
    }
    Check 'pc clipboard visible to phone' $found $items.Body
    Check 'items newest first' ($parsed -and $parsed.items.Count -ge 2 -and $parsed.items[0].text -eq $pcText) $items.Body

    $stateFile = Join-Path $env:LOCALAPPDATA 'SuperClipboard\sync\state.json'
    $state = $null
    try { $state = Get-Content $stateFile -Raw -Encoding UTF8 | ConvertFrom-Json } catch { }
    Check 'state file matches' ($state -and $state.port -eq $port -and $state.token -eq $tok -and $state.headless -eq $true)

    Start-Sleep -Milliseconds 3600
    $after = Req ($base + '/api/items?t=' + $tok)
    $parsed2 = $null
    try { $parsed2 = $after.Body | ConvertFrom-Json } catch { }
    Check 'ttl expires items' ($parsed2 -and @($parsed2.items).Count -eq 0) $after.Body

    Check 'process still alive' (-not $proc.HasExited)
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 200
    try { if ($origClip) { [System.Windows.Forms.Clipboard]::SetText($origClip) } } catch { }
    if (Test-Path $tmpBody) { Remove-Item $tmpBody -Force -ErrorAction SilentlyContinue }
}

Write-Host ""
Write-Host ("RESULT: " + $script:pass + " passed, " + $script:fail + " failed")
if ($script:fail -gt 0) { exit 1 }
exit 0
