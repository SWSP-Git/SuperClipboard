# 超级剪切板 · 跨设备扩展（SuperClipboard Sync）

一个**可选**的小模块：手机 ⇄ 电脑在同一 Wi-Fi / 局域网内临时互传文本。
效果类似 Windows 的云剪贴板，但**不经过任何云端**：内容只留在电脑内存里，默认 5 分钟自动消失，关掉窗口就没了。

- 独立 exe（约 65 KB），不需要安装，不需要超级剪切板本体一起运行
- 手机端**不用装 App**：扫电脑上的二维码，用浏览器打开一个本地网页即可
- 每次启动生成随机配对 token，只接受带 token 的请求；只监听本机网卡
- 不支持云、不做账号、不落盘

## 怎么用

1. 运行 `SuperClipboard.Sync.exe`（或 `dist\SuperClipboard.Sync.exe`），窗口显示二维码和一个配对链接
2. 手机连同一个 Wi-Fi，扫码打开网页（打不开就用「复制链接」把链接发给手机，或直接手输）
3. **手机 → 电脑**：在网页文本框里粘贴/输入，点「发送到电脑」；文字会立刻写进电脑剪贴板，你在电脑上直接 `Ctrl+V` 就行。若超级剪切板本体在运行，这条文本也会照常进入本体的历史记录
4. **电脑 → 手机**：在电脑上正常复制文本，它会出现在手机网页的「电脑剪贴板」列表里（默认保留 5 分钟），点「复制」就能在手机上粘贴
5. 关掉窗口 = 断开连接，内存里的内容全部清空

> 手机与电脑必须在同一局域网（同一个 Wi-Fi，或手机热点下电脑连手机热点）。
> 首次运行 Windows 防火墙可能会询问，允许「专用网络」即可。

## 安全与边界

- 只做**文本**，不传图片/文件（v0.1）
- 通信是局域网内明文 HTTP + token（`?t=...` 或 `X-Token` 头），**不要发密码、验证码以外的敏感内容**；网页上也有相同提示
- token 每次启动随机生成，重启即失效；链接被谁扫到谁就能连，所以不要把二维码/链接发到公共群
- 内容只在内存（`ItemStore`），TTL 到点自动删；不写 `%LOCALAPPDATA%\SuperClipboard\items`
- 不绑定 `0.0.0.0` 以外的公网接口：默认只监听本机各网卡的 IPv4；`--host loopback` 可只监听本机（测试用）
- 状态文件 `%LOCALAPPDATA%\SuperClipboard\sync\state.json` 只记录端口/token/地址，退出时删除（被强杀时会残留）

## 命令行

```
SuperClipboard.Sync.exe [--port N] [--ttl 秒] [--token HEX] [--host IP|loopback|any] [--headless]
SuperClipboard.Sync.exe --version
SuperClipboard.Sync.exe --qr <文本>                 # 输出 0/1 矩阵（回归测试用）
SuperClipboard.Sync.exe --qr-png <文本> <out.png>   # 输出二维码 PNG
```

| 参数 | 默认 | 说明 |
|---|---|---|
| `--port` | `28463` | 监听端口；`0` = 随机端口 |
| `--ttl` | `300` | 手机可见的「电脑剪贴板」保留秒数 |
| `--token` | 随机 32 位 hex | 配对令牌（测试时固定用） |
| `--host` | 自动 | 自动 = 所有可用 IPv4 网卡（有网关的物理网卡优先作为二维码地址） |
| `--headless` | 关 | 不显示窗口，只跑服务（自动化测试用） |

窗口里二维码地址的选择规则：优先「有默认网关且不是虚拟网卡」的地址（排除 Hyper-V / WSL / VMware / Docker / Tailscale / TAP 等），否则退到私有网段，再否则 127.0.0.1。

## 目录

```
ext/cross-device/
├─ VERSION            独立版本号（0.1.0）
├─ CHANGELOG.md
├─ README.md
├─ build.ps1          编译 -> dist\SuperClipboard.Sync.exe（纯 ASCII）
├─ release.ps1        校验 CHANGELOG/工作区/tag -> build -> smoke -> zip -> tag sync-vX.Y.Z
├─ src/
│  ├─ Program.cs      入口、参数、网卡排序、状态文件
│  ├─ SyncForm.cs     二维码窗口（DPI 感知、缩放布局）
│  ├─ HttpServer.cs   极简 HTTP/1.1（GET /、GET /api/items、POST /api/send）
│  ├─ WebPage.cs      手机网页（单文件、无外部资源）
│  ├─ ItemStore.cs    内存环形列表 + TTL
│  ├─ ClipboardMonitor.cs  隐藏窗口监听剪贴板（跳过自己写入的）
│  ├─ Native.cs       剪贴板 / DPI Win32
│  └─ QrCode.cs       内置二维码编码器（byte 模式，v1–v10，ECC M，含 RS/BCH/掩码打分）
└─ tests/
   ├─ smoke.ps1       24 项端到端（HTTP 鉴权、往返、TTL、状态文件、二维码回归）
   └─ qr/*.txt        二维码回归向量（每份都经 zxing-cpp 独立解码验证过）
```

## 开发

```powershell
# 编译
powershell -NoProfile -ExecutionPolicy Bypass -File ext\cross-device\build.ps1

# 冒烟（需要交互桌面 + curl.exe；会占用剪贴板，结束会还原）
powershell -NoProfile -ExecutionPolicy Bypass -File ext\cross-device\tests\smoke.ps1

# 发版（先改 VERSION + CHANGELOG.md 并 commit）
powershell -NoProfile -ExecutionPolicy Bypass -File ext\cross-device\release.ps1
git push origin main --tags
```

测试脚本保持 **UTF-8 BOM**（PowerShell 5.1 读中文需要）；`build.ps1` / `release.ps1` 保持纯 ASCII。

### 已知限制 / 后续

- 仅同一局域网；跨网需要可选中继（未做）
- 仅文本；图片/文件未做
- 二维码编码器只覆盖 v1–v10（最多约 213 字节，足够装下配对链接）
- 一个电脑只跑一个会话（单实例互斥），多手机共享同一页面即可
- 手机网页每 1.5 秒轮询一次 `/api/items`（没有用 SSE/WebSocket，够用且简单）

## 许可证

[GNU General Public License v3.0](../../LICENSE) © 2026 SWSP-Git（与超级剪切板本体一致）
