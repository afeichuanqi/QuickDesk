# QuickDesk

QuickDesk 是一款支持高分屏的 Windows 桌面快捷启动器，适配高分辨率和高缩放比例的显示环境。通过分组和标签整理常用程序、文件、文件夹、网址及系统功能，并使用快捷键或搜索快速打开。

**高分屏支持**：采用 PerMonitorV2 DPI 感知，适应 Windows 显示缩放，也适合连接不同缩放比例的多台显示器使用。

## 界面预览

**主界面**

![QuickDesk 主界面](docs/images/main.png)

**常规设置**

![QuickDesk 常规设置](docs/images/settings-general.png)

**界面设置**

![QuickDesk 界面设置](docs/images/settings-appearance.png)

## 功能

- **高分屏适配**：支持 Windows 高 DPI 显示和多显示器缩放。
- 使用分组和标签整理条目，支持拖放添加文件及调整顺序。
- 搜索条目名称、路径、分组和标签，支持中文拼音及首字母；可选接入 Everything 搜索。
- 为条目设置快捷键、图标、启动参数和起始目录；支持以管理员身份运行适用的本地程序。
- 自定义主题、图标大小、网格或列表视图，以及窗口、托盘和开机启动行为。
- 支持边缘停靠、快捷键管理、数据备份与恢复，以及相对路径和绝对路径转换。

## 环境要求

- Windows x64。
- 从源码构建需要 .NET 10 SDK；项目使用 WPF。

## 快速开始

在 Windows 上克隆仓库，在项目根目录执行：

```powershell
dotnet restore QuickDesk.slnx
dotnet run --project QuickDesk/QuickDesk.csproj
```

启动后，可在窗口空白处右键新建分组、标签和条目，也可以将文件或文件夹拖入当前标签页。右键条目可进行编辑、移动或删除。

默认快捷键：

| 操作 | 快捷键 |
| --- | --- |
| 显示或隐藏主界面 | `Ctrl + Shift + S` |
| 打开搜索 | `Ctrl + Alt + F` |
| 在主界面中搜索 | `Ctrl + F` |
| 关闭搜索或隐藏窗口 | `Esc` |

全局快捷键可在主菜单的“快捷键管理”中修改。如果快捷键已被其他程序占用，请更换组合键。

## 发布单文件版本

项目提供 Windows x64 自包含发布配置：

```powershell
dotnet publish QuickDesk/QuickDesk.csproj -p:PublishProfile=WinX64SingleFile
```

输出位于 `artifacts/QuickDesk-single-win-x64/`。该配置包含运行所需的 .NET 运行时。

## 数据和备份

默认数据保存在 `%LOCALAPPDATA%\QuickDesk\desk.db`。可在窗口空白处右键选择“备份数据”或“恢复备份”；JSON 备份默认保存在 `%LOCALAPPDATA%\QuickDesk\Backups\`。删除启动器中的条目不会删除磁盘上的原文件。

## Everything 搜索

如需附加 Everything 搜索结果，请在设置中启用该选项，将 Everything 命令行组件 `es.exe` 放在 QuickDesk 程序目录，并确保 Everything 正在运行且已启用 IPC。本地条目搜索无需 Everything。

## 开发和测试

```powershell
dotnet build QuickDesk.slnx
dotnet run --project QuickDesk.Tests/QuickDesk.Tests.csproj
```

测试工程是可执行程序，包含数据和界面检查；运行界面检查需要可用的 Windows 桌面环境。

## 许可证

本项目采用 [MIT + NO CLAUDE License (MITNC-1.0)](LICENSE)。具体授权范围及限制请参阅许可证全文。
