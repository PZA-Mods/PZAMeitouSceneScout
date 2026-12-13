// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Settings > Mods > PZA's Scene Scouter.
using Meitou.Modding;

namespace PZA.SceneScout.Meitou;

public sealed class ScoutSettings
{
    // 0.8.0: the title scene from the player's last save (AutoScene, SaveScene.cs), or the one picked by hand below.
    [Setting("Title scene", Hint = "From my last save (default): the title screen shows the captured scene nearest where your squad was in the save Continue loads (its town's scene, else the nearest scene, else one of its region), read from the save without loading it. With no save, or no scene near or in that region, it shows the scene picked by hand. Pick by hand: always the scene chosen in 'Title screen scene' below; picking a scene there or on the title switches to this.", Options = new[] { "From my last save", "Pick by hand" })]
    public string TitleMode { get; set; } = "From my last save";

    // The list's slots are renamed to the captured scenes' names at start (TitleSwitcher); unused slots read "(no scene)".
    [Setting("Title screen scene", Hint = "The scene picked by hand: Meitou's own view, or a scene captured with the Scene Scouter. Shown when 'Title scene' is 'Pick by hand', or when your last save gives no scene; picking one here switches 'Title scene' to 'Pick by hand'. Kept for the next launch. Meitou's staged wanderer, fight and ridge exist only at Okran's Pride.", Options = new[] { "Meitou default","Scene 1","Scene 2","Scene 3","Scene 4","Scene 5","Scene 6","Scene 7","Scene 8","Scene 9","Scene 10","Scene 11","Scene 12","Scene 13","Scene 14","Scene 15","Scene 16","Scene 17","Scene 18","Scene 19","Scene 20","Scene 21","Scene 22","Scene 23","Scene 24","Scene 25","Scene 26","Scene 27","Scene 28","Scene 29","Scene 30","Scene 31","Scene 32","Scene 33","Scene 34","Scene 35","Scene 36","Scene 37","Scene 38","Scene 39","Scene 40","Scene 41","Scene 42","Scene 43","Scene 44","Scene 45","Scene 46","Scene 47","Scene 48","Scene 49","Scene 50","Scene 51","Scene 52","Scene 53","Scene 54","Scene 55","Scene 56","Scene 57","Scene 58","Scene 59","Scene 60","Scene 61","Scene 62","Scene 63","Scene 64","Scene 65","Scene 66","Scene 67","Scene 68","Scene 69","Scene 70","Scene 71","Scene 72","Scene 73","Scene 74","Scene 75","Scene 76","Scene 77","Scene 78","Scene 79","Scene 80" })]
    public string TitleScene { get; set; } = "Meitou default";

    [Setting("Stage the wanderer in picked scenes", Hint = "On: Meitou's wanderer, roadside fight and foreground rocks are built in the picked scene, framed like the default title. Off: the picked scene shows the bare world.")]
    public bool StageInScene { get; set; } = true;

    [Setting("Roadside fight in picked scenes", Hint = "On: a roadside fight is staged in the picked scene too, fought by that region's people (regional-fighters.json in the mod folder: Fogmen in the Fog Islands, skeletons in the Ashlands, Shek in the Great Desert...). Off (default): only the wanderer, except Bast (Samurai against the Holy Nation) and Rebirth (Paladins knocking slaves out), which always fight. Meitou's own view always keeps its own fight.")]
    public bool FightInScene { get; set; }

    [Setting("Native weather and time in picked scenes", Hint = "On (default): a picked scene shows its region's own weather, clouds and fog at the hour it was captured, so regions look different. Off: Meitou's title sky (clear, just after sunrise) everywhere. Meitou's own view always keeps its title sky.")]
    public bool NativeLook { get; set; } = true;

    [Setting("Ambient creatures in picked scenes", Hint = "On (default): a picked scene shows the region's own creatures standing about in the distance, from the game's own spawn lists: sleeping Leviathans on the Leviathan Coast, Skin Spiders in Arach, grazing goats in Shem, Fogmen in the Fog Islands; Weak Thralls running past the Tower of Abuse, Swampers all round Shark, outlaws and drifters coming and going at the Hub's bar with a brawl, Blood Spiders feeding on a corpse in the swamp... (regional-mobs.json in the mod folder). Meitou's own view has none.")]
    public bool AmbientMobs { get; set; } = true;

    [Setting("Title easter egg: Gigachad Beep", Hint = "Now and then (1 in 100 title screens) Beep turns up with every stat at 1000 (hulked out, like Meitou's gigachad cheat), in rags and bare-fisted, and beats up the roadside fighters (in the Fog Islands the Fogmen for good), or poses by the wanderer when there is no fight. Always: every title (for testing).", Options = new[] { "Off", "1 in 100", "Always" })]
    public string BeepEgg { get; set; } = "1 in 100";

    [Setting("Title easter egg: Cat-Lon dance", Hint = "In a picked Ashlands scene, now and then (1 in 100 title screens) Mad Cat-Lon stands beside the wanderer doing a looping hip-thrust dance (PZA's Motion Lab). Always: every Ashlands title (for testing).", Options = new[] { "Off", "1 in 100", "Always" })]
    public string CatLonEgg { get; set; } = "1 in 100";

    [Setting("Open Scene Scouter", Hint = "Opens or closes the Scene Scouter window (also available via the draggable SCOUT button, F10, or console 'scout ui').")]
    public bool WindowOpen { get; set; }

    [Setting("Show SCOUT tiny button", Hint = "Shows a small draggable SCOUT button on screen while the Scene Scouter window is closed. Click to open; drag to move; scroll wheel for opacity.")]
    public bool ShowTinyButton { get; set; } = true;

    [Setting("Title Screen safe-zone overlay", Hint = "Draws non-blocking guides showing where the Title Screen menu, Kenshi logo, wanderer, and background fight sit.")]
    public bool ShowOverlay { get; set; }

    [Setting("Tiny button X", Hint = "Saved horizontal position of the SCOUT tiny button (0..1).", Min = 0, Max = 1, Step = 0.01)]
    public double TinyX { get; set; } = 0.90;

    [Setting("Tiny button Y", Hint = "Saved vertical position of the SCOUT tiny button (0..1).", Min = 0, Max = 1, Step = 0.01)]
    public double TinyY { get; set; } = 0.14;

    [Setting("Tiny button opacity", Hint = "Saved opacity of the SCOUT tiny button (0.35..1).", Min = 0.35, Max = 1, Step = 0.05)]
    public double TinyOpacity { get; set; } = 0.90;
}
