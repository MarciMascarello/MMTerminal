# Third-party notices

Mᴹ Terminal itself is MIT licensed (see `LICENSE`). It ships or depends on the components below, each under its own license.

| Component | Where | License | Source |
|---|---|---|---|
| xterm.js and addons (fit, search, unicode11, webgl) | `src/MMTerminal/Web/vendor/` | MIT | https://github.com/xtermjs/xterm.js |
| SSH.NET | NuGet package | MIT | https://github.com/sshnet/SSH.NET |
| Microsoft Edge WebView2 SDK | NuGet package | Microsoft BSD-style license | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| busybox-w32 1.38.0 (FRP-6075-g169694ebd) | `src/MMTerminal/Tools/busybox.exe` | GPL-2.0 | https://github.com/rmyorston/busybox-w32 and https://frippery.org/busybox/ |

## busybox-w32 (GPL-2.0)

`busybox.exe` is an unmodified binary of busybox-w32 by Ron Yorston and the BusyBox authors. It runs as a separate program (a local shell option) and is not linked into Mᴹ Terminal. Its complete corresponding source code is available from the project links above, at the tag matching the version shown. The GPL-2.0 text is at https://www.gnu.org/licenses/old-licenses/gpl-2.0.html.
