# FRAME quickstart

See the [changelog](CHANGELOG.md) for version details.

1. Start `FRAME.exe`. A self-contained build includes the .NET runtime; a framework-dependent build requires the .NET 8 Windows Desktop Runtime, x64.
2. FRAME Setup prepares FFmpeg automatically (internet required on first install). For standalone developer builds only, install FFmpeg 8.1+ with `gfxcapture` and a matching `ffprobe.exe`; choose it in Settings if it is not detected.
3. Choose the capture folder and displays. Primary display is the default; deliberate secondary/multiple-display choices are remembered. Desktop audio defaults on, microphone is opt-in.
4. Choose replay length and start Shadow Recording. Save the last moments with the Capture button or your configured replay hotkey. Only buffered history can be saved. Save wanted clips before stopping Shadow.
5. Use manual recording for a selected interval, with pause/resume and Stop. Closing FRAME exits and finalizes work; minimizing keeps it in the tray.
6. Use Library to open or trim saved clips. Settings > Hotkeys shows your actual saved shortcuts.
7. Use Advanced capture for screenshots, area recordings and text: Smart screenshot, Entire desktop, Drag and capture still, Drag and capture video and Drag and copy text (copies the text in the dragged area to the clipboard). Set their shortcuts on that page; a dragged video is saved with a right click inside the red frame or Enter, Esc discards it.
8. Settings > General provides **Check for updates**. Startup checks can be disabled. Downloads and installation require your choice; stop recording and close editors before installing.

Settings and logs live under `%LOCALAPPDATA%\FRAME`. The installer preserves these and your recordings when upgrading. A standalone build uses the same settings; avoid running two normal copies at once.

Download the installer from [GitHub Releases](https://github.com/valbergProd/Frame/releases/tag/v1.3.0). See [the release workflow](UPDATES.md) for publishing future updates. Physical-device and broader hardware acceptance remain separate from automated tests.

## Capture feedback in 1.4.0

- **Recording check** (Ctrl+Shift+H in FRAME) shows the selected displays, encoder and estimated remaining manual recording time. The estimate allows for temporary and output files. Actual available time varies with bitrate, simultaneous recordings and other disk use.
- Stop active captures before testing. Choose **Check levels** to monitor enabled audio inputs for five seconds. **Record 5 seconds** captures the selected displays and enabled audio. Play each sample locally, then close the dialog to remove it. An interrupted session may leave files in the Samples data folder.
- The save button shows available replay time. Shortening the target normally retains the longer history until Shadow stops. Use **Release extra history** in Recording check to reclaim older unpinned segments.
- **Last capture** (Ctrl+Shift+L in FRAME) shows up to ten saves from this session, including per-display results. Open a file, trim a video or show it in Explorer. The tray can open the last capture directly. To assign a global shortcut, use **Settings > Hotkeys > Open last capture**. No global key is assigned by default.

## Library and Recovery Center

**Library** includes captures, recognized game folders and Trimmed Clips. Check **Include Advanced** for the other capture folders. OCR text is excluded. Use **Refresh** after external file changes. Hover over a thumbnail for silent playback. Search filenames, tags and game names. **Filters** includes source, game, date, duration and tag. Duration indexing runs while the library is open. Unreadable files can remain unknown.

Star a capture or use **•••** to rename or tag it. Select multiple rows for batch actions. Changing filters removes hidden selections. **Storage** shows space by source and clears generated preview files. Favorites, tags and moments are local to this installation. Rename inside FRAME to keep them.

Open **Recovery Center** from Library or Settings. Select a display and review available times. Times use the original session clock. The default includes recorded intervals where available. Gaps are skipped. If no trustworthy intervals remain, raw mode requires an explicit choice. Raw parts can contain pauses, earlier activity or private information. Unindexed parts appear separately. Preview starts muted and creates a temporary copy. Allow extra free space. **Save recovered copy** publishes a verified MP4 in the capture folder. Check it before cleanup. Cleanup covers all source parts in that entry, including footage outside the saved range. It requires confirmation.

## Moments and highlights

- During manual recording, select **Mark moment**. A global shortcut is optional under Settings > Hotkeys. Paused time is excluded.
- Open **Trim > Highlights**. Gold ticks mark moments. Set before and after times and choose **Suggest clips** to rebuild the list. Overlaps merge. Select a clip to adjust the start and end, then use **Update** or **Add clip**. You can also mark the playhead.
- Choose **Save reel** or **Save separate clips**. Outputs go to Trimmed Clips. Source files are unchanged.
- Under Settings, **Save before + after** adds 5, 10, 15 or 30 seconds to a Shadow save. Default is off. Keep Shadow running until completion. Storage limits can shorten the available past. Stopping Shadow or another action blocking export can prevent the save.

## Mono and stereo in 2.0.1

If your voice plays in one ear, open **Settings > Recording**. Choose **Mono** for **Microphone channels**, keep **Desktop channels** on **Stereo**, then choose **Apply**. For one-sided game or desktop audio, set Desktop channels to Mono instead. Applying new audio settings while Shadow runs restarts the buffer. Save wanted history first.

Use **Recording check** to test levels and play a short local sample. If only one side is detected in stereo, the meter suggests Mono. The test describes the signal during that short interval. It cannot diagnose a hardware issue.

Mono averages the left and right channels. A signal present on only one side can therefore sound quieter. A stereo mix keeps game direction while centering a mono microphone. If every enabled source is mono, the recording uses one channel. Separate desktop and microphone tracks follow their own settings. Recording profiles remember both choices. Existing files are unchanged.

**Advanced capture > Video settings > Desktop channels** applies independently to the next area recording. Mute audio still takes priority.

## Editing and audio in 2.0.0

- In Settings > Recording, enable **Separate audio** and apply. Enable both desktop and microphone on Capture and turn Shadow off before starting a manual recording. The file includes the default mix plus desktop and microphone tracks. Starting Shadow requires finishing this recording first. Advanced and shared Shadow sessions keep their normal mix.
- Trim shows the first audio track as a waveform. Use **Highlights > Audio, size and privacy** to adjust track volume. Set desktop or mic to 0 to mute it. Mix applies to every clip. A Highlights export contains one stereo mix. Keep the original to re-edit the source tracks.
- Select several videos in Library and choose **Combine**. Order the clips with Up and Down. The first clip sets frame rate and canvas. Other videos fit with black bars. Silent footage receives silence when joined to audio.
- **Max MB per file** uses decimal MB. A positive limit enables bitrate targeting with up to two smaller retries. No oversized output is published. Reduce the resolution for a small target.
- A privacy mask is one stationary black rectangle in output percentages across every clip. Preview the selected frame, then check the entire export before sharing. The mask does not follow movement or alter audio.
- **Recording profiles** save the displayed quality, encoder, cursor, combined layout, replay budget, post-roll and separate-track options. Load a profile and use Apply. Device choices, audio enable switches, folders and shortcuts stay unchanged.
