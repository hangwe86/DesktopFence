# DesktopFence · 多屏桌面分区整理工具

![Version](https://img.shields.io/badge/version-v1.0.0-blue)
![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-lightgrey)
![.NET](https://img.shields.io/badge/.NET-8.0-purple)
![License](https://img.shields.io/badge/license-MIT-green)

一个专注于**多显示器场景**的 Windows 桌面整理工具。把桌面图标收进可自由摆放的半透明分区里，支持跨屏拖动、各屏独立布局、位置记忆——让多屏办公桌保持整洁，同时兼顾单屏用户。

## 界面预览

![近全透明分区演示](docs/screenshots/feature-transparent.png)

> 分区底板约 94% 透明，壁纸始终清晰可见；鼠标移入时只有最上方标题栏淡入显现，可拖动、新建、删除，移开后自动隐去。

## 为什么做这个

市面上的桌面整理工具（360、腾讯桌面助手、Fences 等）大多按单屏设计，多屏下分区归属混乱、重开后位置丢失是常见痛点。DesktopFence 把"多屏"当成一等公民：

- 每块屏幕有**独立的分区布局**，互不干扰；
- 分区可以**跨屏拖动**，松手后自动归入目标屏；
- 大幅拖出屏幕外会**自动拉回**可见区域；
- 重启后各回各屏，**精确保留位置**，不再互相重合。

## 功能特性

- **多屏原生支持**：按显示器设备名（`\\.\DISPLAYx`）识别归属，支持不同 DPI 的屏幕。
- **位置记忆**：分区位置、尺寸、归属屏持久化到 JSON，重启不重合。
- **近全透明**：底板约 94% 透明，壁纸清晰可见；鼠标移入时仅最上方标题栏淡入显现。
- **拖放归类**：把桌面图标拖进分区即完成归类，移出即回到桌面。
- **桌面项操作**：双击打开，右键菜单支持打开 / 重命名 / 查看属性 / 删除到回收站。
- **分区管理**：新建、重命名、删除分区，均可从标题栏或右键菜单操作。
- **自动刷新**：监听桌面目录变化，新增/删除文件自动同步到分区。
- **托盘常驻**：系统托盘图标，右键菜单可显示/隐藏全部分区或退出；热键 `Ctrl + Shift + D` 一键显隐。
- **开机自启**：可选，通过启动文件夹快捷方式实现，不写注册表。
- **本地数据**：布局保存在 `%LOCALAPPDATA%\DesktopFence\layout.json`，不联网、不上传。

## 快速开始

### 方式一：绿色版（推荐，无需安装）

1. 从 [Releases](../../releases/latest) 下载最新的 `DesktopFence-v1.0.0.zip` 并解压；
2. 双击文件夹里的 **「启动程序.bat」** 即可运行，不需要安装 .NET 或任何依赖；
3. 首次打开会扫描桌面并创建一个默认分区，之后按需新建分区、拖动归类即可。

> 注意：请先解压再运行，不要直接在 zip 里双击 bat。

### 方式二：源码编译

需要 **.NET 8 SDK**（含 Windows Desktop 工作负载）：

```bash
dotnet build -c Release
```

编译产物在 `bin/Release/net8.0-windows/`，双击 `DesktopFence.exe` 运行（需本机已装 .NET 8 桌面运行时）。

## 使用说明

| 操作 | 效果 |
|------|------|
| 拖动标题栏 | 移动分区（可跨屏） |
| 拖动分区右下角 | 调整分区大小 |
| 鼠标移入分区 | 标题栏淡入，显示名称、新建/删除按钮 |
| 把桌面图标拖进分区 | 归类到该分区 |
| 把分区内图标拖出到桌面 | 移出分区 |
| 双击图标 | 打开文件/文件夹 |
| 右键图标 | 打开 / 重命名 / 属性 / 删除到回收站 |
| 右键标题栏 | 新建 / 重命名 / 删除分区 |
| `Ctrl + Shift + D` | 显示/隐藏所有分区 |
| 托盘图标右键 | 显示/隐藏、开机自启、退出 |

## 技术栈

- C# / WPF / .NET 8（`net8.0-windows`）
- `IShellItemImageFactory` 获取系统文件图标并缓存
- Win32 P/Invoke：窗口置底、热键注册、窗口位置、回收站删除等
- 多屏 DPI 感知（Per-Monitor DPI V2）
- `FileSystemWatcher` 监听桌面变化（300ms 防抖）
- JSON 布局持久化

## 项目结构

```
DesktopFence/
├── Models/                 # 数据模型（桌面项、布局）
├── Services/               # 扫描、图标、显示器、存储、托盘、自启等
│   └── Interop/            # Win32 / COM 互操作封装
├── App.xaml(.cs)           # 应用入口
├── FenceManager.cs         # 多分区管理器
├── FenceWindow.xaml(.cs)   # 分区窗口
├── RenameWindow.xaml(.cs)  # 重命名对话框
├── app.manifest            # DPI 感知声明
└── run.bat                 # 本机开发启动脚本
```

## 许可证

[MIT](LICENSE) — 可自由使用、修改、分发，欢迎提 Issue 和 Pull Request。
