# Changelog · 跨设备扩展（SuperClipboard Sync）

本文件记录扩展模块的独立版本；本体版本见仓库根目录 `CHANGELOG.md`。

## [0.1.0] - 2026-12-19

### Added

- 局域网临时互传文本：电脑启动窗口显示二维码 + 配对链接，手机扫码打开本地网页即可收发
- 手机 → 电脑：网页文本框发送，立刻写入 Windows 剪贴板
- 电脑 → 手机：监听电脑剪贴板，最近文本出现在手机网页「电脑剪贴板」列表（默认 5 分钟 TTL，内存存储、不落盘）
- 随机配对 token（`?t=` 或 `X-Token`），无 token / 错 token 返回 401
- 内置二维码编码器（byte 模式，v1–v10，ECC M，Reed-Solomon + BCH + 掩码惩罚打分），不依赖任何二维码库
- 主地址自动选择：优先有默认网关的非虚拟网卡（排除 Hyper-V / WSL / VMware / Docker / Tailscale / TAP 等）
- DPI 感知窗口（PerMonitorV2）
- CLI：`--version`、`--port`、`--ttl`、`--token`、`--host`、`--headless`、`--qr`、`--qr-png`
- 测试：`tests/smoke.ps1` 24 项端到端；`tests/qr/*.txt` 5 份回归向量（经 zxing-cpp 独立解码验证）
- 许可证：GNU General Public License v3.0（GPL-3.0，见仓库根目录 [LICENSE](../../LICENSE)）
