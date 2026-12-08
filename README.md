# TaskbarNote

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D6.svg)](#系统要求)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4.svg)](https://dotnet.microsoft.com/download/dotnet/8.0)
[![Size](https://img.shields.io/badge/exe-~200%20KB-brightgreen.svg)](#下载与安装)

> 把一行待办直接画在 Windows 11 任务栏的空白处——不是弹出窗口，也不是桌面挂件，而是任务栏本身的一部分。

![TaskbarNote 在任务栏左侧显示两行待办](docs/demo.png)

---

## 这个项目解决的问题

Windows 11 的任务栏又高又宽。左边一大片区域除了「开始」「搜索」「任务视图」几个图标以外，常年是空的。这块空间一占就是几十像素高、几百像素宽，白白浪费。

想在这块地方放点东西，常见做法都不太成立：

- **桌面便签 / 挂件类软件**：本质是桌面窗口。按一下 `Win+D`（显示桌面）就全部被压到底下，看不见了；被其它窗口盖住也看不见。
- **置顶窗口（TopMost）**：能一直显示，但会盖住其它程序，鼠标点不到下面的内容，实际很碍事。
- **改任务栏主题 / 换工具栏**：得动系统组件，风险高、升级就坏。

**TaskbarNote 不做窗口。** 它把自己的绘制区域变成一个挂在 `Shell_TrayWnd` 下的子窗口，直接画在任务栏的空白处。所以：

- `Win+D` **不会**让它消失——它压根不是桌面上的窗口；
- 全屏程序、虚拟桌面切换、窗口层级变化都不影响它；
- 它不抢焦点、不进 Alt+Tab、不占任务栏按钮，鼠标该点哪里点哪里；
- 任务栏自动隐藏时它也随任务栏一起隐藏，不会孤零零留在屏幕上。

一句话：**它占的是任务栏本来就浪费掉的那块空间，而不是在桌面上再开一块。**

## 与其它方案对比

| 方案 | 按 `Win+D` 后 | 是否遮挡其它窗口 | 常驻可见 | 侵入系统 |
|---|---|---|---|---|
| 桌面便签 / 挂件 | 被遮住 | 否 | ✗ | 低 |
| 置顶窗口 | 仍在，但压在最上层 | **是** | ✓ | 低 |
| 第三方任务栏美化 | 视实现 | 否 | ✓ | **高**（改系统组件） |
| **TaskbarNote** | **仍在** | 否 | ✓ | 低（仅子窗口 + 分层绘制） |

## 功能

- 单行 / 双行两种排版，自动切换；超宽自动省略号截断
- 双行时按「上空隙 = 行间空隙 = 下空隙」严格等分，视觉居中
- 字号、字体族、字重全部可调；两档渲染（灰度平滑 / 点阵硬边）
- 文字颜色可跟随系统深浅色主题，也可指定固定颜色
- 水平位置与宽度用滑块拖动，**拖动时任务栏上实时预览**
- 双击（或单击，可配）就地弹出编辑小窗，两行各一个输入框
- 托盘图标菜单、便签右键菜单、开机自启
- Explorer 崩溃/重启后自动重新挂载，主题切换即时生效
- 便携：不写注册表（除自启项）、不写用户目录，配置就在 exe 旁边

## 下载与安装

1. 从 [Releases](../../releases) 下载 `TaskbarNote.exe`（约 200 KB，需 .NET 8 桌面运行时）。
2. **新建一个空文件夹**（例如 `D:\Tools\TaskbarNote\`），把 exe 放进去，别直接丢桌面或下载目录。
3. 双击运行。

> **为什么一定要单独建文件夹？**
> 本程序是便携式的：配置会以 `config.json` 的形式生成在 **exe 同目录**，不写 `C:\Users\...`、不写注册表。如果 exe 随手放在桌面或下载目录，你的桌面/下载目录里就会多出 `config.json` 这个文件，容易和别的文件混淆，卸载时也容易漏删。
> 放进独立文件夹后，整个「程序」就是这个文件夹：拷走即迁移，删除即卸载。

想开机自启，右键便签 → 勾选「开机自启动」，或右键托盘图标操作。程序会写入
`HKCU\Software\Microsoft\Windows\CurrentVersion\Run\TaskbarNote`，值为 exe 的完整路径——**移动 exe 位置后需要重新勾一次**。

不需要 .NET 运行时的版本：用自包含方式发布即可（见下文「从源码构建」）。

## 使用

| 操作 | 结果 |
|---|---|
| 双击便签 | 打开编辑小窗（默认；可在设置里改成单击） |
| 编辑小窗内输入 | 第一行、第二行各一个输入框，**回车不换行也不提交** |
| `Esc` | 放弃本次修改 |
| 点击别处 / 小窗失焦 | 自动保存并关闭 |
| 右键便签 | 编辑便签 / 位置与外观设置 / 开机自启动 / 退出 |
| 右键托盘图标 | 同上菜单 |
| 悬停便签 | 若文本被省略，完整内容以提示气泡显示 |

两行都清空后，便签回到淡灰色占位提示「点击添加便签…」。

## 设置项

右键 →「位置与外观设置」，所有改动即时生效，点「取消」整体回退。

<img src="docs/settings.png" width="440" alt="位置与外观设置窗口">

| 分组 | 项目 | 说明 |
|---|---|---|
| 位置 | 横向起点 | 距任务栏左边缘的距离，滑块调节 |
| 位置 | 便签长度 | 滑块调节 |
| 字体 | 字体族 | 下拉选择，列出系统已装字体，也可手输 |
| 字体 | 单行字号 / 双行字号 | 8–32 px（em 像素，96 DPI 基准） |
| 字体 | 字重 | 100 / 300 / 400 / 500 / 600 / 700 |
| 字体 | 文字风格 | 平滑（灰度抗锯齿）/ 点阵硬边（单色） |
| 排版 | 垂直偏移 | −12 ~ +12 px，用于抵消不同显示器边框厚度造成的视觉偏差 |
| 颜色 | 跟随系统主题 / 自定义颜色 | 深浅色自动适配 |
| 行为 | 单击编辑 / 双击编辑、开机自启动 | |

### 关于「屏幕左 1/3」的限制

便签的**右边缘不会越过屏幕宽度的 1/3**。这是刻意加的硬约束：任务栏左侧通常被「开始」「搜索」「任务视图」占据，而中段是图标区，只有左边这段是真正长期空着的。放开限制只会让它挡住别人的按钮。起点可自由拖动，挤不下时优先收起点。

## 配置文件

位置：**exe 同目录的 `config.json`**（首次修改设置时生成；旧版放在 `%APPDATA%\TaskbarNote\` 的配置会自动迁移过来）。

一般不需要手改，出问题时可以对照：

| 字段 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `text` | string | `""` | 便签文本，最多两行，`\r\n` 分隔 |
| `offsetX` | int | 6 | 横向起点（逻辑像素） |
| `width` | int | 603 | 便签宽度（逻辑像素），受 1/3 约束 |
| `verticalOffset` | int | 3 | 文字垂直偏移（逻辑像素，正数向下） |
| `crispText` | bool | false | true = 点阵硬边，false = 灰度平滑 |
| `fontFamily` | string | `Microsoft YaHei UI` | 字体族名 |
| `fontSizeSingle` | int | 19 | 单行字号（em 像素） |
| `fontSizeTwo` | int | 14 | 双行字号（em 像素） |
| `fontWeight` | int | 500 | 字重 100–700 |
| `followSystemTheme` | bool | true | 是否跟随系统深浅色 |
| `customTextColor` | string | `#FFFFFF` | 不跟随主题时的文字颜色 |
| `clickToEdit` | bool | false | true = 单击编辑，false = 双击编辑 |

所有值为 DIP（96 DPI 逻辑像素），程序会按当前显示器 DPI 自动换算。

## 系统要求

- Windows 11 24H2 及以上（开发与验证环境为 build 26300；Windows 10 的任务栏子窗口结构不同，未做适配）
- .NET 8 桌面运行时（`Windows Desktop Runtime`）——除非使用自包含版本
- 主显示器任务栏；多显示器/竖排任务栏未做适配

## 已知限制

- 只挂在**主显示器的任务栏**上，副屏任务栏不显示。
- 任务栏设为「自动隐藏」时，便签随任务栏一起隐藏——这是预期行为。
- 单行/双行各只有一个字号，不做逐行差异化。
- 不支持富文本、提醒、闹钟、多便签；它就是一个「看得见的一行字」。
- 不改任务栏任何系统状态（不注入 Explorer、不 Hook、不替换组件），因此也不会与任务栏美化工具冲突——但也无法改变任务栏本身的样式。

## 从源码构建

需要 .NET 8 SDK。

```bash
git clone <repo-url>
cd TaskbarNote

# 直接编译运行
dotnet build -c Release
./bin/Release/net8.0-windows/TaskbarNote.exe

# 发布为单文件（依赖已安装的 .NET 8 桌面运行时，约 200 KB）
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist

# 发布为自包含单文件（无需安装运行时，约 70 MB）
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist-standalone
```

## 发布新版本

仓库自带 GitHub Actions（`.github/workflows/release.yml`）：打 tag 即自动编译并生成带 exe 附件的 Release。

```bash
git tag v1.0.0
git push origin v1.0.0
```

推送后 Actions 会在 `windows-latest` 上 `dotnet publish`，把 `TaskbarNote.exe` 挂到该 tag 的 Release 页，release notes 自动根据提交生成。无需本地打包、无需手动上传。

## 实现要点

想做类似效果的可以看这几处：

| 文件 | 作用 |
|---|---|
| `Native/TaskbarHelper.cs` | 找 `Shell_TrayWnd`、读任务栏客户区尺寸与主题、读写开机自启 |
| `UI/TaskbarNoteWindow.cs` | `WS_CHILD` + `WS_EX_LAYERED` 子窗口，`UpdateLayeredWindow` 32bpp 预乘 alpha 绘制 |
| `Native/GdiText.cs` | 用 GDI 把一行字画到位图取 alpha 掩码，再按文字颜色合成——绕开 GDI+ 在透明底上的彩色描边与小字号发虚 |
| `UI/MessageHost.cs` | 不可见顶层窗口接收 `TaskbarCreated` 广播（`HWND_MESSAGE` 收不到广播消息） |
| `AppController.cs` | 几何计算、预览、主题与 DPI 响应、Explorer 重启后重建窗口 |

几个踩过的坑，代码里都有注释：

- 跨进程子窗口会随父窗口一起销毁，Explorer 重启后**必须先 `DestroyHandle` 再重建**，只 `SetParent` 会留下僵尸句柄。
- `WS_EX_NOACTIVATE` 的窗口点击后本进程通常拿不到前台权限，`SetForegroundWindow` 会静默失败 → 需要 `AttachThreadInput` + `BringWindowToTop` + `SetFocus`，否则编辑框收不到键盘输入。
- 分层窗口上画字用 GDI+ `DrawString` 且开 ClearType 会产生彩色描边；用 `NONANTIALIASED_QUALITY`（GDI 常量值 **3**，不是 1）才是真正的单色点阵。

## 隐私

- **不联网**：源码里没有任何 socket / HTTP 调用，程序不会上传任何内容。
- **不采集**：无统计、无日志上报、无崩溃上报。
- **不写用户目录**：配置就在 exe 旁边；唯一会写入系统的地方是「开机自启」的注册表项（你主动勾选时才写）。
- **文本只在本地**：便签内容只存在 `config.json` 里，不上传、不加密（就是明文，介意的话别写敏感信息）。

## 参与开发

欢迎 Issue / PR。提交前请确认：

1. `dotnet build -c Release` 无警告；
2. 改动涉及原生窗口行为时，注明在哪个 Windows 版本、什么 DPI 缩放、任务栏什么位置下验证过；
3. 不要提交 `config.json`、`bin/`、`obj/`、`dist/`（`.gitignore` 已覆盖）。

## 许可证

[MIT](LICENSE) © 2026 MrGEFORCE
