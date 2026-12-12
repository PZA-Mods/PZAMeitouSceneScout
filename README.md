# PZA's Scene Scouter for Meitou

> **Version 0.7.1 (beta)**, for Meitou 0.27.0 or newer. Author PZA. Licence GPLv3 or later.

A title-screen tool for Meitou: pick the scene behind the title menu in **Settings > Mods > Title scene**. The pick is kept until you change it.

**40 scenes come with it** (`PZAMeitouSceneScout/mod/scenes/captured-scenes.json`), across Kenshi's regions. They include Stobe's Garden, Venge, Obedience, the Swamp, the Fog Islands, the Ashlands, the Great Desert (Tengu's Vault), Vain, the Black Desert, the Eye, Flats Lagoon, Catun, the Hub, Bast, Rebirth, the Shrieking Forest, the Crags and Purple Sands.

Each picked scene:
- shows its region's own weather and time of day;
- has that region's creatures about and its people fighting by the road;
- has guards at the nearest town's gates.

Settings > Mods turns each of these off. Shift+L opens the scouting window: capture your own scenes and place actors in them.

## Install
Download the release zip, unzip it into `Kenshi\mods\` (you get `mods\PZASceneScout\`) and enable it in Meitou's mod list.

## Build
`PZAMeitouSceneScout/` is the mod; `PZAMeitouUi-hostsplit/` is PZA's Meitou UI, the window kit compiled into it. Install the .NET SDK, unpack a Meitou release, then in PowerShell:

    .\PZAMeitouSceneScout\mod\build.ps1 -MeitouDir <the unpacked Meitou folder>

It stages `PZAMeitouSceneScout\mod\out\PZASceneScout\`. Copy `mod\scenes\captured-scenes.json` beside it for the 40 scenes.

Unofficial fan-made mod; not affiliated with Lo-Fi Games or the Meitou project. Credits: `PZAMeitouSceneScout/NOTICE.md`.
