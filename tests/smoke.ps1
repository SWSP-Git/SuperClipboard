# SuperClipboard end-to-end smoke test
# Run:  powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File tests\smoke.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing

# The app is per-monitor DPI aware; a DPI-unaware test process gets its posted mouse
# coordinates scaled by the system DPI factor, which would hit the wrong list row.
$dpiState = 'n/a'

Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;

public class TW {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr wp, IntPtr lp);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool f);
    [DllImport("user32.dll")] public static extern IntPtr SetFocus(IntPtr h);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
    public static string EnableDpiAwareness() {
        bool ok = SetProcessDpiAwarenessContext(new IntPtr(-4));
        return "dpiAware=" + ok + " err=" + Marshal.GetLastWin32Error();
    }
    [DllImport("user32.dll", SetLastError = true)] public static extern bool OpenClipboard(IntPtr h);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] public static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] public static extern IntPtr SetClipboardData(uint f, IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalAlloc(uint f, UIntPtr n);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalUnlock(IntPtr h);
    [DllImport("user32.dll")] public static extern uint RegisterClipboardFormat(string s);
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint f);

    [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL; public ushort wParamH; }
    [StructLayout(LayoutKind.Explicit)] public struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public INPUTUNION u; }
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint n, INPUT[] a, int size);

    public static void SendOne(ushort vk, bool up) {
        INPUT[] a = new INPUT[1]; a[0].type = 1; a[0].u.ki.wVk = vk; if (up) a[0].u.ki.dwFlags = 2;
        SendInput(1, a, Marshal.SizeOf(typeof(INPUT)));
    }
    public static void SendCombo(params ushort[] vks) {
        List<INPUT> l = new List<INPUT>();
        for (int i = 0; i < vks.Length; i++) { INPUT x = new INPUT(); x.type = 1; x.u.ki.wVk = vks[i]; l.Add(x); }
        for (int i = vks.Length - 1; i >= 0; i--) { INPUT x = new INPUT(); x.type = 1; x.u.ki.wVk = vks[i]; x.u.ki.dwFlags = 2; l.Add(x); }
        SendInput((uint)l.Count, l.ToArray(), Marshal.SizeOf(typeof(INPUT)));
    }

    [DllImport("user32.dll")] public static extern IntPtr GetFocus();
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    public static bool IsKeyDown(int vk) { return (GetAsyncKeyState(vk) & 0x8000) != 0; }
    [StructLayout(LayoutKind.Sequential)] public struct RECTX { public int L; public int T; public int R; public int B; }
    [StructLayout(LayoutKind.Sequential)] public struct GTI { public int cbSize; public uint flags; public IntPtr hwndActive; public IntPtr hwndFocus; public IntPtr hwndCapture; public IntPtr hwndMenuOwner; public IntPtr hwndMoveSize; public IntPtr hwndCaret; public RECTX rc; }
    [DllImport("user32.dll")] public static extern bool GetGUIThreadInfo(uint id, ref GTI g);
    public static string SpecialWindows() {
        System.Collections.Generic.List<string> r = new System.Collections.Generic.List<string>();
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            if (!IsWindowVisible(h)) return true;
            StringBuilder c = new StringBuilder(256); GetClassName(h, c, 256);
            StringBuilder t = new StringBuilder(256); GetWindowText(h, t, 256);
            string cls = c.ToString();
            if (cls == "ControlCenterWindow" || cls == "Windows.UI.Core.CoreWindow" || t.ToString() == "Start") r.Add(cls + "/" + t);
            return true;
        }, IntPtr.Zero);
        return string.Join("; ", r.ToArray());
    }

    public static string WinInfo(IntPtr h) {
        if (h == IntPtr.Zero) return "(null)";
        uint pid; GetWindowThreadProcessId(h, out pid);
        StringBuilder c = new StringBuilder(256); GetClassName(h, c, 256);
        StringBuilder t = new StringBuilder(256); GetWindowText(h, t, 256);
        return "pid=" + pid + " class=" + c + " title=" + t;
    }

    public static string FocusInfo(IntPtr hwnd) {
        uint pid; uint tid = GetWindowThreadProcessId(hwnd, out pid);
        GTI g = new GTI(); g.cbSize = Marshal.SizeOf(typeof(GTI));
        GetGUIThreadInfo(tid, ref g);
        return "tid=" + tid + " active=" + g.hwndActive + " focus=" + g.hwndFocus;
    }

    public static void ForceForeground(IntPtr hwnd) {
        IntPtr fg = GetForegroundWindow();
        uint pid; uint fgTid = GetWindowThreadProcessId(fg, out pid);
        uint cur = GetCurrentThreadId();
        bool att = fgTid != 0 && fgTid != cur && AttachThreadInput(cur, fgTid, true);
        SetForegroundWindow(hwnd);
        if (fgTid == cur || att) SetFocus(hwnd);
        if (att) AttachThreadInput(cur, fgTid, false);
    }

    public static bool SetDib(byte[] dib) {
        for (int t = 0; t < 20; t++) {
            if (OpenClipboard(IntPtr.Zero)) {
                EmptyClipboard();
                IntPtr h = GlobalAlloc(2, (UIntPtr)dib.Length);
                IntPtr p = GlobalLock(h);
                Marshal.Copy(dib, 0, p, dib.Length);
                GlobalUnlock(h);
                bool ok = SetClipboardData(8, h) != IntPtr.Zero;
                CloseClipboard();
                return ok;
            }
            System.Threading.Thread.Sleep(15);
        }
        return false;
    }

    // custom format payload = 4 zero bytes; text = UTF-16
    public static bool SetCustomAndText(string customFormat, string text) {
        for (int t = 0; t < 20; t++) {
            if (OpenClipboard(IntPtr.Zero)) {
                EmptyClipboard();
                IntPtr h1 = GlobalAlloc(0x42, (UIntPtr)4);
                SetClipboardData(RegisterClipboardFormat(customFormat), h1);
                byte[] b = Encoding.Unicode.GetBytes(text + "\0");
                IntPtr h2 = GlobalAlloc(2, (UIntPtr)b.Length);
                IntPtr p = GlobalLock(h2);
                Marshal.Copy(b, 0, p, b.Length);
                GlobalUnlock(h2);
                bool ok = SetClipboardData(13, h2) != IntPtr.Zero;
                CloseClipboard();
                return ok;
            }
            System.Threading.Thread.Sleep(15);
        }
        return false;
    }
}
"@

