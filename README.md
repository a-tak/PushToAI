# PushToAI

English · [日本語](README.ja.md)

Use the round button on a Shokz OpenComm2 UC to dictate into the foreground Codex or Claude Desktop chat on Windows. Press once to start and again to finish. **By default, the second press sends the entire draft, including existing text, attachments and selected context.**

## Quick start

1. Install the [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/download/dotnet/10.0). Download [PushToAI.exe](https://github.com/a-tak/PushToAI/releases/latest/download/PushToAI.exe) and save it in a permanent folder.
2. Connect the Loop120 USB adapter. Allow microphone access in the target app and confirm its dictation button works.
3. Try a new chat first. From PowerShell in the download folder, run `.\PushToAI.exe --test --menu`. Test mode leaves the transcript in the editor without sending it.
4. Click the chat input, press the round multifunction button briefly, wait for the recording indicator and speak. Press again and leave the chat in front until transcription finishes.
5. Quit from the tray before launching the EXE without arguments to use your saved preferences. Only one instance can run.

## Choose a destination

Select **Claude** or **Codex** under **Destination** in the tray and leave the desired chat open. The first press brings the app forward, restores a minimized window and focuses the chat editor before recording. Both engines use this saved preference. **Active app** (default) keeps the current window.

The choice applies to the app. Check the open conversation and draft first. If multiple windows match, bring the desired one to the front. If the app is closed or focus cannot be confirmed, recording will not start. Keep the chat in front after pressing stop until transcription finishes.

## PC priority mode

If the headset button controls your phone while connected to both the phone and Loop120, enable **PC priority mode** in the tray. Close the menu, press once to dictate and again to finish. The setting starts off and persists across launches, including sign-in startup. Try it with auto-send disabled first.

This keeps the Loop120 microphone open even when idle and may interrupt phone audio. Pausing or unplugging the dongle releases the microphone. Resuming or reconnecting opens it again. Turn the mode off before calls or meetings because a call ending can produce the same signal as a button press.

PushToAI clears the short standby audio buffers without analyzing, saving or transmitting their contents. Your dictation provider still controls the microphone used for transcription.

## Choose a dictation engine

On first launch, **Dictation** is set to **App default**, even if Aqua Voice is installed. Choose **Aqua Voice** in the tray to opt in. Restarts and updates preserve your choice.

- **App default** operates the microphone and stop buttons in Codex or Claude Desktop directly. Changing either app’s dictation shortcut requires no setup in PushToAI.
- **Aqua Voice** uses [Aqua Voice for Windows](https://aquavoice.com/guide/getting-started-windows). Start Aqua Voice first. PushToAI detects its shortcuts automatically. Click the input field before pressing the headset button. In other apps, text is inserted at the cursor and PushToAI never sends it. In Claude and Codex, use the chat editor. Check the cursor location before appending to a draft.

Auto-send is restricted to the supported Codex and Claude Desktop chat editors. No Enter key is sent. In Codex and Claude Desktop, you can switch windows while recording with Aqua Voice. Pressing stop restores the original window and checks its title, editor and draft before stopping. If this fails, recording continues. Check the original chat and draft and press again. In other apps, keep focus on the same field throughout recording and transcription. If interrupted, check Aqua's indicator and finish manually with your activation shortcut. Do not start a second dictation or a meeting during recording.

Combine left or right Ctrl, Alt, Shift or Windows keys with one letter, digit, Space or F1–F24. Modifiers alone or a single function key also work. PushToAI rejects Enter, bare letters, digits or Space, and missing or identical bindings. If you change shortcuts during recording, stop manually in Aqua Voice.

PushToAI checks Aqua's local hotkey configuration in `%APPDATA%\Aqua Voice\settings.json` and monitors new recording and paste events in `%APPDATA%\Aqua Voice\logs\main.log`. It does not copy the Aqua log or use the clipboard. PushToAI records start and stop requests and cancellation reasons in `%LOCALAPPDATA%\PushToAI\logs\PushToAI.log` (about 1 MiB plus one backup). It excludes audio, transcripts and draft text. These markers are version-dependent. If confirmation is missing, check the draft before sending manually. Aqua Voice controls how your audio and text are processed.

## Tray controls

- **Send after transcription** is on by default. Turn it off to leave the transcript in the editor for review. This choice persists across restarts. Test mode always disables sending.

- The microphone icon is teal when idle, gray when paused and red while recording or waiting for a transcript.
- **Language** follows Windows by default (Japanese for Japanese Windows, English otherwise). Choose English or 日本語 to override it. This does not change your speech recognition language.
- **Start when I sign in** launches the current executable in normal mode for the current user. It is off by default. Turn it off before moving or removing the executable.
- **Block the play/pause key** can prevent media playback while using the button. It may also block keyboard media controls while either target app is in front. It is off by default.
- To cancel, stop or cancel recording in the target app. Switching windows or pausing PushToAI may leave that app recording.

## Compatibility and limitations

Requires Windows 11 x64 and Shokz Loop120 (USB 3511:2F06). App default and auto-send require the WindowsApps builds of Codex or Claude Desktop. Direct Bluetooth pairing is unsupported. Japanese and English control names are recognized. With OpenComm2 UC and Loop120, the round button started and stopped Aqua Voice dictation and the transcript was pasted successfully. Live sending and English target app UIs have not been verified.

Do not edit the draft or change conversations while dictating. With native dictation, keep the chat in front throughout. PushToAI checks window and editor identity, but cannot detect every navigation. It checks for changed text and an enabled send button, waits up to 45 seconds for transcription and does not retry sending. Recording monitoring expires after 30 minutes for Aqua Voice and five minutes for native dictation. Avoid calls and other headset controls during dictation because telephony signals may overlap.

## Privacy and settings

The selected dictation provider records, transcribes and sends your speech according to its own settings. PushToAI reads the editor text in memory via Windows UI Automation to check for changes. It does not save audio or drafts. Engine, language and automatic sending preferences use `HKCU\Software\PushToAI`. The optional startup entry is the `PushToAI` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

## Build

Install the .NET 10 SDK on Windows x64. Run these commands from the repository root in PowerShell.

```powershell
.\build.ps1
.\bin\publish\PushToAI.exe --test --menu
```

The build runs a self-test for input reports, text changes and translations. The single-file executable requires the .NET 10 Desktop Runtime.

## License

[MIT](LICENSE) © 2026 a-tak
