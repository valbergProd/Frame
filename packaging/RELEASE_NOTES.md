# FRAME 1.2.0

Quick capture comes to FRAME: screenshots and area recordings with one click or a shortcut, alongside Shadow Recording. Your settings, hotkeys and recordings are kept.

## What's new

### New
- **Advanced capture** page with Quick capture: **Smart screenshot** (the frame under the pointer), **Entire desktop**, **Drag and capture still** and **Drag and capture video**.
- Each Quick capture action has its own global shortcut (set on the Advanced capture page; Print Screen can be used on its own). They also work while FRAME is in the tray and are in the tray menu.
- Screenshots are saved as PNG, copied to the clipboard and opened in the Windows Snipping Tool.
- **Drag and capture video** records a dragged rectangle with the sound you hear, also while Shadow Recording runs, with its own folder and video settings. Right-click inside the red frame or press Enter to save; Esc discards it. A progress bar shows the saving and then offers to open the video.
- **Report a problem**, **Send feedback** and **Copy report** in Settings › Help and feedback, and an optional **Upload crash report** after an unexpected exit. They open a prefilled form on GitHub; nothing is sent until you press Submit there.

### Improved
- The Library is now called **Shadow library**.
- The replay disk budget is now an optional limit (off by default). Replay duration is set on the Capture page.
- The Settings entry is a slowly turning gear icon; Help and feedback is the last section of Settings.
- Tooltips stay while the pointer is on the control.
- The obsidian stone moves more smoothly and fades its light in and out.

### Fixed
- A checkbox only reacts over its own text, not over the empty space beside it.
- The obsidian stone no longer looks smaller when it lights up.

Shadow Recording, manual recording, audio and export behaviour are unchanged.

## Download and install

Download **FRAME-1.2.0-Setup.exe** below and run it. Setup installs FRAME for your Windows account and automatically downloads and verifies FFmpeg recording tools. Internet access is required the first time; there is no separate FFmpeg installation to perform afterward.

## Upgrading

Quit FRAME before running Setup. Your settings, hotkeys and saved recordings are preserved. Installations with in-app updates can find this release under Settings > General > Check for updates.

## Requirements and notes

Windows 10 version 2004 or later, or Windows 11, x64. The .NET runtime is included. The installer is currently unsigned, so Windows SmartScreen may show a warning. Validation was performed on an NVIDIA Windows PC; broader hardware and clean-machine testing remain ongoing.

No telemetry or automatic recording uploads. Report issues at https://github.com/valbergProd/Frame/issues.