$Root = Split-Path -Parent $PSScriptRoot
$dpiState = [TW]::EnableDpiAwareness()
$exe = (Get-ChildItem (Join-Path $Root 'dist') -Filter *.exe | Select-Object -First 1).FullName
$procName = [System.IO.Path]::GetFileNameWithoutExtension($exe)
$data = Join-Path $env:LOCALAPPDATA 'SuperClipboard'
$itemsDir = Join-Path $data 'items'
$cfgPath = Join-Path $data 'config.ini'
$rid = [guid]::NewGuid().ToString('N').Substring(0, 8)
$script:fail = 0
$script:pass = 0

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:pass++; Write-Host ("PASS  " + $name + "  " + $detail) }
    else { $script:fail++; Write-Host ("FAIL  " + $name + "  " + $detail) }
}
function Kill-App {
    Get-Process -Name $procName -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}
function Start-App {
    $p = Start-Process -FilePath $exe -PassThru
    Start-Sleep -Milliseconds 1800
    if ($p.HasExited) { throw "app exited unexpectedly" }
    return $p
}
function Get-ItemDirs {
    return @(Get-ChildItem $itemsDir -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'meta.ini') } | Sort-Object Name -Descending)
}
function Read-Meta([string]$dir) {
    $m = @{}
    foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $dir 'meta.ini'), [System.Text.Encoding]::UTF8)) {
        $i = $line.IndexOf('=')
        if ($i -gt 0) { $m[$line.Substring(0, $i)] = $line.Substring($i + 1) }
    }
    return $m
}
function From-B64([string]$s) {
    if (-not $s) { return '' }
    return [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($s))
}
function Wait-Count([int]$target, [int]$timeoutMs) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        if ((Get-ItemDirs).Count -ge $target) { return $true }
        Start-Sleep -Milliseconds 40
    }
    return $false
}
function Get-ProcWindows([uint32]$procId, [bool]$visibleOnly) {
    $script:winList = New-Object System.Collections.ArrayList
    $script:curPid = $procId
    [TW]::EnumWindows({
        param($h, $l)
        $p = [uint32]0
        [TW]::GetWindowThreadProcessId($h, [ref]$p) | Out-Null
        if ($p -eq $script:curPid) {
            $t = New-Object System.Text.StringBuilder 256
            [TW]::GetWindowText($h, $t, 256) | Out-Null
            $vis = [TW]::IsWindowVisible($h)
            if ((-not $visibleOnly) -or $vis) { [void]$script:winList.Add(@{ H = $h; T = $t.ToString(); V = $vis }) }
        }
        return $true
    }, [IntPtr]::Zero) | Out-Null
    return $script:winList
}
function Get-Popup([uint32]$procId) {
    foreach ($w in (Get-ProcWindows $procId $true)) {
        if ($w.T -eq ([string][char]0x8D85 + [char]0x7EA7 + [char]0x526A + [char]0x5207 + [char]0x677F)) { return $w }
    }
    return $null
}
function Get-MsgWindow([uint32]$procId) {
    foreach ($w in (Get-ProcWindows $procId $false)) {
        if ($w.T -eq 'SuperClipboardMessageWindow') { return $w }
    }
    return $null
}
function Get-ChildEdit([IntPtr]$parent) {
    $script:kidList = New-Object System.Collections.ArrayList
    [TW]::EnumChildWindows($parent, {
        param($h, $l)
        $c = New-Object System.Text.StringBuilder 256
        [TW]::GetClassName($h, $c, 256) | Out-Null
        [void]$script:kidList.Add(@{ H = $h; C = $c.ToString() })
        return $true
    }, [IntPtr]::Zero) | Out-Null
    foreach ($k in $script:kidList) { if ($k.C -like '*EDIT*') { return $k.H } }
    return [IntPtr]::Zero
}
function Send-KeyTo([IntPtr]$h, [int]$vk, [int]$lParamDown) {
    [TW]::PostMessage($h, 0x0100, [IntPtr]$vk, [IntPtr]$lParamDown) | Out-Null
    Start-Sleep -Milliseconds 60
    [TW]::PostMessage($h, 0x0101, [IntPtr]$vk, [IntPtr]([int64]$lParamDown -bor 0xC0000000)) | Out-Null
}
function Get-ChildWindows([IntPtr]$parent) {
    $script:kidList2 = New-Object System.Collections.ArrayList
    [TW]::EnumChildWindows($parent, {
        param($h, $l)
        $c = New-Object System.Text.StringBuilder 256
        [TW]::GetClassName($h, $c, 256) | Out-Null
        $t = New-Object System.Text.StringBuilder 512
        [TW]::GetWindowText($h, $t, 512) | Out-Null
        [void]$script:kidList2.Add(@{ H = $h; C = $c.ToString(); T = $t.ToString() })
        return $true
    }, [IntPtr]::Zero) | Out-Null
    return $script:kidList2
}
function Get-ChildList([IntPtr]$parent) {
    foreach ($k in (Get-ChildWindows $parent)) { if ($k.C -like '*LISTBOX*') { return $k.H } }
    return [IntPtr]::Zero
}
function Click-Row([IntPtr]$pop, [IntPtr]$list, [int]$row, [int]$ih, [bool]$ctrl) {
    [TW]::ForceForeground($pop)
    Start-Sleep -Milliseconds 150
    # Ctrl (if wanted) is sent as a real keystroke so the app's ModifierKeys check sees it
    if ($ctrl) { [TW]::SendOne(0x11, $false); Start-Sleep -Milliseconds 100 }
    $x = 60
    $y = $row * $ih + [int]($ih / 2)
    $lp = [IntPtr](($y -shl 16) -bor $x)
    [TW]::PostMessage($list, 0x0201, [IntPtr]1, $lp) | Out-Null
    Start-Sleep -Milliseconds 80
    [TW]::PostMessage($list, 0x0202, [IntPtr]0, $lp) | Out-Null
    Start-Sleep -Milliseconds 220
    if ($ctrl) { [TW]::SendOne(0x11, $true); Start-Sleep -Milliseconds 80 }
}
function Get-PanelLabel([IntPtr]$pop) {
    foreach ($k in (Get-ChildWindows $pop)) { if ($k.T -match '已选|显示 |只有文本') { return $k.T } }
    return ''
}
function Open-Panel([uint32]$procId) {
    $mw = Get-MsgWindow $procId
    if (-not $mw) { return $null }
    [TW]::PostMessage($mw.H, 0x0312, [IntPtr]0x1001, [IntPtr]::Zero) | Out-Null
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 2500) {
        $pop = Get-Popup $procId
        if ($pop) { return $pop }
        Start-Sleep -Milliseconds 50
    }
    return $null
}
function Pump([int]$ms) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $ms) {
        [System.Windows.Forms.Application]::DoEvents()
        Start-Sleep -Milliseconds 15
    }
}
function Get-Text([string]$dir) {
    return [System.IO.File]::ReadAllText((Join-Path $dir 'content.txt'), [System.Text.Encoding]::UTF8)
}

