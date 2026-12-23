# 更新日志（CHANGELOG）

本项目遵循 [语义化版本](https://semver.org/lang/zh-CN/)：`MAJOR.MINOR.PATCH`
- MAJOR：不兼容的配置/数据/行为变更
- MINOR：向下兼容的新功能
- PATCH：向下兼容的问题修复

格式参考 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/)。版本号唯一来源是仓库根目录的 `VERSION` 文件，`build.ps1` 会把它写入程序集版本与托盘「关于」。

## [1.1.1] - 2026-12-23

### 修复
- 开机自启现在每次启动都会自检并自动修复：`startup=1` 时若 `HKCU\...\Run` 项缺失或指向旧路径（程序被移动、注册表被清理等），启动时写回当前 exe 路径；托盘「开机自启」的勾选状态改为校验注册表值是否真的指向当前 exe（旧路径会显示未勾选，点击即重新登记）
- 启动日志新增一行 `exe=<路径> startup=<0|1> runEntry=<ok|missing>`，方便排查自启问题

## [1.1.0] - 2026-12-21

### 新增
- 可选扩展 `ext/cross-device/`：跨设备同步（SuperClipboard Sync v0.1.0，独立 exe、独立版本号与 `sync-vX.Y.Z` 标签）。同一局域网内手机 ⇄ 电脑临时互传文本，手机扫码打开本地网页免装 App；内容只存内存、默认 5 分钟过期；随机配对 token；详见 [ext/cross-device/README.md](ext/cross-device/README.md)。

### 变更
- 许可证由 MIT 改为 **GNU General Public License v3.0**（GPL-3.0），本体与 `ext/cross-device/` 扩展统一适用，完整条款见 [LICENSE](LICENSE)。

## [1.0.0] - 2026-12-19

首个正式版本。

### 新增
- 剪贴板历史捕获：文本（单条默认上限 32 MB）、HTML、图片（PNG / CF_DIB / CF_DIBV5 / CF_BITMAP）、复制的文件列表。
- 持久化存储：`%LOCALAPPDATA%\SuperClipboard\items\<id>\`，内容文件 + `meta.ini` + 图片缩略图；SHA256 去重，重复内容只更新时间并置顶。
- 隐私过滤：带 `ExcludeClipboardContentFromMonitorProcessing`、`Clipboard Viewer Ignore`、`CanIncludeInClipboardHistory=0` 标记的内容不入库。
- 弹出面板：`Alt+V` 打开/关闭，自绘列表 + 缩略图/徽标，搜索（空格分词，1 MB 内文本可全文检索），键盘与鼠标操作，失焦自动隐藏。
- 选中即粘贴：`Enter` / 单击 / 右键「粘贴」→ 写回剪贴板 → 焦点回到原窗口输入框 → 自动发送一次 `Ctrl+V`。`Ctrl+Enter` 仅复制并保持面板打开，`Shift+Enter` 纯文本粘贴。
- 多选合并粘贴：`Ctrl+单击` 多条文本（绿底 + ✓，右下角「已选 N 条」），`Enter` 按点选先后顺序用换行拼接并自动粘贴；`Ctrl+空格` 键盘切换；右键「合并粘贴所选 N 条」。
- 托盘菜单：打开面板、开机自启、用 Win+V 打开（可选接管系统 Win+V）、选中后自动粘贴、禁用系统剪贴板历史、打开数据目录、清空未固定记录、关于、退出。
- `config.ini`：`hotkey` / `takeOverWinV` / `winvOwned` / `autoPaste` / `startup` / `maxItems` / `maxTotalMB` / `retainDays` / `maxTextMB` / `maxImageMB`。
- 命令行辅助：`--version`、`--dump [outFile]`、`--post <hex>`。
- 端到端冒烟测试 `tests/smoke.ps1`（41 项）。

### 说明
- 单个 exe（约 67 KB），只依赖系统自带的 .NET Framework 4.8，无需安装。
- 已知边界见 README「已知边界」。
