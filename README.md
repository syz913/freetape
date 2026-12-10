<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape icon">
  <h1>FreeTape</h1>
  <p><strong>Choose the picture. Choose the sound. Press Record.</strong></p>
  <p>A minimal desktop screen recorder with region capture and per-app audio.</p>
  <p>English · <a href="README.zh-CN.md">简体中文</a> · <a href="#get-started">Get started</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-en-light.png" alt="FreeTape main window in English, light mode" width="395">
  <img src="docs/images/freetape-en-dark.png" alt="FreeTape main window in English, dark mode" width="395">
</p>

## A recorder you can set up at a glance

- **Capture the part you need.** Choose a display, a window, or a region you draw on screen.
- **Record a call through headphones.** Capture playback from one app or the whole output device. Turn your mic on separately and check both levels before recording.
- **Check a five-second sample.** Review the picture and sound, then use the same settings for the full recording.
- **Keep the controls in reach.** The main window hides while you record. A small, draggable control bar shows elapsed time and offers pause, resume, and stop. The tray and global shortcuts still work. If an audio source drops, the bar alerts you and video keeps recording.
- **Get a local MP4.** FreeTape remembers your settings and offers light, dark, and system appearance modes.

## Platform support

| Platform | Status |
| --- | --- |
| Windows 11 x64 | [Download the Windows release](https://github.com/syz913/freetape/releases/latest) |
| macOS 15+ (Apple Silicon) | [Recording preview for testing on a Mac](docs/macos.md). No public macOS release yet. |
| Linux | Shared Avalonia interface available to build. Recording backend pending. |

## Get started

On Windows 11, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and the [x64 Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist). Windows 11 N also needs the [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407). Run from the project directory:

```powershell
dotnet run --project src/FreeTape/FreeTape.csproj
```

1. Click **Record** or **Test 5 s**. The floating setup bar opens and a blue outline shows what will be captured. Open **Picture** to switch displays, windows, or regions; the outline follows your selection. In region mode you can start with the default or previous area, or click **Adjust region** to move the frame, resize its edges or corners, or draw a new one.
2. Click **System audio**, **Microphone**, or **Save to** to change those options. Browser audio is captured at the application level, so other tabs in that browser may be included.
3. Start recording. The main window hides and the floating controls stay on screen. The blue outline stays on screen but isn’t saved in the video. Screen and region capture use Desktop Duplication without a Windows yellow border; window capture may still show the Windows indicator. Drag the control bar by its left end and use **Stop** to save. MP4s go to the selected folder (by default `Videos\FreeTape`), with test clips in its `Trials` subfolder (`试录` when using Chinese).

The main window can still be resized or switched to full screen with `F11`. The back arrow on the setup bar returns to it.

FreeTape uses English by default. Switch to Simplified Chinese or follow the system language in **Settings**; the interface updates immediately. You can also change, clear, or restore the global shortcuts there.

| Action | Default global shortcut |
| --- | --- |
| Open recording setup | `Ctrl` + `Shift` + `F8` |
| Pause or resume | `Ctrl` + `Shift` + `F9` |
| Stop | `Ctrl` + `Shift` + `F10` |

<details>
<summary>Publish a build and explore the source</summary>

```powershell
dotnet publish src/FreeTape/FreeTape.csproj -c Release -r win-x64 --self-contained true -o artifacts/FreeTape-win-x64
```

Keep the files in the published folder together and launch `FreeTape.exe` from that folder.

| Project | Responsibility |
| --- | --- |
| [`FreeTape`](src/FreeTape) | Avalonia UI, settings, trial playback, and tray controls |
| [`FreeTape.Core`](src/FreeTape.Core) | Platform-independent capture contracts and models |
| [`FreeTape.Windows`](src/FreeTape.Windows) | Windows Graphics Capture, WASAPI, Media Foundation, and global shortcuts |

A new platform can implement [`ICaptureBackend`](src/FreeTape.Core/CaptureContracts.cs). Build the shared UI alone with `-p:EnableWindowsCapture=false`.

</details>