# ---------------- setup ----------------
Kill-App
New-Item -ItemType Directory -Force -Path $itemsDir | Out-Null
Get-ChildItem $itemsDir -Directory -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
if (Test-Path $cfgPath) { Remove-Item $cfgPath -Force }
# normalize Explorer hotkey state: Win+V must belong to Windows before we start
$advKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced'
$curDisabled = (Get-ItemProperty $advKey -ErrorAction SilentlyContinue).DisabledHotkeys
if ($curDisabled -and ($curDisabled -match '[Vv]')) {
    $nextDisabled = ($curDisabled -replace '[Vv]', '')
    if ($nextDisabled) { Set-ItemProperty $advKey -Name DisabledHotkeys -Value $nextDisabled } else { Remove-ItemProperty $advKey -Name DisabledHotkeys -ErrorAction SilentlyContinue }
    Get-Process explorer -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 900
    if (-not (Get-Process explorer -ErrorAction SilentlyContinue)) { Start-Process explorer.exe }
    Start-Sleep -Milliseconds 1800
}
$app = Start-App
Check 'app starts' (-not $app.HasExited) ("pid=" + $app.Id + " test " + $dpiState)
Start-Sleep -Milliseconds 900
$appPid = [uint32]$app.Id
$msg = Get-MsgWindow $appPid
Check 'hidden message window exists' ($null -ne $msg) ('' + $msg.H)
$cfgText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
Check 'default config: hotkey=Alt+V, Win+V not taken over, autoPaste on' (($cfgText -match '(?m)^hotkey=Alt\+V\s*$') -and ($cfgText -match '(?m)^takeOverWinV=0\s*$') -and ($cfgText -match '(?m)^autoPaste=1\s*$')) ("cfg=" + ($cfgText -replace "`r?`n", ' | '))
$log = Join-Path $data 'app.log'
$logText = ''
if (Test-Path $log) { $logText = [System.IO.File]::ReadAllText($log, [System.Text.Encoding]::UTF8) }
Check 'hotkey registered without error' (-not ($logText -match 'RegisterHotKey failed'))

# ---------------- 1. text capture ----------------
$n0 = (Get-ItemDirs).Count
$t1 = "HELLO-TEXT-$rid"
[System.Windows.Forms.Clipboard]::SetText($t1)
$ok = Wait-Count ($n0 + 1) 2500
$newest = (Get-ItemDirs)[0]
$m = Read-Meta $newest.FullName
Check 'text captured' ($ok -and $m['type'] -eq 'text' -and (Get-Text $newest.FullName) -eq $t1) ("type=" + $m['type'] + " source=" + (From-B64 $m['source']))

