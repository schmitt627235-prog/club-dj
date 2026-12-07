# Club DJ 0.2.18 — build and review notes

This archive contains the source files and build scripts from the Club DJ 0.2.18 release, plus its installer script. The installer script expects the built release layout and is included here for review.

## Build prerequisites

- Windows x64 with the .NET Framework 4 compiler at `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`.
- A local installation of Night Club Simulator: Party King for its managed reference assemblies. The release was built against Steam build 26905303.
- [BepInEx 5.4.23.6 for Windows x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6). Use the local `BepInEx.dll` and adjacent `0Harmony.dll` from its `BepInEx\core` folder.
- [Microsoft.Web.WebView2 SDK 1.0.3800.47](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.3800.47). Extract the package locally. For running the browser, install the Microsoft Edge WebView2 Evergreen Runtime if it is missing.

## Build steps

From the repository root in PowerShell, set the three paths to your local directories:

```powershell
$game = 'C:\Program Files (x86)\Steam\steamapps\common\Night Club Simulator'
$bep = 'C:\Dependencies\BepInEx\BepInEx\core\BepInEx.dll'
$sdk = 'C:\Dependencies\WebView2'
$tv = Join-Path $PWD 'Plugin\TV'

New-Item -ItemType Directory -Path $tv -Force | Out-Null
Copy-Item (Join-Path $sdk 'lib\net462\Microsoft.Web.WebView2.Core.dll') $tv
Copy-Item (Join-Path $sdk 'lib\net462\Microsoft.Web.WebView2.WinForms.dll') $tv
Copy-Item (Join-Path $sdk 'runtimes\win-x64\native\WebView2Loader.dll') $tv
Copy-Item (Join-Path $sdk 'LICENSE.txt') $tv
Copy-Item (Join-Path $sdk 'NOTICE.txt') $tv

& .\Quellcode\Build.ps1 -GamePath $game -BepInExDll $bep -OutputPath (Join-Path $PWD 'Plugin\ClubDj.dll')
& .\Quellcode\Build-Tv.ps1 -RuntimeFolder $tv
```

The two build outputs are `Plugin\ClubDj.dll` and `Plugin\TV\ClubDjTv.exe`. The builds use local references and do not launch the game.

## Components and network use

- `ClubDj.dll` is the BepInEx plugin. It adds DJ booth and F8 controls, manages TV placement, and exchanges placement and playback state in the game's co-op session.
- `ClubDjTv.exe` is the companion WebView2 process. It loads user-selected pages and provides browser frames and playback status to the plugin.
- `Install.ps1` copies the mod files into the game installation. If BepInEx is missing it fetches the pinned BepInEx release. The optional uBlock Origin Lite download is pinned and checksum-checked. `-SkipAdBlock` skips that optional download.
- The Nexus release archive contains no nested archives.

SHA-256 of the uploaded `Club-DJ-Koop-Paket-0.2.18.zip`:
`C4663FD59D69848EE5C9547B17D9DECCD94A81894A468CBDA935C724A0A0C9C4`

