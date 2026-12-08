# Club DJ

Club DJ adds an in-game web browser and placeable TVs to Night Club Simulator: Party King for Windows. Open the browser at the DJ booth or through F8. TV placement is saved per game save, and co-op guests can opt in to follow the host's public browser pages.

## Requirements

- **Night Club Simulator: Party King** on Windows x64.
- **BepInEx 5 for Windows x64** to load the mod. If it is missing, the installer downloads and installs [BepInEx 5.4.23.6](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6).
- **Microsoft Edge WebView2 Evergreen Runtime** for the in-game browser. [Download it from Microsoft](https://developer.microsoft.com/en-us/microsoft-edge/webview2/#download) if it is missing.
- **Internet access** for online playback and dependency downloads.
- **Co-op:** the host and participating players should install the same mod version.

uBlock Origin Lite is optional. Use the `-SkipAdBlock` installer option to skip it.

## Installation

Download the mod ZIP from [Releases](https://github.com/schmitt627235-prog/club-dj/releases), extract it, and run `Install.ps1` in PowerShell with the game closed. For a different Steam library, pass the game folder with `-GamePath`.

See [BUILD.md](BUILD.md) for the source build steps and a description of the network behavior.

## VirusTotal and Nexus Mods review (0.2.18)

Nexus Mods quarantined the 0.2.18 upload during its automated checks. The notice did not identify which check triggered the quarantine. When reviewed, VirusTotal reported **3/67 detections for the ZIP**, **7/69 for the bundled `ClubDjTv.exe`**, and **0/69 for `ClubDj.dll`**. These counts reflect the reports at the time of review.

`ClubDjTv.exe` is the companion WebView2 executable. It opens pages selected by the player and passes browser frames and playback status to the game plugin. The detections do not establish why a scanner flagged the file or whether the detections are false positives. A manual review has been requested from Nexus Mods.

- [Release ZIP scan](https://www.virustotal.com/gui/file/c4663fd59d69848ee5c9547b17d9deccd94a81894a468cbda935c724a0a0c9c4)
- [WebView2 helper scan](https://www.virustotal.com/gui/file/d01fbb146e4852e0033b5ece5484d807ea92bd7a12cb2411d93b7f068f3bd98d)
- [BepInEx plugin scan](https://www.virustotal.com/gui/file/a72748b40ba16787902d47a7d93aa82b866ebe7b93f1abfddb12031b0c4dbc72)
- [WebView2 helper source for 0.2.18](https://github.com/schmitt627235-prog/club-dj/blob/v0.2.18/Quellcode/TvBrowser.cs)


## Screenshots

**DJ booth and wall-mounted TV**

![In-game browser at the DJ booth with the stream also playing on the wall-mounted TV](Club-DJ-DJ-Pult-und-TV.png)

**F8 browser**

![Expanded F8 browser view with stream suggestions anonymized](Club-DJ-F8-Vorschau-anonymisiert.png)

**TV placement and playback controls**

![F8 menu with TV placement and playback controls](Club-DJ-TV-Platzierung.png)