# ---------------- 2. very long text ----------------
$n0 = (Get-ItemDirs).Count
$sb = New-Object System.Text.StringBuilder
for ($i = 0; $i -lt 20000; $i++) { [void]$sb.Append("第$i 行 long text payload ABCDEFGHIJKLMNOPQRSTUVWXYZ 0123456789 `r`n") }
$longText = $sb.ToString()
$sha = [System.Security.Cryptography.SHA256]::Create()
$expectHash = [BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($longText))).Replace('-', '')
[System.Windows.Forms.Clipboard]::SetText($longText)
$ok = Wait-Count ($n0 + 1) 8000
$newest = (Get-ItemDirs)[0]
$m = Read-Meta $newest.FullName
$gotText = Get-Text $newest.FullName
$gotHash = [BitConverter]::ToString($sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($gotText))).Replace('-', '')
Check 'long text captured intact' ($ok -and $m['type'] -eq 'text' -and $gotHash -eq $expectHash) ("chars=" + $m['chars'] + " bytes=" + $m['size'])

# ---------------- 3. image via SetImage (CF_BITMAP / CF_DIB) ----------------
$n0 = (Get-ItemDirs).Count
$bmp = New-Object System.Drawing.Bitmap 1024, 768
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::FromArgb(20, 60, 120))
$g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::Orange)), 100, 100, 500, 400)
$g.Dispose()
[System.Windows.Forms.Clipboard]::SetImage($bmp)
$ok = Wait-Count ($n0 + 1) 4000
$newest = (Get-ItemDirs)[0]
$m = Read-Meta $newest.FullName
$pngPath = Join-Path $newest.FullName 'content.png'
$thumbPath = Join-Path $newest.FullName 'thumb.png'
$imgOk = $false
if (Test-Path $pngPath) {
    $chk = [System.Drawing.Image]::FromFile($pngPath)
    $imgOk = ($chk.Width -eq 1024 -and $chk.Height -eq 768)
    $chk.Dispose()
}
Check 'image captured from SetImage' ($ok -and $m['type'] -eq 'image' -and $imgOk -and (Test-Path $thumbPath)) ("w=" + $m['w'] + " h=" + $m['h'])
$bmp.Dispose()

# ---------------- 4. image via raw CF_DIB ----------------
$n0 = (Get-ItemDirs).Count
$bmp2 = New-Object System.Drawing.Bitmap 320, 200
$g2 = [System.Drawing.Graphics]::FromImage($bmp2)
$g2.Clear([System.Drawing.Color]::Teal)
$g2.Dispose()
$ms = New-Object System.IO.MemoryStream
$bmp2.Save($ms, [System.Drawing.Imaging.ImageFormat]::Bmp)
$bmpBytes = $ms.ToArray()
$ms.Dispose()
$bmp2.Dispose()
$dib = New-Object byte[] ($bmpBytes.Length - 14)
[Array]::Copy($bmpBytes, 14, $dib, 0, $dib.Length)
$setOk = [TW]::SetDib($dib)
$ok = Wait-Count ($n0 + 1) 4000
$newest = (Get-ItemDirs)[0]
$m = Read-Meta $newest.FullName
Check 'image captured from raw CF_DIB' ($setOk -and $ok -and $m['type'] -eq 'image' -and $m['w'] -eq '320' -and $m['h'] -eq '200') ("w=" + $m['w'] + " h=" + $m['h'])

# ---------------- 5. file drop list ----------------
$n0 = (Get-ItemDirs).Count
$f1 = Join-Path $env:TEMP ("sc-$rid-a.txt")
$f2 = Join-Path $env:TEMP ("sc-$rid-b.pdf")
Set-Content -Path $f1 -Value 'hello' -Encoding ASCII
Set-Content -Path $f2 -Value 'pdf' -Encoding ASCII
$sc = New-Object System.Collections.Specialized.StringCollection
[void]$sc.Add($f1)
[void]$sc.Add($f2)
[System.Windows.Forms.Clipboard]::SetFileDropList($sc)
$ok = Wait-Count ($n0 + 1) 4000
$newest = (Get-ItemDirs)[0]
$m = Read-Meta $newest.FullName
$files = [System.IO.File]::ReadAllLines((Join-Path $newest.FullName 'content.txt'), [System.Text.Encoding]::UTF8)
Check 'file drop list captured' ($ok -and $m['type'] -eq 'files' -and $files.Count -eq 2 -and $files[0] -eq $f1 -and $files[1] -eq $f2) ("preview=" + (From-B64 $m['preview']))

# ---------------- 6. dedupe ----------------
$n0 = (Get-ItemDirs).Count
$dup = "DUP-TEXT-$rid"
[System.Windows.Forms.Clipboard]::SetText($dup)
[void](Wait-Count ($n0 + 1) 2500)
$n1 = (Get-ItemDirs).Count
[System.Windows.Forms.Clipboard]::SetText("x-$rid")
[void](Wait-Count ($n1 + 1) 2500)
$n2 = (Get-ItemDirs).Count
Start-Sleep -Milliseconds 400
[System.Windows.Forms.Clipboard]::SetText($dup)
Start-Sleep -Milliseconds 900
$n3 = (Get-ItemDirs).Count
$dumpFileD = Join-Path $env:TEMP ("sc-dump-d-$rid.txt")
$null = Start-Process -FilePath $exe -ArgumentList @('--dump', $dumpFileD) -PassThru -Wait
$dumpD = [System.IO.File]::ReadAllText($dumpFileD, [System.Text.Encoding]::UTF8)
$topLine = @($dumpD -split "`r?`n" | Where-Object { $_ -match "`ttext`t" })[0]
Check 'duplicate text deduped and moved to top' ($n3 -eq $n2 -and $topLine -match [regex]::Escape($dup)) ("count=" + $n3 + " top=" + $topLine)
Remove-Item $dumpFileD -Force -ErrorAction SilentlyContinue

