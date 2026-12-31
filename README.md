# FRAME

FRAME is a Windows screen recorder with disk-backed Shadow Recording, manual recording, Advanced capture (screenshots and area recordings), a clip library and trimming. Save the last moments of your selected displays without starting a separate recording beforehand. [Download setup](https://github.com/valbergProd/Frame/releases/download/v2.0.1/FRAME-2.0.1-Setup.exe).

**Current release: 2.0.1.** Windows x64. [What's new](docs/release-notes/2.0.1.md).

![The FRAME window: Shadow Recording is active, the replay length slider is at 5 minutes](docs/images/frame-window.png)

## Features

- Shadow replay and manual recording with pause/resume.
- Primary-display default, remembered display choices and startup preferences.
- Desktop and microphone audio; hardware encoder selection when supported.
- Advanced capture: Smart screenshot, Entire desktop, Drag and capture still, Drag and capture video and Drag and copy text (OCR) (text from anything on the screen, read offline by Windows), each with its own global shortcut, running alongside Shadow Recording.
- Searchable Library with favorites, tags, previews and Recovery Center.
- Moment markers, trimming, highlights reels, privacy masks and size-limited exports.
- Independent mono and stereo controls, optional separate manual audio tracks and recording profiles.
- Five visual modes: Original GUI, Dark, Pink, Light and Emo.
- Update checks and user-initiated download/installation from this repository's Releases.

## Requirements and build

Use Windows x64 and the .NET 8 SDK to build. FRAME Setup downloads and installs verified FFmpeg recording tools automatically; internet access is required for the first installation. FFmpeg binaries are downloaded directly from their publisher and are not embedded in Setup or stored in this repository. Standalone developer builds still need FFmpeg 8.1+ with `gfxcapture` and a matching `ffprobe.exe`. A self-contained FRAME build includes the .NET runtime.

```powershell
.\Build.ps1
.\Publish.ps1 -SelfContained -OutputDirectory builds\my-new-build
.\builds\my-new-build\FRAME.exe
```

Always use a new output folder. Settings and diagnostic logs live in `%LOCALAPPDATA%\FRAME`; recordings use the folder chosen in the app. Closing FRAME exits; minimizing keeps it in the tray.

## Releases and updates

Installer releases are available on the [Releases page](https://github.com/valbergProd/Frame/releases). In the app, open **Settings > General > Check for updates**. Downloads and installation require your choice; recording must be stopped before installing.

[Update and release workflow](docs/UPDATES.md) explains how a reviewed code change becomes an installable update. A Git push alone never distributes a new executable.

## Project layout

- `src/Frame.Core`: settings, policies, replay rules and update validation.
- `src/Frame.App`: WPF application, Windows capture/audio integration and exports.
- `tests/Frame.Tests`: deterministic regression tests, run by `Build.ps1` and GitHub Actions.
- `assets`: application images and icons required by the build.
- `scripts` and `packaging`: installer, validation and release tooling.
- `docs`: architecture, design, acceptance checklist, known limitations, update notes and release notes.

See the [changelog](docs/CHANGELOG.md), the [acceptance checklist](docs/ACCEPTANCE.md) and the [known limitations](docs/LIMITATIONS.md). Tests run in isolated folders under `work`; never use a user's settings or recordings as fixtures. Desktop capture, hardware and installer acceptance still require local Windows testing.

Local handover notes, validation reports and development history, builds, installed test copies and generated recordings are not versioned.

## Feedback and bug reports

GitHub is the place for both. In FRAME, **Settings › Help and feedback** has **Report a problem** and **Send feedback**; they open a form on this repository's [Issues](https://github.com/valbergProd/Frame/issues) page with the FRAME and Windows versions filled in. Nothing is sent until you press Submit on GitHub.

- **Paste first, attach only if asked.** Use **Settings › Help and feedback › Copy report** and paste the text into the issue (user and computer names are removed; please read it first, because issues are public). A diagnostics ZIP (**Settings › Advanced settings › Export diagnostics**: logs and settings, never videos, screenshots or audio) is only attached when you are asked for it.
- After FRAME closed unexpectedly, the next start shows a small card with an optional **Upload crash report** button (it opens the crash report form with the redacted crash details filled in), **Copy report** (the same details as text) and **Close**.

## License

Copyright (c) 2026 valbergProd. All rights reserved. The source code is published for viewing only. You're welcome to download FRAME and use it for free for your own use, but not to copy, modify or redistribute the code or the program. Third-party components keep their own licenses; see [packaging/licenses](packaging/licenses). See [LICENSE](LICENSE).
