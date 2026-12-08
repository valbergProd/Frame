# FRAME quickstart

Current release: 1.3.0. See the [changelog](CHANGELOG.md) for current status.

1. Start `FRAME.exe`. A self-contained build includes the .NET runtime; a framework-dependent build requires the .NET 8 Windows Desktop Runtime, x64.
2. FRAME Setup prepares FFmpeg automatically (internet required on first install). For standalone developer builds only, install FFmpeg 8.1+ with `gfxcapture` and a matching `ffprobe.exe`; choose it in Settings if it is not detected.
3. Choose the capture folder and displays. Primary display is the default; deliberate secondary/multiple-display choices are remembered. Desktop audio defaults on, microphone is opt-in.
4. Choose replay length and start Shadow Recording. Save the last moments with the Capture button or your configured replay hotkey. Only buffered history can be saved. Save wanted clips before stopping Shadow.
5. Use manual recording for a selected interval, with pause/resume and Stop. Closing FRAME exits and finalizes work; minimizing keeps it in the tray.
6. Use Shadow library to open or trim saved clips. Settings > Hotkeys shows your actual saved shortcuts.
7. Use Advanced capture for screenshots, area recordings and text: Smart screenshot, Entire desktop, Drag and capture still, Drag and capture video and Drag and copy text (copies the text in the dragged area to the clipboard). Set their shortcuts on that page; a dragged video is saved with a right click inside the red frame or Enter, Esc discards it.
8. Settings > General provides **Check for updates**. Startup checks can be disabled. Downloads and installation require your choice; stop recording and close editors before installing.

Settings and logs live under `%LOCALAPPDATA%\FRAME`. The installer preserves these and your recordings when upgrading. A standalone build uses the same settings; avoid running two normal copies at once.

Download the installer from [GitHub Releases](https://github.com/valbergProd/Frame/releases/tag/v1.3.0). See [the release workflow](UPDATES.md) for publishing future updates. Physical-device and broader hardware acceptance remain separate from automated tests.
