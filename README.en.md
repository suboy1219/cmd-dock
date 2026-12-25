# CmdDock

**Project website:** [English](https://suboy1219.github.io/suboy/en/tools/cmd-dock/) · [简体中文](https://suboy1219.github.io/suboy/tools/cmd-dock/)

A PowerCmd-style terminal host for Windows, built natively with WPF and ConPTY:
tabs, nested split panes, search, command history and directory bookmarks.

[简体中文](README.md) | **English**

## Download

Download the Windows x64 builds from [GitHub Releases](https://github.com/suboy1219/cmd-dock/releases/latest):

- `CmdDock-v1.1.3-win-x64.exe`: bundles the runtime; download and run directly.
- `CmdDock-v1.1.3-win-x64-framework-dependent.exe`: smaller build; requires the .NET 10 Desktop Runtime.
- `SHA256SUMS.txt`: SHA-256 checksums for the release files; verify with `Get-FileHash`.

<p align="center">
  <img src="docs/images/hero-dark.png" width="440" alt="CmdDock dark theme" />
  <img src="docs/images/hero-light.png" width="440" alt="CmdDock light theme" />
</p>

<p align="center"><sub>Dark and light themes. Screenshots use a demo workspace with no personal paths or network details.</sub></p>

---

## What is CmdDock?

PowerCmd made a simple promise: stop stacking a row of cmd windows on the taskbar
and keep the terminals you need inside one window. CmdDock is a native Windows take
on that idea. It hosts shells through ConPTY instead of wrapping a fake terminal, so
`vim`, `telnet`, progress bars, colored output, CJK text and wide characters work as
expected.

Every tab and every split pane runs its own shell process. You can mix cmd, Windows
PowerShell and PowerShell 7 in the same window without interference.

## Features

- **Tabs**: cmd, Windows PowerShell and PowerShell 7 (when installed)
- **Nested splits**: split left/right or top/bottom, then split again; drag the divider to resize
- **Native terminal**: ConPTY plus a VT100/xterm parser, with 256-color, true color, alternate screen,
  bracketed paste and DSR/DA support
- **CJK friendly**: UTF-8 pipes and two-cell wide characters; the UI is currently in Simplified Chinese
- **Search**: `Ctrl+F` highlights matches live and shows `current/total`; `Enter` jumps to the next match
- **Command history**: `Ctrl+H` lists commands from the current session; double-click to insert one
- **Directory bookmarks**: `Ctrl+Shift+B` saves frequently used folders; double-click to `cd` into one
- **Right-click menu**: copy, paste, select all; the Common Commands submenu is editable in Settings
  or via “编辑常用命令…” (add, remove, reorder and modify commands), inserts commands at the prompt
  by default or runs them immediately when enabled (such as `cls`), and opens a new tab, splits panes,
  search, history, bookmarks, settings or restarts the terminal
- **Transcripts**: `Ctrl+Shift+S` saves the current output; enable auto-save to write a transcript on tab close
- **Themes**: dark and light themes with a one-click title-bar toggle, plus a high-contrast mode;
  font, size, window opacity and scrollback are configurable
- **Tray**: the app icon stays in the notification area while CmdDock is running; minimizing hides
  the taskbar button. Single-click or double-click to restore; right-click to show, minimize to tray or exit
- **Small conveniences**: optional copy-on-select, `Ctrl+wheel` zoom and `F11` full screen
- **Start with Windows**: enable the current-user startup option in Settings to open CmdDock at sign-in;
  uncheck it to disable. Administrator privileges are not required
- **Explorer context menu**: add, repair or remove the current-user “Create cmd here” menu from Settings.
  Registration status is shown, changes take effect immediately, and no administrator rights are required
- **Help and updates**: the title-bar Help menu opens documentation, issue reporting, the GitHub project page,
  a manual update check and version information. Startup checks for stable GitHub releases run in the background by default;
  newer versions show a download banner. Disable automatic checks in Settings. Offline checks do not
  interrupt startup; download updates from the release page

## Screenshots

<p align="center">
  <img src="docs/images/context-menu.png" width="440" alt="Right-click menu and common commands" />
  <img src="docs/images/search.png" width="440" alt="Incremental terminal search" />
</p>

Left: the right-click menu and its Common Commands submenu. Commands can be edited under
“编辑常用命令…”, are inserted at the prompt by default, and `cls` clears the screen immediately.
Right: `Ctrl+F` search with the active match highlighted in orange and `2/2` shown
in the search box.

<p align="center">
  <img src="docs/images/settings.png" width="320" alt="Settings window" />
</p>

Settings: theme, font, opacity, default shell, scrollback, copy behavior and Explorer context-menu registration.

<p align="center">
  <img src="docs/images/settings-context-menu.png" width="320" alt="Explorer context menu settings" />
</p>

Explorer context-menu settings: shows the current registration state and lets you add or remove “Create cmd here”. After moving the EXE, click “重新添加右键菜单” (add again) to repair the registered path.

## Keyboard shortcuts

| Action | Shortcut |
| --- | --- |
| New tab (default shell) | `Ctrl+T` |
| New PowerShell tab | `Ctrl+Shift+T` |
| Close current pane | `Ctrl+W` |
| Close current tab | `Ctrl+Shift+W` |
| Split left/right | `Ctrl+Shift+D` |
| Split top/bottom | `Ctrl+Shift+E` |
| Cycle tabs | `Ctrl+Tab` / `Ctrl+Shift+Tab` |
| Jump to tab 1–9 | `Ctrl+1` … `Ctrl+9` |
| Search | `Ctrl+F` |
| Next / previous match | `Enter` / `Shift+Enter` |
| Command history | `Ctrl+H` |
| Directory bookmarks | `Ctrl+Shift+B` |
| Save current output | `Ctrl+Shift+S` |
| Settings | `Ctrl+,` |
| Increase / decrease / reset font | `Ctrl+=` / `Ctrl+-` / `Ctrl+0` |
| Full screen | `F11` |
| Copy / paste | `Ctrl+C` (with selection) / `Ctrl+V` |
| Quick paste | `Shift+Insert` |
| Close tab (mouse) | Middle-click the tab |

With no selection, `Ctrl+C` sends an interrupt as usual; with a selection it copies
first. Right-click opens the action menu for copy/paste, common commands, new tabs,
splits, search and settings. Common commands can be edited from Settings or the
“编辑常用命令…” entry at the bottom of the submenu.

## Build and run

Requires Windows 10 1809 or later (for ConPTY) and the .NET 10 SDK.

```powershell
dotnet build src\CmdDock.csproj -c Debug
dotnet run --project src\CmdDock.csproj
```

Single-file publish:

```powershell
.\publish.ps1                  # requires the .NET 10 Desktop Runtime
.\publish.ps1 -SelfContained   # bundles the runtime; larger output
```

The output is `dist\CmdDock.exe`.

## Explorer context menu

Open Settings (`Ctrl+,`), find “资源管理器右键菜单” (Explorer context menu), and click
“添加到右键菜单” (Add to context menu). Then right-click a folder, a folder background
or a drive and choose “在此目录下创建cmd” (“Create cmd here”). CmdDock opens a new window
in that directory. Adding and removing take effect immediately without clicking Save.

Settings shows the registration status and provides a removal button. Keep the EXE in
a fixed location; after moving it, use the add-again button to update the registered path.

Alternatively, install with the script:

```powershell
.\shell\install-context-menu.ps1
```

The menu is registered for the current user (`HKCU`) and needs no administrator
rights. It points at `dist\CmdDock.exe` by default; use `-AppPath` for another location:

```powershell
.\shell\install-context-menu.ps1 -AppPath "D:\Tools\CmdDock\CmdDock.exe"
```

Uninstall:

```powershell
.\shell\uninstall-context-menu.ps1
```

On Windows 11, if only the new context menu is shown, look under “Show more options”.

## Tests

```powershell
dotnet run --project tests\SelfTest\SelfTest.csproj
```

The self-test covers the terminal buffer, ANSI parsing, wide characters, scroll regions,
the alternate screen, search, real ConPTY one-shot and interactive sessions, Windows
startup registration, common command settings compatibility, update checks (version
ordering, error responses and cancellation), and Explorer context menu installation, repair,
and removal: 95 checks.

## Configuration and logs

```
%APPDATA%\CmdDock\settings.json
%APPDATA%\CmdDock\logs\*.txt
```

`settings.json` stores the theme, font, opacity, scrollback, default shell, shell profiles
and bookmarks. You can edit the JSON to add custom shells such as Git Bash or WSL; the
fields are `id`, `name`, `commandLine`, `workingDirectory` and `badge`. Delete the file
to restore the defaults.

## Known limitations

- Windows only; ConPTY requires Windows 10 1809 or later
- Tabs cannot be reordered by dragging yet
- Chinese input relies on the system IME; the terminal does not draw an inline candidate window
- CmdDock is a terminal host, not a completion engine or syntax highlighter; pair it with
  `clink` or PowerShell if you need completion

## Project layout

```
src/
  Terminal/     terminal buffer, ANSI parser, ConPTY session
  Interop/      ConPTY P/Invoke
  Controls/     custom terminal control, split-pane tree
  Services/     settings and logs
tests/SelfTest/ self-tests
shell/          Explorer context-menu installer
docs/images/    README screenshots
publish.ps1     single-file publish script
```

## Screenshot privacy

The terminal screenshots were produced from an isolated demo workspace and demo configuration.
They contain only sample paths such as `C:\Demo\project`; no real user name, IP address,
host name or private files are shown. The Settings screenshots use default settings and
contain no account or personal path data.
