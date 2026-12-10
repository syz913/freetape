<div align="center">
  <img src="src/FreeTape/Assets/FreeTape.png" width="64" alt="FreeTape icon">
  <h1>FreeTape</h1>
  <p><strong>Choose the picture. Choose the sound. Press Record.</strong></p>
  <p>A minimal desktop screen recorder with region capture and per-app audio.</p>
  <p>English · <a href="README.zh-CN.md">简体中文</a> · <a href="#download-and-install">Download</a> · <a href="#make-your-first-recording">Get started</a></p>
</div>

<p align="center">
  <img src="docs/images/freetape-en-light.png" alt="FreeTape main window in English, light mode" width="395">
  <img src="docs/images/freetape-en-dark.png" alt="FreeTape main window in English, dark mode" width="395">
</p>

## A recorder you can set up at a glance

- **Capture the part you need.** Choose a display, a window, or a region you draw on screen.
- **Record a call through headphones.** Capture playback from one app or the whole output device. Turn your mic on separately and check both levels before recording.
- **Check a five-second sample.** Review the picture and sound, then use the same settings for the full recording.
- **Keep the controls in reach.** The main window hides while you record. A small, draggable control bar shows elapsed time and offers pause, resume, and stop. Use the floating controls, the tray on Windows, or the menu bar on macOS. Global shortcuts are available on Windows. If an audio source drops, the bar alerts you and video keeps recording.
- **Get a local MP4.** FreeTape remembers your settings and offers light, dark, and system appearance modes.

## Download and install

| Platform | Install | Portable |
| --- | --- | --- |
| Windows 11 x64 | [Setup EXE](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-win-x64-Setup.exe) | [ZIP](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-win-x64.zip) |
| macOS 15+ · Apple Silicon only | [DMG preview](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-osx-arm64-preview.dmg) | [ZIP preview](https://github.com/syz913/freetape/releases/download/v0.1.1-preview.1/FreeTape-osx-arm64-preview.zip) |

These downloads are from [v0.1.1 Preview 1](https://github.com/syz913/freetape/releases/tag/v0.1.1-preview.1). The [stable Windows release](https://github.com/syz913/freetape/releases/latest) is still available. Intel Mac and Linux recording builds are not available.

**Windows:** Run the Setup EXE, then open **FreeTape** from Start. For the ZIP, extract the whole archive and run `FreeTape.exe` from the extracted folder. Both include .NET; you do not need the SDK. Install the [x64 Visual C++ Redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist) if needed. Windows 11 N also needs the [Media Feature Pack](https://support.microsoft.com/windows/media-feature-pack-for-windows-n-8622b390-4ce6-43c9-9b42-549e5328e407). The Setup EXE is unsigned; SmartScreen may warn.

**macOS preview:** Open the DMG and drag **FreeTape.app** into **Applications**, or extract the ZIP and move the app there. In **System Settings → Privacy & Security → Screen & System Audio Recording**, allow FreeTape when prompted, then reopen it. Allow **Microphone** separately if you enable it. This preview is not Apple-notarized, so Gatekeeper may block it. The package passed native build and signature checks, but recording still needs end-to-end testing on a Mac. See the [macOS preview notes](docs/macos.md).

## Make your first recording

1. Click **Record** or **Test 5 s**, then open **Picture** in the floating setup bar. Choose a display, window, or region. **Adjust region** lets you move, resize, or redraw the crop. On Windows, a blue outline follows the selected source and stays out of the saved video. The macOS preview only shows the outline in the region editor.
2. Open **System audio** and choose **Off**, **All audio**, or **One app**. Pick your meeting app or browser if you only want its playback. Other tabs in the same browser may be included. Turn **Microphone** on separately to include your voice, and check both audio meters.
3. Start recording and use the floating bar to pause, resume, or stop. A five-second test ends automatically and offers playback. Use **Save to** to pick a folder; the default is `Videos\FreeTape` on Windows and `~/Movies/FreeTape` on macOS. Test clips go in `Trials` (`试录` when using Chinese).

FreeTape defaults to English. Open **Settings → Language** to switch to Simplified Chinese or follow your system language.

| Action | Default Windows global shortcut |
| --- | --- |
| Open recording setup | `Ctrl` + `Shift` + `F8` |
| Pause or resume | `Ctrl` + `Shift` + `F9` |
| Stop | `Ctrl` + `Shift` + `F10` |

<details>
<summary>Publish a build and explore the source</summary>

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [Inno Setup 6](https://jrsoftware.org/isinfo.php) to build the Windows installer and ZIP from source. Run this from the repository root with an empty output location for the two packages:

```powershell
.\scripts\package-windows.ps1
```

For an Apple Silicon build, follow the [macOS build and verification guide](docs/macos.md).

| Project | Responsibility |
| --- | --- |
| [`FreeTape`](src/FreeTape) | Avalonia UI, settings, trial playback, and tray controls |
| [`FreeTape.Core`](src/FreeTape.Core) | Platform-independent capture contracts and models |
| [`FreeTape.Windows`](src/FreeTape.Windows) | Desktop Duplication, Windows Graphics Capture, WASAPI, Media Foundation, and global shortcuts |
| [`FreeTape.MacOS`](src/FreeTape.MacOS) | ScreenCaptureKit, AVFoundation, and macOS app packaging |

A new platform can implement [`ICaptureBackend`](src/FreeTape.Core/CaptureContracts.cs). Build the shared UI alone with `-p:EnableWindowsCapture=false`.

</details>
