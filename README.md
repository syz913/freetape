<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape icon">
  <h1>FreeTape</h1>
  <p><strong>Choose the picture. Choose the sound. Press Record.</strong></p>
  <p>A minimal desktop screen recorder with region capture and per-app audio.</p>
  <p>English · <a href="README.zh-CN.md">简体中文</a> · <a href="#get-started">Get started</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-light.png" alt="FreeTape main window in light mode" width="395">
  <img src="docs/images/freetape-dark.png" alt="FreeTape main window in dark mode" width="395">
</p>

## A recorder you can set up at a glance

- **Capture the part you need.** Choose a display, a window, or a region you draw on screen.
- **Record a call through headphones.** Capture playback from one app or the whole output device. Turn your mic on separately and check both levels before recording.
- **Check a five-second sample.** Review the picture and sound, then use the same settings for the full recording.
- **Stay in your meeting.** Pause, resume, or stop from the system tray or with global shortcuts. FreeTape alerts you when an audio source drops and keeps capturing the screen.
- **Get a local MP4.** FreeTape remembers your settings and offers light, dark, and system appearance modes.

## Platform support

| Platform | Status |
| --- | --- |
| Windows 11 x64 | Recording backend available |
| macOS | Planned for the first release. The Avalonia UI cross-builds for Apple Silicon. Screen and audio recording are pending. |
| Linux | Shared Avalonia interface available to build. Recording backend pending. |

## Get started

On Windows 11, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and the [x64 Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist). Windows 11 N also needs the [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407). Run from the project directory:

```powershell
dotnet run --project src/FreeTape/FreeTape.csproj
```

1. Click **Record** or **Test 5 seconds** to review the settings for this capture. Pick a display, window, or region. After drawing a region, use the buttons beside it to record or test immediately.
2. Pick all playback audio, one app, or no playback audio. Enable the mic if needed. Browser audio is captured at the application level, so other tabs in that browser may be included.
3. The bottom bar stays visible with the timer and recording controls. Your MP4 appears in the selected folder, which defaults to `Videos\FreeTape`. Test clips are automatically saved in its `试录` subfolder; the result shows the path and lets you open the clip or folder.

Resize the main window to fit your screen, scroll the settings while the bottom bar stays in place, or press `F11` to toggle full screen.

| Action | Global shortcut |
| --- | --- |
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
