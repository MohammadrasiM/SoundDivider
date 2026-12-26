# Sound Divider

Play Windows audio through two devices at once. Share a movie with a friend using Bluetooth headphones and wired earbuds, or send the same audio to two sets of speakers.

[![Download Sound Divider for Windows 11 x64](https://img.shields.io/badge/Download_for_Windows_11-x64-167866?style=for-the-badge)](https://github.com/MohammadrasiM/SoundDivider/releases/latest/download/SoundDivider.exe)

[Download SoundDivider.exe](https://github.com/MohammadrasiM/SoundDivider/releases/latest/download/SoundDivider.exe) and open it. No installer or separate .NET download is required.

## Share audio

1. Connect both devices. If one has more delay, like Bluetooth headphones, use it as the Windows default. Click **Change** to open Windows Sound settings.
2. Choose the other device under **Second output** and click **Start sharing**. Wired earbuds may appear as **Speakers**.
3. If the second device plays too early, increase **Sync delay** until the two sounds line up. You can delay the second output by up to 500 ms.

<p>
  <img src="docs/ready.png" width="45%" alt="Ready to start sharing with a second output selected">
  <img src="docs/sharing.png" width="45%" alt="Sharing audio with a Stop sharing button">
</p>

The volume slider affects the copy. Minimize to keep sharing. Left-click the tray icon to reopen, or right-click for sharing controls. Closing the window exits. If an output disappears or the Windows default changes, check the selected pair and start sharing again.

Only audio playing through the current Windows default is shared. Check the Windows volume mixer if one app is missing. Protected or exclusive-mode audio may be unavailable. Sound Divider keeps samples in memory and saves only the last device pair, volume and delay in `%LOCALAPPDATA%\SoundDivider\settings.json`.

## Building and testing

Use the .NET 10 SDK on Windows. The published executable includes its runtime.

```powershell
dotnet build SoundDivider.Tests -c Release
dotnet run --project SoundDivider.Tests -c Release --no-build
dotnet publish SoundDivider -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -o dist
```

For optional device and window checks, connect two outputs and run the following command. The test plays silence, mutes its copy, and uses temporary preferences. It does not change Windows sound settings.

```powershell
dotnet run --project SoundDivider.Tests -c Release --no-build -- --smoke --ui
```

## License

[MIT](LICENSE) · [Third-party notices](SoundDivider/Notices.txt)
