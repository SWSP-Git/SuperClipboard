# 超级剪切板（SuperClipboard）

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Version](https://img.shields.io/badge/version-1.1.0-brightgreen.svg)](VERSION)

替代 Windows 自带「剪贴板历史（Win+V）」的轻量工具：单个 exe（约 67 KB），只依赖系统自带的 .NET Framework 4.8，无需安装、无第三方运行库。

当前版本：**v1.1.0**（见 [VERSION](VERSION) / [CHANGELOG.md](CHANGELOG.md)）

- 程序：[dist/超级剪切板.exe](dist/超级剪切板.exe)
- 数据目录：`%LOCALAPPDATA%\SuperClipboard\`（固定位置，关机/重启不丢）

## 设计取舍

- **选中即粘贴**：在面板里选一条（`Enter` 或单击）→ 内容写回剪贴板 → 面板隐藏 → 焦点还给原窗口的输入框 → 自动发送一次 `Ctrl+V`，内容直接落到光标处，不用再按第二遍。不想自动粘贴可在托盘取消勾选「选中后自动粘贴」（或 `config.ini` 里 `autoPaste=0`），改为只复制、由你自己按 `Ctrl+V`。程序不注册/不拦截键盘上的 Ctrl+V，只在选中的瞬间模拟一次按键。
- **默认热键 `Alt+V`**：独立热键，不碰系统 Win+V；想用 Win+V 打开可以在托盘里勾选「用 Win+V 打开（接管系统 Win+V）」。

## 功能

- **全类型捕获**：文本（含超长文本，默认单条上限 32 MB）、富文本 HTML、图片（PNG / CF_DIB / CF_DIBV5 / CF_BITMAP）、复制的文件列表。
- **持久化**：每条内容落盘到独立目录（内容文件 + 元数据 + 图片缩略图），重启后仍在；相同内容再次复制只更新时间并置顶，不产生重复。
- **面板**：搜索（空格分词，1 MB 以内文本可全文检索）、键盘选择、粘贴 / 仅复制 / 纯文本粘贴 / 置顶 / 删除、右键菜单、单击即粘贴、失焦自动隐藏。
- **多选合并粘贴**：按住 `Ctrl` 用左键点几条文本（绿色对勾标出，右下角显示「已选 N 条」），按 `Enter` 就把它们按**点选先后顺序**用换行符拼成一段，写回剪贴板并自动粘贴到光标处。再 `Ctrl+单击` 同一条可取消选择；`Ctrl+空格` 可用键盘切换当前行；右键菜单也有「合并粘贴所选 N 条」。
- **隐私过滤**：带 `ExcludeClipboardContentFromMonitorProcessing`、`Clipboard Viewer Ignore` 或 `CanIncludeInClipboardHistory=0` 标记的内容（密码管理器常用）不入库。
- **托盘菜单**：打开面板（`Alt+V`）/ 开机自启 / 用 Win+V 打开（可选接管）/ 选中后自动粘贴 / 禁用系统剪贴板历史 / 打开数据目录 / 清空未固定记录 / 退出。

## 快捷键

| 操作 | 按键 |
|---|---|
| 打开 / 关闭面板 | `Alt+V`；接管开启时 `Win+V` 也可以 |
| 选择 | `↑` `↓` / `PageUp` `PageDown`，鼠标悬停 / 单击 |
| 粘贴到原窗口光标处 | `Enter` 或单击条目 |
| 多选 / 取消多选某条（仅文本条目） | `Ctrl` + 鼠标左键单击，或 `Ctrl+空格` |
| 把已选的多条按换行拼接并粘贴 | `Enter`（或右键「合并粘贴所选 N 条」） |
| 仅复制，面板保持打开（可连续取多条） | `Ctrl+Enter` 或右键「仅复制」 |
| 纯文本粘贴（去掉 HTML） | `Shift+Enter` 或右键「纯文本粘贴」 |
| 置顶 / 取消置顶 | 右键菜单 |
| 删除选中条目 | `Del` 或右键「删除」 |
| 关闭面板 | `Esc` |

## 写回剪贴板的格式

- 文本：`CF_UNICODETEXT` + `CF_TEXT`，原内容带 HTML 时额外写 `HTML Format`
- 图片：`PNG` + `CF_DIB`（32/24 位 DIB）
- 文件：`CF_HDROP`

## 数据目录

```
%LOCALAPPDATA%\SuperClipboard\
├─ config.ini                 # 配置（改动后重启程序生效）
├─ app.log                    # 运行日志（超过 1 MB 自动截断保留末尾）
└─ items\
   └─ <yyyyMMdd-HHmmss-fff-xxxx>\
      ├─ meta.ini             # 类型/时间/大小/hash/来源程序/置顶/HTML/预览/字数/图片尺寸/文件数
      ├─ content.txt          # 文本（UTF-8）或文件路径（每行一条）
      ├─ content.png          # 图片
      ├─ content.html         # 可选：原始 CF_HTML
      └─ thumb.png            # 可选：160px 缩略图
```

## 配置项（config.ini）

| 键 | 默认 | 说明 |
|---|---|---|
| `hotkey` | `Alt+V` | 独立热键（`Ctrl/Alt/Shift/Win` + 键名，`F1`-`F24` 等；留空则不注册） |
| `takeOverWinV` | `0` | 是否接管 Win+V（托盘开关会同步改这一项） |
| `winvOwned` | `0` | 内部标记：`DisabledHotkeys` 里的 `V` 是本工具加的，退出时归还 |
| `autoPaste` | `1` | 选中条目后自动发送 Ctrl+V 粘贴；`0` = 只复制到剪贴板 |
| `startup` | `1` | 开机自启（写 `HKCU\...\Run\SuperClipboard`） |
| `maxItems` | `1000` | 最多保留条数（超出淘汰最旧的未固定项） |
| `maxTotalMB` | `2048` | 数据总量上限（MB，0 = 不限） |
| `retainDays` | `0` | 保留天数（0 = 永久） |
| `maxTextMB` | `32` | 单条文本上限（MB） |
| `maxImageMB` | `20` | 单张图片上限（MB） |

## Win+V 接管（可选，默认关闭）

Windows 11 的 Win+V 由资源管理器注册，低层键盘钩子吞掉 V 也拦不住系统面板（还会把 Win 键搞卡住）。本工具采用与 BetterClipboard 相同的正规做法：

1. 在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\DisabledHotkeys` 中加入 `V`（保留原有其他字符）；
2. 重启资源管理器让它生效（程序会自动重启一次，任务栏会闪一下，已打开的文件夹窗口会关闭）；
3. 用 `RegisterHotKey(MOD_WIN, V)` 注册 Win+V。

代价与恢复：

- 接管期间本工具没运行时 Win+V 不响应；托盘菜单「退出」会把 Win+V 还给资源管理器。
- 托盘菜单取消勾选「用 Win+V 打开」会立即移除 `V` 并重启资源管理器，Win+V 回到 Windows。

## 已知边界

- 自动粘贴向**管理员权限窗口**发送 Ctrl+V 会被 UIPI 拦截（面板本身仍能正常打开）：此时内容已写入剪贴板，手动 Ctrl+V 即可。
- 个别终端（Windows Terminal / 老式控制台）的粘贴键不同，自动粘贴可能无效；内容在剪贴板里，按它的粘贴键即可。
- 多选只支持文本条目（图片 / 文件列表按 `Ctrl+单击` 会提示「只有文本条目可以多选拼接」）；拼接时各条末尾的换行会先去掉，条目之间只用单个 `\n` 分隔，拼接结果按纯文本写入剪贴板。
- 已选条目后如果不用 `Enter` 而是普通单击某一行，会丢弃已选集合并直接粘贴那一行。
- 面板失焦即隐藏；右键菜单打开期间不隐藏。
- 面板按主显示器 DPI 缩放，多显示器不同缩放比例时尺寸按启动时 DPI 计算。
- 剪贴板被其他程序长时间占用时写回会失败并弹托盘提示（重试约 0.3 秒）。

## 可选扩展：跨设备同步（ext/cross-device）

本体保持轻量单 exe；跨设备只是**可选模块**，不装不影响任何功能。

[ext/cross-device](ext/cross-device/README.md) 是一个独立 exe（约 65 KB，`SuperClipboard.Sync.exe`）：

- 同一 Wi-Fi / 局域网内 **手机 ⇄ 电脑** 临时互传文本，不经过任何云端
- 电脑端窗口显示二维码，手机扫码用浏览器打开本地网页（**手机不用装 App**）
- 手机发来的文本立刻写入电脑剪贴板；电脑复制的文本出现在手机网页列表（默认 5 分钟过期）
- 内容只在内存、不落盘，关闭窗口即清空；随机配对 token，无 token 请求一律 401
- 与本体完全解耦：不需要本体运行；本体在运行时，手机发来的文本照常进入本体历史

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File ext\cross-device\build.ps1      # 编译
powershell -NoProfile -ExecutionPolicy Bypass -File ext\cross-device\tests\smoke.ps1   # 24 项冒烟
```

## 构建与测试

```powershell
# 构建（csc .NET Framework 4.8，/codepage:65001；版本号来自 VERSION，生成到 obj\Version.g.cs）
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1

# 重新生成图标（可选）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\make-icon.ps1

# 端到端冒烟测试（41 项；会清空测试用数据、改动剪贴板、重启几次资源管理器）
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File tests\smoke.ps1
```

## 版本管理

- **唯一版本源**：根目录 [VERSION](VERSION)（`MAJOR.MINOR.PATCH`）。`build.ps1` 读取它，生成 `obj\Version.g.cs`（`AssemblyVersion` / `AssemblyFileVersion` / `AssemblyInformationalVersion` / `BuildInfo.Version`），程序内托盘「关于」、启动日志 `启动 超级剪切板 vX.Y.Z`、`--version` 都取自这里。
- **变更记录**：[CHANGELOG.md](CHANGELOG.md)（每个版本必须有 `## [x.y.z]` 小节）。
- **发版流程**（`release.ps1` 会校验 CHANGELOG、工作区干净、exe 版本号、跑冒烟测试、打包、打标签）：

  ```powershell
  # 1) 改代码 -> 更新 VERSION 和 CHANGELOG.md
  # 2) 提交
  git add -A; git commit -m "feat: xxx"
  # 3) 发版：构建 + 冒烟测试 + dist\SuperClipboard-vX.Y.Z.zip + 附注标签 vX.Y.Z
  powershell -NoProfile -ExecutionPolicy Bypass -File release.ps1
  # 只构建打包不跑测试 / 跳过打包 / 跳过打标签
  powershell -NoProfile -ExecutionPolicy Bypass -File release.ps1 -SkipTests -NoZip -NoTag
  # 4) 推送（含标签）
  git push origin main --tags
  ```

- **分支/标签**：`main` 为开发主线，`v1.0.0` 这类带注释标签对应发布版本；`dist/` 与 `obj/` 不入库（见 `.gitignore`），发布件由 `release.ps1` 打包到 `dist\SuperClipboard-vX.Y.Z.zip` 或挂到 GitHub Release。
- **提交信息**：建议 `feat:` / `fix:` / `docs:` / `chore:` 前缀。

## 仓库结构

| 路径 | 说明 |
|---|---|
| `src/` | C# 源码（见下表） |
| `tests/smoke.ps1` | 端到端冒烟测试（41 项，powershell.exe -STA 运行） |
| `tools/make-icon.ps1` | 由脚本生成 `app.ico` |
| `build.ps1` | 构建脚本（读 `VERSION` → 生成版本信息 → csc 编译到 `dist\`） |
| `release.ps1` | 发版脚本（校验 → 构建 → 测试 → 打包 → git 标签） |
| `app.ico` | 程序图标 |
| `ext/cross-device/` | 可选扩展：跨设备同步（独立 exe、独立 `VERSION`、独立发版标签 `sync-vX.Y.Z`） |
| `VERSION` | 版本号唯一来源 |
| `CHANGELOG.md` | 更新日志 |
| `dist/`、`obj/` | 构建产物（不入库） |

## 源码结构（src/）

| 文件 | 职责 |
|---|---|
| `Native.cs` | Win32 P/Invoke：剪贴板、全局内存、热键、窗口/焦点 |
| `Config.cs` | config.ini 读写、热键解析 |
| `Storage.cs` | 条目模型、落盘/读取/去重/淘汰、缩略图、日志（含轮转） |
| `ClipboardIo.cs` | 剪贴板格式读写（文本/HTML/图片/DIB/文件）、隐私标记检测 |
| `PopupForm.cs` | 面板窗口：自绘列表、搜索、键盘与鼠标交互、多选、右键菜单 |
| `App.cs` | 托盘、隐藏消息窗口、捕获线程、复制流程、Win+V 可选接管、注册表开关 |
| `Program.cs` | 入口、单实例、`--version` / `--dump` / `--post` 模式 |

## 许可证

[GNU General Public License v3.0](LICENSE) © 2026 SWSP-Git

本项目和 `ext/cross-device/` 扩展模块均以 **GPL-3.0** 授权：可自由使用、修改、再分发，再分发（含修改版）须同样以 GPLv3 开源并附上许可证与源码；软件按「现状」提供，不附带任何担保。

欢迎提 Issue / PR：fork 后新建分支，改完跑一遍 `tests\smoke.ps1`（41 项全绿），再提 Pull Request；提交的贡献默认按 GPL-3.0 授权。