# ---------------- 7. privacy formats ----------------
$n0 = (Get-ItemDirs).Count
[void][TW]::SetCustomAndText('ExcludeClipboardContentFromMonitorProcessing', "SECRET-EXCL-$rid")
Start-Sleep -Milliseconds 900
Check 'ExcludeClipboardContentFromMonitorProcessing skipped' ((Get-ItemDirs).Count -eq $n0)
[void][TW]::SetCustomAndText('CanIncludeInClipboardHistory', "SECRET-CANINC-$rid")
Start-Sleep -Milliseconds 900
Check 'CanIncludeInClipboardHistory=0 skipped' ((Get-ItemDirs).Count -eq $n0)
[System.Windows.Forms.Clipboard]::SetText("AFTER-PRIVACY-$rid")
$ok = Wait-Count ($n0 + 1) 2500
Check 'capture still works after privacy skip' $ok

# ---------------- 8. panel: select + Enter copies to clipboard ----------------
$n0 = (Get-ItemDirs).Count
$a = "AAA-$rid"
$b = "BBB-$rid"
[System.Windows.Forms.Clipboard]::SetText($a)
[void](Wait-Count ($n0 + 1) 2500)
[System.Windows.Forms.Clipboard]::SetText($b)
[void](Wait-Count ($n0 + 2) 2500)
[System.Windows.Forms.Clipboard]::SetText("TEMP-$rid")
$pop = Open-Panel $appPid
Check 'panel opens via WM_HOTKEY' ($null -ne $pop)
if ($pop) {
    $edit = Get-ChildEdit $pop.H
    Check 'search box found in panel' ($edit -ne [IntPtr]::Zero)
    # list: TEMP(newest), BBB, AAA -> move down twice to select AAA
    Send-KeyTo $edit 0x28 0x01500001
    Start-Sleep -Milliseconds 120
    Send-KeyTo $edit 0x28 0x01500001
    Start-Sleep -Milliseconds 120
    Send-KeyTo $edit 0x0D 0x001C0001
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $clip = ''
    while ($sw.ElapsedMilliseconds -lt 2000) {
        $clip = [System.Windows.Forms.Clipboard]::GetText()
        if ($clip -eq $a) { break }
        Start-Sleep -Milliseconds 60
    }
    Check 'Down/Down/Enter writes selected item back to clipboard' ($clip -eq $a) ("got=" + $clip)
    Start-Sleep -Milliseconds 300
    Check 'panel hides after paste' ($null -eq (Get-Popup $appPid))
}

