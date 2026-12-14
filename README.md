<div align="center">

<h1>Magpie Lens</h1>

<p>在 Windows 上查看 Codex Desktop 的会话状态、Token 用量与历史趋势。</p>

<p>
  <a href="https://github.com/Kun999Liu/magpie-lens/releases/latest"><img src="https://img.shields.io/github/v/release/Kun999Liu/magpie-lens?style=flat-square&amp;color=8B5CF6" alt="最新发布版本"></a>
  <a href="#快速开始"><img src="https://img.shields.io/badge/Windows-10%2B-0078D4?style=flat-square" alt="支持 Windows 10 及更新版本"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-14B8A6?style=flat-square" alt="MIT 许可证"></a>
</p>

<p>
  <a href="https://github.com/Kun999Liu/magpie-lens/releases/latest"><strong>下载最新版</strong></a>
  &nbsp;·&nbsp; <a href="#快速开始">快速开始</a>
  &nbsp;·&nbsp; <a href="#功能">功能</a>
  &nbsp;·&nbsp; <a href="#从源码构建">构建指南</a>
  &nbsp;·&nbsp; <a href="https://github.com/Kun999Liu/magpie-lens/issues">问题反馈</a>
</p>

</div>

<p align="center">
  <img src="docs/assets/dashboard.png" width="1000" alt="Magpie Lens 用量看板，展示 24 小时趋势、模型与会话用量筛选和底部数据源读取状态">
</p>

<p align="center"><sub>v1.3.0 真实界面预览，使用示例数据。</sub></p>

## 快速开始

