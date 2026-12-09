<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape 图标">
  <h1>FreeTape</h1>
  <p><strong>选好画面，选好声音，开始录制。</strong></p>
  <p>一款极简的桌面录屏工具，支持区域框选和按应用录音。</p>
  <p><a href="README.md">English</a> · 简体中文 · <a href="#开始使用">开始使用</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-light.png" alt="FreeTape 浅色主界面" width="395">
  <img src="docs/images/freetape-dark.png" alt="FreeTape 深色主界面" width="395">
</p>

## 录制体验

- **只录你想要的画面。** 选整块显示器、一个窗口，或拖拽框选一块区域。
- **戴耳机也能录到对方。** 录全部系统声音，或只收录一个应用的播放声音。麦克风独立开启，两路电平始终可见。
- **录之前先听一遍。** 试录 5 秒，直接回放检查画面和两路声音。满意后沿用设置开始正式录制。
- **录制时安心切回工作。** 用托盘或全局快捷键暂停、继续和停止。音频来源中断时，FreeTape 会提示，画面继续录制。
- **录完就是 MP4。** 视频保存在本地。下次启动会恢复上次设置，外观可以跟随系统，也可以手动选浅色或深色。

## 平台支持

| 平台 | 当前状态 |
| --- | --- |
| Windows 11 x64 | 录制功能 |
| macOS | 纳入首发。Avalonia 界面已通过 Apple Silicon 交叉构建，屏幕和音频录制待实现。 |
| Linux | 已拆分可复用的 Avalonia 界面，尚无录制后端 |

## 开始使用

在 Windows 11 上安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) 和 [Visual C++ x64 运行库](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)。Windows 11 N 需要 [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407)。在项目目录运行：

```powershell
dotnet run --project src/FreeTape/FreeTape.csproj
```

1. 点击 **开始录制** 或 **试录 5 秒** 进入本次设置，选择 **屏幕 / 窗口 / 区域**。拖拽框选后，选区旁会出现直接开始录制或试录的按钮。
2. 选 **全部声音 / 指定应用 / 关闭**，按需打开麦克风。网页会议按浏览器应用采集，同一浏览器的其他标签页也可能被录入。
3. 开始后窗口会保留，底栏显示计时和停止按钮。正式录制保存在所选目录，默认为 `视频\FreeTape`；试录自动保存在其 `试录` 子文件夹，完成后可以打开视频或所在文件夹。

主窗口可拖动边缘调整大小。设置区可以上下滚动，底栏始终可见；按 `F11` 切换全屏。

| 操作 | 全局快捷键 |
| --- | --- |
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