# ---------------- 9. Alt+V (default independent hotkey) opens the panel ----------------
[TW]::SendOne(0x12, $false)
Start-Sleep -Milliseconds 70
[TW]::SendOne(0x56, $false)
Start-Sleep -Milliseconds 50
[TW]::SendOne(0x56, $true)
Start-Sleep -Milliseconds 50
[TW]::SendOne(0x12, $true)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$pop2 = $null
while ($sw.ElapsedMilliseconds -lt 2000) {
    $pop2 = Get-Popup $appPid
    if ($pop2) { break }
    Start-Sleep -Milliseconds 40
}
Check 'Alt+V opens our panel (RegisterHotKey)' ($null -ne $pop2)
if ($pop2) {
    Start-Sleep -Milliseconds 650
    $fgAltV = [TW]::GetForegroundWindow()
    $stillOpen = $null -ne (Get-Popup $appPid)
    Check 'Alt+V panel keeps focus' ($stillOpen -and $fgAltV -eq $pop2.H) ("fg=" + [TW]::WinInfo($fgAltV) + " popup=" + $pop2.H)
    [TW]::PostMessage($msg.H, 0x8001, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds 300
} else {
    [TW]::SendCombo([uint16]0x1B)
    Start-Sleep -Milliseconds 300
}
Check 'Alt+V panel hidden after toggle' ($null -eq (Get-Popup $appPid))

# ---------------- 10. persistence across restart ----------------
$countBefore = (Get-ItemDirs).Count
Kill-App
$dumpFile = Join-Path $env:TEMP ("sc-dump-$rid.txt")
$dumpProc = Start-Process -FilePath $exe -ArgumentList @('--dump', $dumpFile) -PassThru -Wait
$dump = ''
if (Test-Path $dumpFile) { $dump = [System.IO.File]::ReadAllText($dumpFile, [System.Text.Encoding]::UTF8) }
$dumpCount = -1
if ($dump -match 'items=(\d+)') { $dumpCount = [int]$Matches[1] }
Check 'data persists after process exit (--dump)' ($dumpCount -eq $countBefore -and $dumpCount -gt 0) ("count=" + $dumpCount + " expected=" + $countBefore)

$app = Start-App
$appPid = [uint32]$app.Id
$msg = Get-MsgWindow $appPid
Check 'app restarts with stored items' ($null -ne $msg -and (Get-ItemDirs).Count -ge $countBefore)

# ---------------- 11. Enter pastes directly into the focused control (auto-paste) ----------------
$form = New-Object System.Windows.Forms.Form
$form.Text = 'SuperClip Test Target'
$form.Width = 560
$form.Height = 220
$form.StartPosition = 'Manual'
$form.Left = 120
$form.Top = 120
$tb = New-Object System.Windows.Forms.TextBox
$tb.Multiline = $true
$tb.Dock = 'Fill'
$form.Controls.Add($tb)
$form.Show()
[TW]::ForceForeground($form.Handle)
[TW]::SetFocus($tb.Handle)
$tb.Focus()
Pump 200
$n0 = (Get-ItemDirs).Count
$pasteText = "PASTE-TARGET-$rid"
[System.Windows.Forms.Clipboard]::SetText($pasteText)
[void](Wait-Count ($n0 + 1) 2500)
$pop = Open-Panel $appPid
Check 'panel opens for auto-paste test' ($null -ne $pop)
if ($pop) {
    $edit = Get-ChildEdit $pop.H
    Send-KeyTo $edit 0x0D 0x001C0001
    Pump 1400
    $clipAfter = [System.Windows.Forms.Clipboard]::GetText()
    $fgInfoAfter = [TW]::FocusInfo($form.Handle)
    $fgHwndAfter = [TW]::GetForegroundWindow()
    Check 'Enter writes the item to the clipboard' ($clipAfter -eq $pasteText) ("clip=" + $clipAfter)
    Check 'Enter pastes directly into the focused control (no second Ctrl+V)' ($tb.Text -eq $pasteText) ("textbox=" + $tb.Text)
    Check 'panel hides and focus returns to the original control' (($null -eq (Get-Popup $appPid)) -and $fgHwndAfter -eq $form.Handle -and ($fgInfoAfter -match ("focus=" + $tb.Handle))) ("fg=" + [TW]::WinInfo($fgHwndAfter) + " | " + $fgInfoAfter + " tb=" + $tb.Handle)
}

# Ctrl+Enter: copy only, panel stays open, nothing pasted
if ($app -and -not $app.HasExited) {
    [TW]::ForceForeground($form.Handle)
    [TW]::SetFocus($tb.Handle)
    Pump 120
    $n0 = (Get-ItemDirs).Count
    $copyOnly = "COPY-ONLY-$rid"
    [System.Windows.Forms.Clipboard]::SetText($copyOnly)
    [void](Wait-Count ($n0 + 1) 2500)
    $tbBefore = $tb.Text
    $pop = Open-Panel $appPid
    if ($pop) {
        $edit = Get-ChildEdit $pop.H
        [TW]::SendOne(0x11, $false)
        Start-Sleep -Milliseconds 90
        Send-KeyTo $edit 0x0D 0x001C0001
        Start-Sleep -Milliseconds 200
        [TW]::SendOne(0x11, $true)
        Start-Sleep -Milliseconds 500
        $clipCO = [System.Windows.Forms.Clipboard]::GetText()
        Check 'Ctrl+Enter copies only, keeps the panel open, pastes nothing' (($null -ne (Get-Popup $appPid)) -and $clipCO -eq $copyOnly -and $tb.Text -eq $tbBefore) ("clip=" + $clipCO + " textbox=" + $tb.Text)
        [TW]::PostMessage($msg.H, 0x8001, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
        Start-Sleep -Milliseconds 300
    } else {
        Check 'Ctrl+Enter test panel opens' $false
    }
}

# autoPaste=0: Enter copies only; the user's own Ctrl+V does the paste
if ($app -and -not $app.HasExited) {
    $cfgText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
    $cfgText = $cfgText -replace '(?m)^autoPaste=1\s*$', 'autoPaste=0'
    [System.IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object System.Text.UTF8Encoding $false))
    Kill-App
    $app = Start-App
    Start-Sleep -Milliseconds 900
    $appPid = [uint32]$app.Id
    $msg = Get-MsgWindow $appPid
    [TW]::ForceForeground($form.Handle)
    [TW]::SetFocus($tb.Handle)
    $tb.Text = ''
    Pump 150
    $n0 = (Get-ItemDirs).Count
    $manual = "MANUAL-$rid"
    [System.Windows.Forms.Clipboard]::SetText($manual)
    [void](Wait-Count ($n0 + 1) 2500)
    $pop = Open-Panel $appPid
    if ($pop) {
        $edit = Get-ChildEdit $pop.H
        Send-KeyTo $edit 0x0D 0x001C0001
        Pump 900
        Check 'autoPaste=0: Enter copies only and does not paste' (([System.Windows.Forms.Clipboard]::GetText() -eq $manual) -and ($tb.Text -eq '') -and ($null -eq (Get-Popup $appPid))) ("clip=" + [System.Windows.Forms.Clipboard]::GetText() + " textbox=" + $tb.Text)
        [TW]::ForceForeground($form.Handle)
        [TW]::SetFocus($tb.Handle)
        Pump 120
        [TW]::SendCombo([uint16]0x11, [uint16]0x56)
        Pump 500
        Check 'autoPaste=0: native Ctrl+V pastes into the focused control' ($tb.Text -eq $manual) ("textbox=" + $tb.Text)
    } else {
        Check 'autoPaste=0 panel opens' $false
    }
    $cfgText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
    $cfgText = $cfgText -replace '(?m)^autoPaste=0\s*$', 'autoPaste=1'
    [System.IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object System.Text.UTF8Encoding $false))
    Kill-App
    $app = Start-App
    Start-Sleep -Milliseconds 900
    $appPid = [uint32]$app.Id
    $msg = Get-MsgWindow $appPid
}

