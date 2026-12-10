<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape 图标">
  <h1>FreeTape</h1>
  <p><strong>选好画面，选好声音，开始录制。</strong></p>
  <p>一款极简的桌面录屏工具，支持区域框选和按应用录音。</p>
  <p><a href="README.md">English</a> · 简体中文 · <a href="#开始使用">开始使用</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-zh-cn-light.png" alt="FreeTape 简体中文浅色主界面" width="395">
  <img src="docs/images/freetape-zh-cn-dark.png" alt="FreeTape 简体中文深色主界面" width="395">
</p>

## 录制体验

- **只录你想要的画面。** 选整块显示器、一个窗口，或拖拽框选一块区域。
- **戴耳机也能录到对方。** 录全部系统声音，或只收录一个应用的播放声音。麦克风独立开启，录制前可以检查两路电平。
- **录之前先听一遍。** 试录 5 秒，直接回放检查画面和两路声音。满意后沿用设置开始正式录制。
- **不必回主窗口操作。** 录制时只留可拖动的浮动控制条，能看计时、暂停、继续和停止。托盘和全局快捷键仍可用。音频中断时，控制条会提示，画面继续录制。
- **录完就是 MP4。** 视频保存在本地。下次启动会恢复上次设置，外观可以跟随系统，也可以手动选浅色或深色。

## 平台支持

| 平台 | 当前状态 |
| --- | --- |
| Windows 11 x64 | [下载 Windows 正式版](https://github.com/syz913/freetape/releases/latest) |
| macOS 15+（Apple Silicon） | [录制预览版构建与验证说明](docs/macos.md)。尚无公开发布包。 |
| Linux | 已拆分可复用的 Avalonia 界面，尚无录制后端 |

## 开始使用

在 Windows 11 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)。Windows 11 N 需要 [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407)。在项目目录运行：

```powershell
dotnet run --project src/FreeTape/FreeTape.csproj
```

1. 点击 **开始录制** 或 **试录 5 秒**，浮动设置栏和蓝色范围框会一起出现。点 **画面** 切换屏幕、窗口或区域，蓝框会随选择更新。区域模式可直接使用默认或上次的选区，也可点 **调整选区**，拖框内移动、拖边线或边角调整大小，或重新拉框。
2. 点 **系统声**、**麦克风** 或 **保存到** 展开对应选项。网页会议按浏览器应用采集，同一浏览器的其他标签页也可能被录入。
3. 开始后主窗口收起，浮动控制条继续显示计时和操作按钮。蓝框会保留，但不会录进视频。屏幕和区域录制不显示 Windows 黄框；录制单个窗口时，Windows 仍可能显示系统提示。拖动控制条左侧可以挪位置。停止后保存 MP4，默认目录是 `视频\FreeTape`，试录保存在其中的 `试录` 子文件夹。

主窗口仍可调整大小，按 `F11` 切换全屏。设置栏左侧的返回箭头可回到主窗口。

首次使用默认显示英文。在 **Settings → Language** 选择 **简体中文** 或跟随系统，界面会立即切换。也可以自定义、清除或恢复全局快捷键。

| 操作 | 默认全局快捷键 |
| --- | --- |
| 打开录制设置 | `Ctrl` + `Shift` + `F8` |
| 暂停或继续 | `Ctrl` + `Shift` + `F9` |
| 停止录制 | `Ctrl` + `Shift` + `F10` |

<details>
<summary>构建发布包与项目结构</summary>

```powershell
dotnet publish src/FreeTape/FreeTape.csproj -c Release -r win-x64 --self-contained true -o artifacts/FreeTape-win-x64
```

将发布目录内的文件放在一起，从中打开 `FreeTape.exe`。

| 项目 | 作用 |
| --- | --- |
| [`FreeTape`](src/FreeTape) | Avalonia 界面、设置、试录回放和托盘 |
| [`FreeTape.Core`](src/FreeTape.Core) | 平台无关的录制接口和数据模型 |
| [`FreeTape.Windows`](src/FreeTape.Windows) | Windows Graphics Capture、WASAPI、Media Foundation 和全局快捷键 |

新增平台可实现 [`ICaptureBackend`](src/FreeTape.Core/CaptureContracts.cs)。仅构建跨平台界面时可传入 `-p:EnableWindowsCapture=false`。

</details>
