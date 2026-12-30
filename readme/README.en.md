<p align="center">
  <img src="../docs/icon.png" alt="AI Usage Monitor Icon" width="96">
</p>

<h1 align="center">AI Usage Monitor</h1>

<p align="center">
  A lightweight Windows desktop floating bar and tray monitor for <b>Codex CLI (ChatGPT)</b>, <b>Antigravity CLI (Gemini &amp; Claude)</b>, <b>Claude Code</b>, and <b>CPU / RAM</b>.
</p>

<p align="center">
  <a href="../README.md">简体中文</a> · <b>English</b>
</p>

<p align="center">
  <a href="https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor/releases/latest">
    <img src="https://img.shields.io/github/v/release/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor?style=flat-square&color=0072B2" alt="Latest Release">
  </a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows11&logoColor=white" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 8">
  <a href="../LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-2EA44F?style=flat-square" alt="MIT License">
  </a>
</p>

<p align="center">
  <img src="../docs/compact-bar-grouped.png" alt="AI Usage Monitor Grouped Compact Bar">
</p>

## Highlights

- **Multi-Provider Local Quota Tracking**
  - **Codex CLI (ChatGPT) — Dual-Account & Manual Switching**: Queries local `codex app-server` for 5H / WK limits, live activity dot, and `account/read` email/plan detection; supports side-by-side **Account 1 & Account 2** display (live active + cached standby with automatic reset-time recharge projection) and standard `codex logout` + `codex login` switching from the right-click menu or **Settings → Accounts**.
  - **Antigravity CLI (`agy`) — Dual-Account & Targeted Chrome Switching**: Queries local `agy --log-file NUL usage --json` for **Gemini** and **Claude** 5H / WK quotas; supports side-by-side **Account 1 & Account 2** display (live active account + cached standby with automatic reset-time recharge projection and `● Live` / `○ Cached` hover badges); auto-detects local Chrome profiles and switches accounts cleanly via official `agy logout` + `agy login --no-browser` opened in the bound Chrome profile.
  - **Claude Code (optional)**: Off by default; when enabled, reads local credentials silently without forcing sign-in.
  - **System Metrics (optional)**: CPU & RAM gauges with zero polling overhead when disabled.
- **Two Layout Modes + Drag-to-Reorder**
  - **Two-Row Grouped**: Stacked pairs per provider expanding left-to-right.
  - **Single-Row Flat**: All enabled metrics laid out horizontally in a single ultra-slim strip.
  - Reorder groups or individual items anytime via drag-and-drop in **Settings → Display**.
- **Per-Provider Hover Cards**: Hover over any provider section to view a clean, themed dark/light card with exact reset timestamps and status.
- **Always-On-Top Keep-Alive**: Stays cleanly above the taskbar and desktop (`Win+D`) without triggering unnecessary repaints.
- **Resizable & Zoomable 5-Tab Settings**: Clean **General / Accounts / Display / Appearance / About** tabs with a dedicated **Accounts** page for Antigravity dual-account switching and CLI paths, smooth scroll/preview caching, free window resizing, 75%–150% UI zoom (`− / 100% / +`, `Ctrl + Wheel`, `Ctrl + +/-/0`), 28 palettes, transparent background, and one-click **Restore colorful** bar colors.

## Previews

<p align="center">
  <img src="../docs/compact-bar-flat.png" alt="Single-row flat mode">
</p>

<p align="center">
  <img src="../docs/hover-cards.png" alt="Per-provider hover cards" width="680">
</p>

## Download & Install

Grab the latest release from [GitHub Releases](https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor/releases/latest):

- **`AIUsageMonitor-v2.2.0-win-x64.zip`**: Self-contained single-file package (no .NET runtime required).
- **`AIUsageMonitor-v2.2.0-win-x64-portable.exe`**: Lightweight ~710 KB single-file executable (requires .NET 8 Desktop Runtime).

Or build from source on Windows 10/11 with [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0):

```powershell
git clone https://github.com/Yang-Jia-Lin/Codex-Antigrevity-usage-monitor.git
cd Codex-Antigrevity-usage-monitor
.\build.ps1
```

Settings are stored independently in `%LOCALAPPDATA%\AIUsageMonitor\settings.json`.

## Credits & License

- Built upon and extensively customized from [RHPLUSSEUNG/codex-usage-monitor](https://github.com/RHPLUSSEUNG/codex-usage-monitor). Special thanks to the original author!
- Maintainer: **jialin** ([@Yang-Jia-Lin](https://github.com/Yang-Jia-Lin))
- License: [MIT License](../LICENSE)