1. 从最新发布页下载 Windows ZIP 压缩包。[前往 Releases](https://github.com/Kun999Liu/magpie-lens/releases/latest)
2. 解压后双击 `MagpieLens.exe`，打开用量看板。
3. 在看板中查看用量与最近会话，选择会话后点击「固定所选」供状态栏跟踪，点击「自动跟随」恢复默认行为。

| 项目 | 说明 |
| --- | --- |
| 运行环境 | Windows 10 或更新版本、.NET Framework 4.x |
| 数据来源 | 本机 Magpie 用量日志、Codex 数据库与会话事件文件 |
| 发布附件 | Windows ZIP、独立 EXE、`SHA256SUMS.txt` |
| 托盘操作 | 关闭看板后收起到系统托盘，右键图标可重新打开看板或退出程序 |

> 用量统计依赖本机已有的 Magpie `usage.jsonl` 和 Codex 会话记录。自定义路径见下方「数据与隐私」。

## 功能

| 功能 | 可以查看或操作的内容 |
| --- | --- |
| **用量看板** | Token 总量、成功请求数、输出速度、缓存命中率和首 Token 延迟 |
| **历史趋势** | 最近 24 小时、7 日、30 日或全部记录中的输入、缓存读取与输出变化，悬停查看时间段、Token 分类和请求数；点击柱状图可按对应时段筛选看板 |
| **模型筛选** | 点击模型分布中的模型，查看该模型的指标、趋势和会话用量；再次点击可清除筛选 |
| **会话选择** | 最近 100 个 Codex 会话按当前范围的 Token 用量排序，并显示各会话用量；选择会话查看该会话在本地用量日志中的统计，再次点击可清除筛选 |
| **组合筛选** | 日期范围、图表时段、模型和会话筛选可以组合使用，点击「清除筛选」可清除图表时段、模型和会话筛选 |
| **会话状态栏** | 停靠在 Codex 主窗口外侧，查看速度、Token 与缓存、总耗时和上下文占用，点击指标展开详情 |
| **数据源状态** | 看板底部显示用量日志、Codex 会话库和当前轮次日志的读取状态与最近检查时间，悬停查看逐项说明和记录数量 |
| **桌面适配** | 浅色与深色、窄窗口、高分屏布局，以及托盘中的状态栏显隐、会话切换和完整数值查看 |

状态栏会优先停靠在 Codex 窗口下方，其次尝试上方、右侧和左侧。窗口最大化或外侧空间不足时，状态栏会收起到系统托盘。拖动左侧把手可以调整位置，位置会随窗口移动并保存到 `%LOCALAPPDATA%\MagpieLens\position.txt`；双击把手或使用托盘菜单可以恢复自动停靠。窄窗口会切换为图标布局，悬停可查看完整数值。

### 状态栏与详情

<p align="center">
  <img src="docs/assets/status-strip.png" width="900" alt="状态栏展示输出速度、Token、缓存命中、总耗时和上下文占用，点击 Token 展开用量明细">
</p>

<p align="center"><sub>v1.1.0 浅色状态栏与 Token 详情，使用示例数据。</sub></p>

## 数据与隐私

Magpie Lens 离线运行，在本机读取并计算统计，Codex 会话数据库以只读模式打开。数据来源包含用量日志、会话数据库、数据库指向的会话事件文件，以及显示布局设置。

看板底部会区分读取正常、等待数据、文件缺失和读取失败。缺失或不可读的数据源以警示色提示，悬停可查看各项状态、最近检查时间、用量记录数和最近会话数。诊断说明使用固定提示和计数。用量日志发生临时 I/O 错误时，状态栏会保留此前读到的速度统计。

### 默认路径

| 数据 | 默认位置 | 自定义方式 |
| --- | --- | --- |
| Magpie 用量日志 | `%USERPROFILE%\.config\magpie\usage.jsonl` | `XDG_CONFIG_HOME` 或 `--usage-log` |
| Codex 会话数据库 | `%USERPROFILE%\.codex` 下的 `thread_history_*.sqlite` 与 `state_*.sqlite` | `CODEX_HOME` 或 `CODEX_SQLITE_HOME` |
| Codex 布局设置 | `%USERPROFILE%\.codex\.codex-global-state.sqlite` | `CODEX_HOME` |
| 会话 Token 与上下文事件 | 会话数据库中 `rollout_path` 指向的 JSONL 文件 | 跟随数据库中的文件路径 |

设置 `XDG_CONFIG_HOME` 后，用量日志从该目录下的 `magpie\usage.jsonl` 读取。`CODEX_HOME` 指定 Codex 根目录，`CODEX_SQLITE_HOME` 可单独指定会话数据库目录。

用量日志位于其他位置时，可在 PowerShell 中指定文件路径。

```powershell
.\MagpieLens.exe --usage-log "D:\path\usage.jsonl"
```

<details>
<summary>统计指标的计算方式</summary>

| 指标 | 计算方式 |
| --- | --- |
| 输入 Token | `in + cache_read + cache_write` |
| 输出 Token | 日志中的 `out` 字段 |
| 缓存命中率 | `cache_read / 输入 Token` |
| 看板输出速度 | 合并有有效耗时的请求后计算 |
| 首 Token 延迟 | 使用中位数 |

</details>

趋势图的时间段、模型和会话筛选只作用于内存中的本机记录。时间段可与模型、会话筛选组合；切换 24 小时、7 日、30 日或全部范围会清除已选的图表时间段。

## 从源码构建

在 64 位 Windows 上，使用 Windows PowerShell 进入源码目录。

```powershell
git clone https://github.com/Kun999Liu/magpie-lens.git
cd magpie-lens
.\Build.ps1
```

构建产物为项目目录中的 `MagpieLens.exe`。构建脚本使用系统的 .NET Framework 4.x 编译器和 WPF 程序集。

执行项目自带的检查并重新构建程序。

```powershell
.\Build.ps1 -Test
```

## 已知限制

手动位置以相对 Codex 窗口的偏移保存。更换显示器布局或缩放比例后，状态栏会根据当前显示器工作区重新限制位置；需要时可使用“恢复状态栏自动位置”。

## 相近项目

Magpie Lens 的功能方向参考了 Codex Pulse 的本地会话选择、额度与用量面板，以及 Agent Speed 的轻量实时速度监控。Magpie Lens 保留 Windows 原生状态栏并加入本地历史趋势。

[Codex Pulse](https://github.com/hzh030430/codex-pulse) · [Agent Speed](https://github.com/zoefix/agent-speed) · [Claude Code Usage Monitor](https://github.com/CodeZeno/Claude-Code-Usage-Monitor)

## 许可证

本项目采用 MIT 许可证。[查看 LICENSE](LICENSE)
