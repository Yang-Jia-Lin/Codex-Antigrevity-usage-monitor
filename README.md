<p align="center">
  <img src="docs/icon.png" alt="AI Usage Monitor Icon" width="96">
</p>

<h1 align="center">AI Usage Monitor</h1>

<p align="center">
  轻量级 Windows 多平台 AI 额度与系统资源桌面悬浮监控条，支持 <b>Codex CLI (ChatGPT)</b>、<b>Antigravity CLI (Gemini &amp; Claude)</b>、<b>Claude Code</b> 及 <b>CPU / RAM</b>。
</p>

<p align="center">
  <b>简体中文</b> · <a href="readme/README.en.md">English</a>
</p>

<p align="center">
  <a href="https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor/releases/latest">
    <img src="https://img.shields.io/github/v/release/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor?style=flat-square&color=0072B2" alt="Latest Release">
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 8">
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-2EA44F?style=flat-square" alt="MIT License">
  </a>
</p>

<p align="center">
  <img src="docs/compact-bar-grouped.png" alt="AI Usage Monitor 双行分组模式">
</p>

---

## 核心特性

- **多平台本地额度监控**
  - **Codex CLI (ChatGPT)（支持双账号同屏 & 手动切号）**：通过本地 `codex app-server` 获取 5 小时（5H）与每周（WK）额度、`account/read` 自动识别邮箱与订阅类型（如 `Plus`）及活动状态圆点；支持 **账号 1 / 账号 2** 并列显示（活跃号实时刷新、备用号基于本地缓存到点自动回血推演，`● 实时` / `○ 缓存` 清晰标识），并支持右键或设置页一键调用标准 `codex logout` + `codex login` 切换账号。
  - **Antigravity CLI (`agy`)（支持双账号同屏 & 定向 Chrome 切号）**：通过本地 `agy --log-file NUL usage --json` 实时获取 **Gemini** 与 **Claude** 双系列 5H / WK 额度；支持同时配置 **账号 1 / 账号 2** 并列显示（当前登录号实时刷新，备用号基于本地缓存与重置倒计时自动推演回血，悬浮卡片清晰标出 `● 实时` / `○ 缓存`）；支持自动扫描本机 Chrome 配置文件，右键菜单或设置页一键调用官方 `agy logout` + `agy login --no-browser` 并定向拉起对应 Chrome 账号窗口完成丝滑切号。
  - **Claude Code（可选）**：开启后仅读取本地凭据查询额度，未安装可保持关闭，零弹窗打扰。
  - **系统资源（可选）**：支持显示 **CPU** 与 **RAM** 占用率，关闭时零后台采样开销。
- **双模式布局与拖拽排序**
  - **双行分组（两两一列）**：默认以供应商为单位两两叠放向右排列，清晰紧凑。
  - **单行展开（逐个排开）**：全部启用项按单项横向排开，适合极细任务栏贴边。
  - 两种模式均支持在设置页中**按住拖拽实时调整从左到右的显示顺序**。
- **按供应商独立悬浮详情卡片**
  - 鼠标悬停在哪个图标/区域上，仅弹出对应平台的精致深/浅色圆角卡片，展示完整 5H / WK 剩余比例、具体重置时间及 Codex 运行状态，告别杂乱长文本提示。
- **置顶常驻与防消失**
  - 内置轻量级无重绘置顶守护机制，点击桌面（`Win+D`）或关闭窗口后依旧稳定显示在任务栏/桌面之上。
- **现代化可缩放设置界面（5 模块）**
  - 精简重构为 **常规 / 账号 / 显示 / 外观 / 关于** 五个标签页，独立「账号」页集中管理 Antigravity 双账号状态、Chrome 配置绑定、一键切号与 CLI 路径，滚动与预览全面缓存优化更流畅。
  - 支持窗口自由拖拽缩放、最大化，并内置 **75%–150% 界面内容放大缩小**（左下角 `− / 100% / +` 按钮、`Ctrl + 滚轮`、`Ctrl + +/-/0`）。
  - 28 套配色主题、系统/深色/浅色切换、透明背景与独立进度条取色，并提供「**恢复彩色**」按钮一键还原默认多色配色。

---

## 界面预览

### 悬浮条：双行分组 vs 单行展开

<p align="center">
  <img src="docs/compact-bar-grouped.png" alt="双行分组模式"><br>
  <sub>双行分组（两两一列，内置重置倒计时直接替代 5H/WK 标签）</sub>
</p>

<p align="center">
  <img src="docs/compact-bar-flat.png" alt="单行展开模式"><br>
  <sub>单行展开（逐个横向排开）</sub>
</p>

### 分供应商悬浮详情卡片

<p align="center">
  <img src="docs/hover-cards.png" alt="分供应商悬浮卡片" width="680">
</p>

### 设置界面：显示排序与外观定制

<table>
  <tr>
    <td width="50%">
      <img src="docs/settings-display.png" alt="显示与拖拽排序设置">
      <p align="center"><sub>显示数据源开关、布局切换与拖拽排序</sub></p>
    </td>
    <td width="50%">
      <img src="docs/settings-appearance.png" alt="外观与彩色配色设置">
      <p align="center"><sub>外观样式、透明背景、一键恢复彩色配色与 75%-150% 缩放</sub></p>
    </td>
  </tr>
</table>

---

## 快速安装

### 方式一：直接下载 Release（推荐）

前往 [GitHub Releases](https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor/releases/latest) 下载：

- **`AIUsageMonitor-v2.2.0-win-x64.zip`**：独立完整版（自带 .NET 8 运行时，解压双击 `AIUsageMonitor.exe` 即可运行）。
- **`AIUsageMonitor-v2.2.0-win-x64-portable.exe`**：极简轻量版（~710 KB，适用于已安装 .NET 8 Desktop Runtime 的电脑）。

### 方式二：从源码构建

环境要求：
- Windows 10 / 11（64 位）
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- 按需安装并登录对应 CLI（如 `codex login` / `agy`）

```powershell
git clone https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor.git
cd Codex-Antigrevity-usage-monitor

# 构建独立单文件版本（输出在 bin\Release\net8.0-windows\win-x64\publish\AIUsageMonitor.exe）
.\build.ps1

# 或构建轻量版（依赖系统已安装的 .NET 8 Desktop Runtime）
.\build.ps1 -FrameworkDependent
```

也可直接运行 `install.cmd` 完成自动构建、安装至 `%LOCALAPPDATA%\Programs\AIUsageMonitor` 并创建开始菜单快捷方式。

---

## 使用说明

- **拖拽悬浮条**：按住悬浮条任意位置即可自由拖动摆放，位置自动保存。
- **右键悬浮条**：快速执行 `刷新`、`重置时间` 开关、`设置`、`隐藏`。
- **系统托盘图标**：左键查看各平台汇总状态，双击打开设置，右键管理显示或退出。
- **配置文件路径**：`%LOCALAPPDATA%\AIUsageMonitor\settings.json`（与原版 Codex Usage Monitor 数据目录完全隔离，可共存）。

---

## 致谢与协议

- 本项目基于开源项目 [RHPLUSSEUNG/codex-usage-monitor](https://github.com/RHPLUSSEUNG/codex-usage-monitor) 进行深度重构与功能扩展，特此致谢原作者！
- 维护者：**jialin**（[@Yang-Jia-Lin](https://github.com/Yang-Jia-Lin)）
- 开源协议：[MIT License](LICENSE)