# ---------------- 11b. Ctrl+click multi-select, Enter joins with newlines and pastes ----------------
if ($app -and -not $app.HasExited) {
    $n0 = (Get-ItemDirs).Count
    $mA = "MULTI-A-$rid"; $mB = "MULTI-B-$rid"; $mC = "MULTI-C-$rid"
    foreach ($t in @($mA, $mB, $mC)) {
        $before = (Get-ItemDirs).Count
        [System.Windows.Forms.Clipboard]::SetText($t)
        [void](Wait-Count ($before + 1) 2500)
        Start-Sleep -Milliseconds 120
    }
    [TW]::ForceForeground($form.Handle)
    [TW]::SetFocus($tb.Handle)
    $tb.Text = ''
    Pump 200
    $pop = Open-Panel $appPid
    if ($pop) {
        $list = Get-ChildList $pop.H
        $ih = [int][TW]::SendMessage($list, 0x01A1, [IntPtr]::Zero, [IntPtr]::Zero)
        if ($ih -le 0) { $ih = 108 }
        # row 0 = C (newest), row 1 = B, row 2 = A
        Click-Row $pop.H $list 2 $ih $true      # pick A
        $l1 = Get-PanelLabel $pop.H
        Click-Row $pop.H $list 0 $ih $true      # pick C
        $l2 = Get-PanelLabel $pop.H
        Click-Row $pop.H $list 2 $ih $true      # toggle A off again
        $l3 = Get-PanelLabel $pop.H
        Click-Row $pop.H $list 1 $ih $true      # pick B
        $l4 = Get-PanelLabel $pop.H
        $stillOpen = ($null -ne (Get-Popup $appPid))
        Check 'Ctrl+click keeps the panel open and tracks picked items' ($stillOpen -and ($l1 -match '已选 1 条') -and ($l2 -match '已选 2 条') -and ($l3 -match '已选 1 条') -and ($l4 -match '已选 2 条')) ("step1=" + $l1 + " | step2=" + $l2 + " | step3=" + $l3 + " | step4=" + $l4)
        $edit = Get-ChildEdit $pop.H
        Send-KeyTo $edit 0x0D 0x001C0001
        Pump 1400
        $clipMulti = [System.Windows.Forms.Clipboard]::GetText()
        $expect = $mC + "`n" + $mB
        $tbNorm = ($tb.Text -replace "`r`n", "`n")
        Check 'Enter joins picked items with newlines (pick order)' ($clipMulti -eq $expect) ("clip=[" + ($clipMulti -replace "`n", '\n') + "]")
        Check 'joined text is auto-pasted into the focused control' ($tbNorm -eq $expect) ("textbox=[" + ($tbNorm -replace "`n", '\n') + "]")
        Check 'panel hides after joined paste' ($null -eq (Get-Popup $appPid)) ''
    } else {
        Check 'multi-select panel opens' $false
    }
    $tb.Text = ''
}

# ---------------- 12. image write-back via panel ----------------
if ($app -and -not $app.HasExited) {
    $n0 = (Get-ItemDirs).Count
    $img = New-Object System.Drawing.Bitmap 640, 400
    $gi = [System.Drawing.Graphics]::FromImage($img)
    $gi.Clear([System.Drawing.Color]::Purple)
    $gi.Dispose()
    [System.Windows.Forms.Clipboard]::SetImage($img)
    $img.Dispose()
    $ok = Wait-Count ($n0 + 1) 4000
    $pop = Open-Panel $appPid
    if ($pop) {
        $edit = Get-ChildEdit $pop.H
        Send-KeyTo $edit 0x0D 0x001C0001
        Pump 900
        $hasPng = [TW]::IsClipboardFormatAvailable([TW]::RegisterClipboardFormat('PNG'))
        $hasDib = [TW]::IsClipboardFormatAvailable(8)
        $gotImg = [System.Windows.Forms.Clipboard]::GetImage()
        $dimOk = ($null -ne $gotImg -and $gotImg.Width -eq 640 -and $gotImg.Height -eq 400)
        if ($gotImg) { $gotImg.Dispose() }
        Check 'image written back to clipboard (PNG + CF_DIB)' ($ok -and $hasPng -and $hasDib -and $dimOk) ("png=$hasPng dib=$hasDib dimOk=$dimOk")
    } else {
        Check 'image write-back panel opens' $false
    }
    # clear textbox content that may have been pasted into
    $tb.Text = ''
}

# ---------------- 13. file drop write-back via panel ----------------
if ($app -and -not $app.HasExited) {
    $n0 = (Get-ItemDirs).Count
    $f3 = Join-Path $env:TEMP ("sc-$rid-c.txt")
    $f4 = Join-Path $env:TEMP ("sc-$rid-d.txt")
    Set-Content -Path $f3 -Value 'hello' -Encoding ASCII
    Set-Content -Path $f4 -Value 'world' -Encoding ASCII
    $sc = New-Object System.Collections.Specialized.StringCollection
    [void]$sc.Add($f3)
    [void]$sc.Add($f4)
    [System.Windows.Forms.Clipboard]::SetFileDropList($sc)
    $ok = Wait-Count ($n0 + 1) 4000
    $pop = Open-Panel $appPid
    if ($pop) {
        $edit = Get-ChildEdit $pop.H
        Send-KeyTo $edit 0x0D 0x001C0001
        Pump 900
        $gotFiles = [System.Windows.Forms.Clipboard]::GetFileDropList()
        $filesOk = ($gotFiles.Count -eq 2 -and $gotFiles[0] -eq $f3 -and $gotFiles[1] -eq $f4)
        $g0 = ''; $g1 = ''
        if ($gotFiles.Count -gt 0) { $g0 = $gotFiles[0] }
        if ($gotFiles.Count -gt 1) { $g1 = $gotFiles[1] }
        Check 'file drop list written back to clipboard' ($ok -and $filesOk) ("count=" + $gotFiles.Count + " got=[" + $g0 + " | " + $g1 + "]")
    } else {
        Check 'file write-back panel opens' $false
    }
}

