# PZA's Scene Scouter for Meitou

> **Version 0.8.2 (beta**; 0.8.2: `scout help` / `scout status` console commands; 0.8.1: in a joined multiplayer game scouting is refused with a single-player-only note**)**, for Meitou 0.27.0 or newer. Author PZA. Licence GPLv3 or later.

A title-screen tool for Meitou: the scene behind the title menu, in **Settings > Mods > Title scene**:
- **From my last save** (the default, new in 0.8.0): the title shows the scene of where your squad was in the save Continue loads: its town's scene, else the nearest scene within 1 km, else one of its region. The save is read without loading the world (`PZAMeitouSceneScout/mod/src/SaveScene.cs`). With no save, or no scene near or in that region, the title shows the scene you picked by hand.
- **Pick by hand**: always the scene chosen in *Title screen scene*. Picking one there or on the title switches to this.

**40 scenes come with it** (`PZAMeitouSceneScout/mod/scenes/captured-scenes.json`), across Kenshi's regions. They include Stobe's Garden, Venge, Obedience, the Swamp, the Fog Islands, the Ashlands, the Great Desert (Tengu's Vault), Vain, the Black Desert, the Eye, Flats Lagoon, Catun, the Hub, Bast, Rebirth, the Shrieking Forest, the Crags and Purple Sands.

Each picked scene:
- shows its region's own weather and time of day;
- has that region's creatures about and its people fighting by the road;
- has guards at the nearest town's gates.

Settings > Mods turns each of these off. Shift+L opens the scouting window: capture your own scenes and place actors in them.

## Install
Download the release zip, unzip it into `Kenshi\mods\` (you get `mods\PZASceneScout\`) and enable it in Meitou's mod list.

## Build
`PZAMeitouSceneScout/` is the mod; `PZAMeitouUi/` is PZA's Meitou UI, the window kit compiled into it. Install the .NET SDK, unpack a Meitou release, then in PowerShell:

    .\PZAMeitouSceneScout\mod\build.ps1 -MeitouDir <the unpacked Meitou folder>

It stages `PZAMeitouSceneScout\mod\out\PZASceneScout\`. Copy `mod\scenes\captured-scenes.json` beside it for the 40 scenes.

Unofficial fan-made mod; not affiliated with Lo-Fi Games or the Meitou project. Credits: `PZAMeitouSceneScout/NOTICE.md`.
