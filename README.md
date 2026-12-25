# CmdDock

**CmdDock is a Windows terminal emulator for Command Prompt and PowerShell, with native ConPTY, multiple tabs, nested split panes, terminal search, command history and directory bookmarks.**

**项目介绍 / Project website:** [简体中文](https://suboy1219.github.io/suboy/tools/cmd-dock/) · [English](https://suboy1219.github.io/suboy/en/tools/cmd-dock/)


Windows 上的增强版命令提示符：原生 ConPTY、多标签、任意分屏，加上搜索、命令历史和目录书签。

**简体中文** | [English](README.en.md)

## 下载

前往 [GitHub Releases](https://github.com/suboy1219/cmd-dock/releases/latest) 下载 Windows x64 版本：

- `CmdDock-v1.1.3-win-x64.exe`：自带运行时，下载后直接运行。
- `CmdDock-v1.1.3-win-x64-framework-dependent.exe`：精简版，需要安装 .NET 10 Desktop Runtime。
- `SHA256SUMS.txt`：发布文件的 SHA-256 校验值，可用 `Get-FileHash` 核对。

<p align="center">
  <img src="docs/images/hero-dark.png" width="440" alt="CmdDock 暗色主题" />
  <img src="docs/images/hero-light.png" width="440" alt="CmdDock 亮色主题" />
</p>

<p align="center"><sub>暗色 / 亮色主题。截图使用独立演示环境，已隐去用户名、IP 和真实目录。</sub></p>

---

## 这是什么

PowerCmd 的思路很简单：别在任务栏里堆一排 cmd 窗口，把要用的终端都收进一个窗口。
CmdDock 按这个思路做了一版 Windows 原生实现：底层直接使用 ConPTY，不是包一层假终端，
所以 `vim`、`telnet`、进度条、彩色输出、中文和宽字符都能正常工作。

每个标签页、每个分屏都是独立的 shell 进程，可以同时开 cmd、Windows PowerShell 和
PowerShell 7，互不干扰。

## 功能

- **多标签**：`cmd` / Windows PowerShell / PowerShell 7（系统里存在时才显示）
- **任意分屏**：左右、上下分屏，分屏内还能继续分；分隔条可拖动调整比例
- **原生终端**：ConPTY + VT100/xterm 解析，支持 256 色、真彩色、备用屏、括号粘贴、DSR/DA
- **中文友好**：UTF-8 管道、CJK 宽字符占两格，界面全中文
- **搜索**：`Ctrl+F` 实时高亮，显示 `当前/总数`，`Enter` 跳下一个
- **命令历史**：`Ctrl+H` 查看本次会话执行过的命令，双击插回终端
- **目录书签**：`Ctrl+Shift+B` 保存常用目录，双击直接 `cd` 过去
- **右键菜单**：复制、粘贴、全选；“常用命令”子菜单可在设置或“编辑常用命令…”中增删、排序和修改，
  命令默认插入提示符，也可设为直接执行（如 `cls`）；也能新建标签、分屏、查找、打开书签和设置、重启终端
- **输出留档**：`Ctrl+Shift+S` 手动保存；开启后关闭标签也会自动写 transcript
- **外观**：暗色 / 亮色两套主题，标题栏 `☀` / `☾` 一键切换；另有高对比模式，可调字体、字号、窗口透明度和回滚行数
- **托盘**：启动后常驻系统通知区，最小化时隐藏任务栏按钮；单击 / 双击托盘图标恢复，右键可显示、最小化到托盘或退出
- **开机启动**：在设置中开启“开机自动启动（当前用户）”，登录 Windows 后自动打开；取消勾选即可关闭，无需管理员权限
- **资源管理器右键菜单**：在设置中一键添加、修复或移除当前用户的“在此目录下创建cmd”；显示注册状态，操作立即生效，无需管理员权限
- **帮助与更新**：标题栏“帮助”菜单提供使用说明、问题反馈、GitHub 项目主页、手动检查更新和版本信息；默认启动时在后台检查 GitHub 正式发布版，发现新版后显示“前往下载”提示，可在设置中关闭自动检查。离线或检测失败不会打断启动，更新需前往发布页下载
- **资源管理器集成**：在设置中一键添加或移除“在此目录下创建cmd”右键菜单，可查看注册状态、重新添加以更新程序路径，无需管理员权限
- **顺手的小交互**：选中即复制（可选）、`Ctrl+滚轮` 缩放、`F11` 全屏

## 效果图

<p align="center">
  <img src="docs/images/context-menu.png" width="440" alt="右键菜单与常用命令" />
  <img src="docs/images/search.png" width="440" alt="终端内搜索与高亮" />
</p>

左：右键菜单和“常用命令”子菜单。命令可在“编辑常用命令…”中修改，默认插入提示符，`cls` 直接清屏。
右：`Ctrl+F` 搜索，当前命中用橙色高亮，右上角显示 `2/2`。

<p align="center">
  <img src="docs/images/settings.png" width="320" alt="设置窗口" />
</p>

设置窗口：主题、字体、透明度、默认终端、回滚行数、复制行为，以及资源管理器右键菜单注册。

<p align="center">
  <img src="docs/images/settings-context-menu.png" width="320" alt="资源管理器右键菜单设置" />
</p>

右键菜单设置：显示当前注册状态；可重新添加或移除“在此目录下创建cmd”。移动 EXE 后点“重新添加右键菜单”即可修复路径。

## 快捷键

| 操作 | 快捷键 |
| --- | --- |
| 新建标签（默认终端） | `Ctrl+T` |
| 新建 PowerShell 标签 | `Ctrl+Shift+T` |
| 关闭当前分屏 | `Ctrl+W` |
| 关闭当前标签 | `Ctrl+Shift+W` |
| 左右分屏 | `Ctrl+Shift+D` |
| 上下分屏 | `Ctrl+Shift+E` |
| 切换标签 | `Ctrl+Tab` / `Ctrl+Shift+Tab` |
| 跳到第 1–9 个标签 | `Ctrl+1` … `Ctrl+9` |
| 搜索 | `Ctrl+F` |
| 下一个 / 上一个匹配 | `Enter` / `Shift+Enter` |
| 命令历史 | `Ctrl+H` |
| 目录书签 | `Ctrl+Shift+B` |
| 保存当前输出 | `Ctrl+Shift+S` |
| 设置 | `Ctrl+,` |
| 放大 / 缩小 / 重置字体 | `Ctrl+=` / `Ctrl+-` / `Ctrl+0` |
| 全屏 | `F11` |
| 复制 / 粘贴 | `Ctrl+C`（有选区）/ `Ctrl+V` |
| 快捷粘贴 | `Shift+Insert` |
| 关闭标签（鼠标） | 中键点击标签 |

终端里没有选区时，`Ctrl+C` 照常发送中断信号；有选区时优先复制。
鼠标右键会打开操作菜单，可复制 / 粘贴、使用“常用命令”（子菜单底部有“编辑常用命令…”入口，也可在设置中编辑），也可以新建标签页、分屏、查找和打开设置。

## 构建与运行

需要 Windows 10 1809 及以上（ConPTY）和 .NET 10 SDK。

```powershell
dotnet build src\CmdDock.csproj -c Debug
dotnet run --project src\CmdDock.csproj
```

发布单文件：

```powershell
.\publish.ps1                  # 依赖 .NET 10 Desktop Runtime
.\publish.ps1 -SelfContained   # 自带运行时，体积更大
```

输出在 `dist\CmdDock.exe`。

## 资源管理器右键菜单

打开设置（`Ctrl+,`），找到“资源管理器右键菜单”，点击“添加到右键菜单”。
之后在文件夹空白处、文件夹图标或磁盘上右键，会多出一项“在此目录下创建cmd”，
它会在该目录启动一个新的 CmdDock 窗口。按钮操作立即生效，无需再点击“保存”。

设置中会显示菜单注册状态；可点击“移除右键菜单”卸载。
请先将 EXE 放到固定位置；移动程序后，点击“重新添加右键菜单”更新路径。

也可以使用脚本安装：

```powershell
.\shell\install-context-menu.ps1
```

菜单安装到当前用户（`HKCU`），不需要管理员权限。默认使用 `dist\CmdDock.exe`，
也可以用 `-AppPath` 指向其它位置的 CmdDock：

```powershell
.\shell\install-context-menu.ps1 -AppPath "D:\Tools\CmdDock\CmdDock.exe"
```

卸载：

```powershell
.\shell\uninstall-context-menu.ps1
```

Windows 11 的右键菜单如果默认只显示新版菜单，请在“显示更多选项”里查看。

## 测试

```powershell
dotnet run --project tests\SelfTest\SelfTest.csproj
```

自测覆盖终端缓冲区、ANSI 解析、宽字符、滚动区、备用屏、搜索，以及真实 ConPTY
一次性命令和交互会话、开机启动项读写、常用命令配置兼容性、更新检测的版本比较、异常响应和取消，
以及资源管理器右键菜单添加、修复和移除，共 95 项。

## 配置与日志

```
%APPDATA%\CmdDock\settings.json
%APPDATA%\CmdDock\logs\*.txt
```

`settings.json` 里保存主题、字体、透明度、回滚行数、默认终端、shell 配置和书签。
可以直接编辑 JSON 增加自定义 shell（例如 Git Bash、WSL），字段包括 `id`、`name`、
`commandLine`、`workingDirectory`、`badge`。删掉该文件即可恢复默认配置。

## 已知限制

- 仅支持 Windows；ConPTY 是 Windows 10 1809 之后的能力
- 标签页暂不支持拖拽排序
- 中文输入依赖系统输入法上屏，终端不内联绘制候选窗
- CmdDock 是终端宿主，不提供命令补全或语法高亮；需要补全可以配 `clink` 或 PowerShell

## 目录结构

```
src/
  Terminal/     终端缓冲区、ANSI 解析、ConPTY 会话
  Interop/      ConPTY P/Invoke
  Controls/     终端自绘控件、分屏树
  Services/     配置与日志
tests/SelfTest/ 自测
shell/          资源管理器右键菜单安装脚本
docs/images/    README 配图
publish.ps1     单文件发布脚本
```

## 关于截图

本文截图来自独立的演示工作区和演示配置，只包含 `C:\Demo\project` 等示例路径，
不含真实用户名、IP 地址、主机名或私人文件；设置截图使用默认配置，不含账号或私人路径。
