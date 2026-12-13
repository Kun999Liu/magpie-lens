# Magpie Lens

Magpie Lens 是一个 Windows 桌面小工具，用来查看 Codex Desktop 的本机用量。它提供会话状态栏、最近会话固定选择和用量历史看板。

## 功能

- 看板显示 Token 总量、成功请求数、输出速度、缓存命中率和首 Token 延迟。
- 7 日、30 日和全部记录视图展示输入、缓存读取与输出趋势，并按模型列出用量。
- 选择最近会话可查看单独统计，再固定该会话供底部状态栏跟踪；选择自动跟随可恢复默认行为。
- 状态栏位于 Codex 输入区上方，显示当前会话的速度、Token 与缓存、总耗时和上下文占用，点击指标可展开详细信息。
- 支持浅色、深色、窄窗口与高分屏布局。托盘菜单可以重开看板、固定会话、显示或隐藏状态栏、退出程序。

## 数据与隐私

应用只读取本机 Magpie 用量日志、Codex 会话数据库和少量显示布局设置。数据库以只读模式打开，应用不访问登录凭据，不联网，也不保存会话提示词或回复内容。

输入 Token 按 `in + cache_read + cache_write` 汇总。缓存命中率按 `cache_read / 输入 Token` 计算。输出 Token 使用日志中的 `out` 字段。看板中的输出速度按有有效耗时的请求合并计算，首 Token 显示中位数。

默认用量日志路径是 `%USERPROFILE%\.config\magpie\usage.jsonl`。设置 `XDG_CONFIG_HOME` 时，日志从该目录下的 `magpie\usage.jsonl` 读取。若文件位于其他位置，可执行：

```powershell
.\MagpieLens.exe --usage-log "D:\path\usage.jsonl"
```

会话读取 `%USERPROFILE%\.codex` 下的 `thread_history_*.sqlite` 和 `state_*.sqlite`。设置 `CODEX_HOME` 或 `CODEX_SQLITE_HOME` 时会使用对应目录。

## 运行与构建

直接运行 `MagpieLens.exe` 即可。关闭看板窗口会将其收起到系统托盘，右键托盘图标可以重新打开或退出。

需要 Windows 10 或更新版本，以及系统自带的 .NET Framework 4.x。用 Windows PowerShell 在此目录运行 `.\Build.ps1` 可重新生成 `MagpieLens.exe`。运行 `.\Build.ps1 -Test` 会执行项目自带的检查。

## 下载

从 [Releases](https://github.com/Kun999Liu/magpie-lens/releases/latest) 下载最新的 Windows 可执行文件。也可以下载此仓库的源码，使用上面的构建步骤生成程序。

## 许可证

本项目采用 MIT 许可证，详见 [LICENSE](LICENSE)。

## 相近项目

Magpie Lens 的功能方向参考了 Codex Pulse 的本地会话选择、额度与用量面板，以及 Agent Speed 的轻量实时速度监控。Magpie Lens 保留 Windows 原生状态栏并加入本地历史趋势。

[Codex Pulse](https://github.com/hzh030430/codex-pulse) · [Agent Speed](https://github.com/zoefix/agent-speed) · [Claude Code Usage Monitor](https://github.com/CodeZeno/Claude-Code-Usage-Monitor)
