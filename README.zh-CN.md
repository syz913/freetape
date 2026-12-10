<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape 图标">
  <h1>FreeTape</h1>
  <p><strong>选好画面，选好声音，开始录制。</strong></p>
  <p>一款极简的桌面录屏工具，支持区域框选和按应用录音。</p>
  <p><a href="README.md">English</a> · 简体中文 · <a href="#下载与安装">下载</a> · <a href="#开始使用">开始使用</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-zh-cn-light.png" alt="FreeTape 简体中文浅色主界面" width="395">
  <img src="docs/images/freetape-zh-cn-dark.png" alt="FreeTape 简体中文深色主界面" width="395">
</p>

## 录制体验

- **只录你想要的画面。** 选整块显示器、一个窗口，或拖拽框选一块区域。
- **戴耳机也能录到对方。** 录全部系统声音，或只收录一个应用的播放声音。麦克风独立开启，录制前可以检查两路电平。
- **录之前先听一遍。** 试录 5 秒，直接回放检查画面和两路声音。满意后沿用设置开始正式录制。
- **不必回主窗口操作。** 录制时只留可拖动的浮动控制条，能看计时、暂停、继续和停止。也可以通过 Windows 托盘、全局快捷键或 macOS 菜单栏控制。音频中断时，控制条会提示，画面继续录制。
- **录完就是 MP4。** 视频保存在本地。下次启动会恢复上次设置，外观可以跟随系统，也可以手动选浅色或深色。

## 下载与安装

| 平台 | 安装包 | ZIP 包 |
| --- | --- | --- |
| Windows 11 x64 | [EXE 安装包](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-win-x64-Setup.exe) | [免安装 ZIP](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-win-x64.zip) |
| macOS 15+（仅 Apple Silicon） | [DMG 预览版](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-osx-arm64-preview.dmg) | [ZIP 预览版](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-osx-arm64-preview.zip) |

上表是 [v0.1.1 Preview 1](https://github.com/syz913/freetape/releases/tag/v0.1.1-preview.1) 的下载。[Windows 正式版](https://github.com/syz913/freetape/releases/latest)仍可使用。暂不提供 Intel Mac 或 Linux 录制包。

**Windows：** 双击 EXE 安装，再从开始菜单打开 **FreeTape**。如果下载 ZIP，请完整解压，再运行文件夹里的 `FreeTape.exe`。两个包都自带 .NET，不用安装 SDK。按需安装 [Visual C++ x64 运行库](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)，Windows 11 N 还需要 [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407)。安装包未签名，SmartScreen 可能提示。

**macOS 预览版：** 打开 DMG，把 **FreeTape.app** 拖入**应用程序**；也可以解压 ZIP 后手动移入。首次使用时，按系统提示在**系统设置 → 隐私与安全性 → 屏幕与系统音频录制**允许 FreeTape，再重新打开。开启麦克风时需单独授权。此版尚未通过 Apple 公证，Gatekeeper 可能阻止打开；原生构建和签名校验已通过，但录制还需 Mac 实测。详见 [macOS 预览版说明](docs/macos.md)。

## 开始使用

1. 点 **开始录制** 或 **试录 5 秒**，在浮动设置栏的 **画面** 中选择屏幕、窗口或区域。点 **调整选区** 可以拖框内移动、拖边线或边角调整大小，也可以重画。Windows 蓝框会随所选画面变化，不会录进视频；macOS 预览版只在选区编辑时显示边框。
2. 在 **系统声** 中选关闭、全部声音或指定应用。开会时可只选会议软件或浏览器；同一浏览器里的其他标签页也可能被录进去。想录自己的声音就单独打开 **麦克风**，并检查两路电平。
3. 开始后用浮动控制条暂停、继续或停止。试录会在 5 秒后自动保存，可回放检查。可在 **保存到** 更换目录；默认是 Windows 的 `视频\FreeTape` 或 macOS 的 `~/Movies/FreeTape`。试录保存在 `Trials`（中文界面下为 `试录`）子文件夹。

首次启动默认英文。在 **Settings → Language** 中可切换到简体中文或跟随系统。

| 操作 | Windows 默认全局快捷键 |
| --- | --- |
| 打开录制设置 | `Ctrl` + `Shift` + `F8` |
| 暂停或继续 | `Ctrl` + `Shift` + `F9` |
| 停止录制 | `Ctrl` + `Shift` + `F10` |

<details>
<summary>构建发布包与项目结构</summary>

从源码打包 Windows 安装包和 ZIP 时，需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Inno Setup 6](https://jrsoftware.org/isinfo.php)。确认 `artifacts` 下没有同名安装包和 ZIP 后，在仓库根目录运行：

```powershell
.\scripts\package-windows.ps1
```

Apple Silicon 构建请参照 [macOS 构建与验证指南](docs/macos.md)。

| 项目 | 作用 |
| --- | --- |
| [`FreeTape`](src/FreeTape) | Avalonia 界面、设置、试录回放和托盘 |
| [`FreeTape.Core`](src/FreeTape.Core) | 平台无关的录制接口和数据模型 |
| [`FreeTape.Windows`](src/FreeTape.Windows) | Desktop Duplication、Windows Graphics Capture、WASAPI、Media Foundation 和全局快捷键 |
| [`FreeTape.MacOS`](src/FreeTape.MacOS) | ScreenCaptureKit、AVFoundation 和 macOS 应用打包 |

新增平台可实现 [`ICaptureBackend`](src/FreeTape.Core/CaptureContracts.cs)。仅构建跨平台界面时可传入 `-p:EnableWindowsCapture=false`。

</details>
