# macOS recording preview

The initial backend targets **Apple Silicon (arm64) and macOS 15 Sequoia or later**, in line with the [.NET 10 supported OS list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md). The underlying ScreenCaptureKit content rectangle and point-to-pixel scale APIs date to macOS 14; the runtime support floor is higher. The app uses the same Avalonia UI as Windows. Intel builds, Mac App Store distribution, macOS global hotkeys, and the persistent blue capture outline are not in this preview. The region editor still shows the crop while selecting it. Use the floating controls or menu-bar item to pause, resume, or stop.

## Build and run on a Mac

Install the **arm64 .NET 10 SDK** and the Xcode command-line tools (with a macOS 15 or newer SDK). Run from the repo root:

```bash
bash scripts/package-macos.sh
```

```bash
open artifacts/FreeTape-osx-arm64/FreeTape.app
```

The script publishes the self-contained .NET app, compiles the arm64 Objective-C capture bridge against the Apple SDK, sets the bundle identifier and microphone usage description, and ad hoc signs the app for local development. Move any existing output bundle aside before running it again. A managed `dotnet build` or cross-publish for `osx-arm64` on Windows does **not** build the capture library or produce a recording-ready `.app`.

The **Build macOS preview** GitHub Actions workflow can also compile and package the app on an arm64 macOS runner. The workflow produces a drag-to-Applications DMG and a ZIP containing the same ad hoc signed app. Neither is notarized, and a successful workflow does not verify screen or audio recording.

For distribution outside the App Store, set `FREETAPE_CODESIGN_IDENTITY` to your Developer ID Application identity when packaging. The script enables hardened runtime for that build and signs the native libraries before the app. The app carries .NET JIT and microphone entitlements. **Notarize the finished bundle and staple the ticket** before distributing it. Keep the bundle identifier/signing identity stable for macOS privacy permissions; changing the build's identity can require granting them again. No distribution or notarization is done by this script.

## Permissions and behavior

- The signed `FreeTape.app` asks for **Screen Recording** / **Screen & System Audio Recording** (the system setting name depends on macOS). In System Settings → Privacy & Security, allow FreeTape and relaunch it if the OS asks you to. Screen permission is also needed for window enumeration and for video without audio. FreeTape does not record to a file on launch.
- **Microphone** permission is requested only when the mic is enabled. The microphone is opened independently through AVFoundation, using the selected device or the system default. Metering uses live input, so while a source is enabled the OS may show a capture indicator before recording; microphone monitoring itself is never played back.
- Display and region capture exclude FreeTape's own windows. Window recording selects a single window independently of the system-audio selection. ScreenCaptureKit filters audio by application, not by window, browser tab, or physical output device. Some background apps, protected media, or audio delegated to a helper process may not be available. FreeTape does not widen capture to all apps if the selected app isn't shareable.
- MP4 is written locally as H.264, with one mixed AAC track if audio is selected. The default folder is `~/Movies/FreeTape`. The five-second trial uses the same encoder and capture settings. The result dialog can open the saved clip in the system player. Larger frames are scaled to fit 4096 × 2304.

## Validation still required on Apple Silicon

Managed builds verify the Avalonia/C# integration only. Before calling macOS recording supported, compile and sign the native bundle on macOS, then check both the minimum supported macOS release and a current release:

1. Launch from Finder; deny screen permission, then grant it and relaunch. Verify denial messages, recovery, and mic permission requested only when enabled.
2. Record a Retina display and an external display at a different scale, including one to the left of/above the main display. Draw an off-center crop and compare MP4 edges and dimensions with the selection.
3. Record a moving window while another window overlaps it; try a window resize, close, minimize, and display unplug. Check that a stopped stream is reported and any finalized MP4 can be recovered.
4. Play distinctive sounds from two apps. With per-app playback selected, verify only the selected app is heard while recording a different app's window; compare with all-playback mode. Verify mic-only and playback-plus-mic, levels, synchronization, and unplugging a USB/Bluetooth mic.
5. Record and trial a static screen; verify five-second duration and playback in QuickTime. Pause for several seconds and resume; confirm that the pause is absent from the file, including audio. Verify that the menu-bar controls can stop a recording with the main window hidden.
6. Verify a Developer ID signed/notarized build on another Mac before distributing it. Run Windows recording smoke tests separately to check changes to shared initialization and trial UI.

## API references

- Apple: [ScreenCaptureKit capture sample](https://developer.apple.com/documentation/screencapturekit/capturing-screen-content-in-macos), [content scale](https://developer.apple.com/documentation/screencapturekit/sccontentfilter/pointpixelscale), [stream capture clock](https://developer.apple.com/documentation/screencapturekit/scstream/synchronizationclock), [AVCaptureSession clock](https://developer.apple.com/documentation/avfoundation/avcapturesession/synchronizationclock)
- Nonstrict: [retiming the final frame for a static screen](https://nonstrict.eu/blog/2023/recording-to-disk-with-screencapturekit/)