# ---------------- 14. search filter ----------------
if ($app -and -not $app.HasExited) {
    $n0 = (Get-ItemDirs).Count
    $uniq = "UNIQUE-SEARCH-TOKEN-$rid"
    [System.Windows.Forms.Clipboard]::SetText($uniq)
    [void](Wait-Count ($n0 + 1) 2500)
    $pop = Open-Panel $appPid
    if ($pop) {
        $edit = Get-ChildEdit $pop.H
        # type into the search box via WM_CHAR
        foreach ($ch in $uniq.ToCharArray()) {
            [TW]::PostMessage($edit, 0x0102, [IntPtr][int]$ch, [IntPtr]1) | Out-Null
        }
        Start-Sleep -Milliseconds 400
        Send-KeyTo $edit 0x0D 0x001C0001
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $clip = ''
        while ($sw.ElapsedMilliseconds -lt 2000) {
            $clip = [System.Windows.Forms.Clipboard]::GetText()
            if ($clip -eq $uniq) { break }
            Start-Sleep -Milliseconds 60
        }
        Check 'search filters and Enter copies the match' ($clip -eq $uniq) ("got=" + $clip)
    } else {
        Check 'search test panel opens' $false
    }
}

# ---------------- 15. optional Win+V takeover (toggle in config, needs an Explorer restart) ----------------
$cfgText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
$cfgText = $cfgText -replace '(?m)^takeOverWinV=0\s*$', 'takeOverWinV=1'
[System.IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object System.Text.UTF8Encoding $false))
Kill-App
$app = Start-App
Start-Sleep -Milliseconds 3500
$appPid = [uint32]$app.Id
$msg = Get-MsgWindow $appPid
$disabledNow = (Get-ItemProperty $advKey -ErrorAction SilentlyContinue).DisabledHotkeys
Check 'Win+V takeover on: DisabledHotkeys contains V' ($disabledNow -match 'V') ("DisabledHotkeys=" + $disabledNow)
[TW]::SendOne(0x5B, $false)
Start-Sleep -Milliseconds 80
[TW]::SendOne(0x56, $false)
Start-Sleep -Milliseconds 50
[TW]::SendOne(0x56, $true)
Start-Sleep -Milliseconds 50
[TW]::SendOne(0x5B, $true)
$popW = $null
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ($sw.ElapsedMilliseconds -lt 2500) {
    $popW = Get-Popup $appPid
    if ($popW) { break }
    Start-Sleep -Milliseconds 40
}
Check 'Win+V opens our panel when takeover is enabled' ($null -ne $popW)
if ($popW) {
    Start-Sleep -Milliseconds 600
    $fgW = [TW]::GetForegroundWindow()
    $stillW = $null -ne (Get-Popup $appPid)
    Check 'Win+V panel keeps focus (system panel does not steal it)' ($stillW -and $fgW -eq $popW.H) ("fg=" + [TW]::WinInfo($fgW))
    [TW]::PostMessage($msg.H, 0x8001, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
    Start-Sleep -Milliseconds 300
} else {
    [TW]::SendCombo([uint16]0x1B)
    Start-Sleep -Milliseconds 300
}
Check 'Win key not left stuck after Win+V' (-not [TW]::IsKeyDown(0x5B)) ("lwin=" + [TW]::IsKeyDown(0x5B))
# turn takeover off again -> Win+V goes back to Windows
$cfgText = [System.IO.File]::ReadAllText($cfgPath, [System.Text.Encoding]::UTF8)
$cfgText = $cfgText -replace '(?m)^takeOverWinV=1\s*$', 'takeOverWinV=0'
[System.IO.File]::WriteAllText($cfgPath, $cfgText, (New-Object System.Text.UTF8Encoding $false))
Kill-App
$app = Start-App
Start-Sleep -Milliseconds 3500
$disabledAfter = (Get-ItemProperty $advKey -ErrorAction SilentlyContinue).DisabledHotkeys
Check 'Win+V takeover off: V removed from DisabledHotkeys' (-not ($disabledAfter -match '[Vv]')) ("DisabledHotkeys=[" + $disabledAfter + "]")

# ---------------- teardown ----------------
try { $form.Close(); $form.Dispose() } catch { }
Kill-App
Remove-Item $f1, $f2 -Force -ErrorAction SilentlyContinue
if ($f3) { Remove-Item $f3 -Force -ErrorAction SilentlyContinue }
if ($f4) { Remove-Item $f4 -Force -ErrorAction SilentlyContinue }
Remove-Item $dumpFile -Force -ErrorAction SilentlyContinue
$logText = ''
if (Test-Path $log) { $logText = [System.IO.File]::ReadAllText($log, [System.Text.Encoding]::UTF8) }
Write-Host "----"
Write-Host ("RESULT: pass=" + $script:pass + " fail=" + $script:fail)
if ($logText -match 'fatal|Exception') {
    Write-Host "---- app.log (tail) ----"
    Write-Host ($logText.Substring([Math]::Max(0, $logText.Length - 2500)))
}
if ($script:fail -gt 0) { exit 1 } else { exit 0 }
