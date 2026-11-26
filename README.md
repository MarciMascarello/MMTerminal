# Mᴹ Terminal

A terminal and remote access app for Windows: the lightness of a modern terminal with the session management of the classic all-in-one tools. UI in Portuguese, Italian and English.

## Features

- **Local shells in tabs:** PowerShell, Git Bash / busybox, WSL distros (ConPTY).
- **SSH** with a Quick Connect tree that scales to hundreds of sessions, folders, search and drag-to-reorder.
- **RDP embedded in the tab** (Microsoft RDP ActiveX), including domain logins, drive redirection, "send Ctrl+Alt+Del" and "close without log-off".
- **SFTP** browser for SSH sessions.
- **Panels:** SHELL, SSH and RDP panels with grid layouts (up to 12 tabs each); panels can be detached to another monitor.
- **MultiExec:** type once, send to every tab side by side; "paste to all".
- **Credential vault** with folders and manual ordering (PBKDF2-SHA256 protected).
- **Import / export sessions**, including MobaXterm `.mxtsessions` files.
- Window opacity, fonts, themes; portable mode and per-user installer.

Terminal rendering uses xterm.js with WebGL inside WebView2.

## Download

Builds are published on the [Releases](../../releases) page:

- `MMTerminal-vX.Y.ZZ-setup.exe`: per-user installer (no admin rights), upgrades in place.
- `MMTerminal-vX.Y.ZZ-portable.zip`: unzip anywhere and run; data stays next to the exe.

Neither needs .NET installed (the runtime is embedded). WebView2 ships with Windows 11. The binaries are not code-signed, so Windows SmartScreen will warn on first run.

## Building from source

Requirements: Windows 10/11, [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0), and [Inno Setup 6](https://jrsoftware.org/isinfo.php) for the installer.

```powershell
dotnet build MMTerminal.sln                 # development build
.\build.ps1                                 # portable .zip + installer in .\artifacts
.\build.ps1 -SkipInstaller                  # portable only (no Inno Setup needed)
.\build.ps1 -Bump patch                     # bump the version, then build
```

Debug builds keep their data in `%APPDATA%\MMTerminal-Dev`, so they do not touch an installed copy.

### Translations

UI strings use the Portuguese text as the key (`L.T("…")` in C#, `{l:T '…'}` in XAML), with translations in `src/MMTerminal/Core/Strings/*.cs`. Check for missing entries with:

```powershell
$env:PYTHONUTF8 = 1; python tools/check-strings.py --leftovers
```

## License

MIT, see [LICENSE](LICENSE). Bundled third-party components keep their own licenses, see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
