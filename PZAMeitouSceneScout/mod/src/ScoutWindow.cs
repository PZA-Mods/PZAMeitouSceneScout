// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Main floating PzaWindow + draggable SCOUT PzaTinyButton + optional Title Screen Composition Overlay HUD panel.
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using PZA.MeitouUi;

namespace PZA.SceneScout.Meitou;

public static class ScoutWindow
{
    static PzaWindow? s_win;
    static PzaWindow? s_overlay;
    static PzaTinyButton? s_tiny;
    static ModSettingsGroup? s_group;
    static ScoutSettings s_settings = new();
    static int s_selectedIconic = -1;
    static int s_selectedBiome = -1;
    static bool s_syncing;

    public static bool OverlayOpen => s_settings.ShowOverlay;

    public static void Init(ScoutSettings settings, ModSettingsGroup? group)
    {
        s_settings = settings;
        s_group = group;
        if (s_win is not null) return;

        s_win = new PzaWindow("pza.scenescout.main", BuildMainXml)
        {
            Minimizable = true,
            Bind = BindMain,
            Event = OnMainEvent,
            OpenChanged = open =>
            {
                if (s_syncing) return;
                s_syncing = true;
                try { PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.WindowOpen), open); }
                finally { s_syncing = false; }
            },
        };
        s_overlay = new PzaWindow("pza.scenescout.overlay", BuildOverlayXml)
        {
            Panel = true,
            Bind = BindOverlay,
        };
        s_tiny = new PzaTinyButton("pza.scenescout.tiny")
        {
            Caption = () => ScoutDriver.Scouting ? "SCOUT *" : "SCOUT",
            Visible = () => s_settings.ShowTinyButton && !(s_win?.IsOpen ?? false),
            Click = () => Open(),
            DoubleClick = () => Open(),
            Width = 96,
            Height = 28,
            LoadPlace = () => new Vector2((float)s_settings.TinyX, (float)s_settings.TinyY),
            SavePlace = p =>
            {
                PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.TinyX), Math.Round(p.X, 3));
                PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.TinyY), Math.Round(p.Y, 3));
            },
            LoadOpacity = () => s_settings.TinyOpacity,
            SaveOpacity = op => PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.TinyOpacity), Math.Round(op, 2)),
        };

        PzaUi.Add(s_win);
        PzaUi.Add(s_overlay);
        PzaUi.Add(s_tiny);

        if (group is not null)
        {
            group.Changed += _ => ApplySettings();
        }
        ApplySettings();
    }

    public static void ApplySettings()
    {
        if (s_syncing) return;
        s_syncing = true;
        try
        {
            if (s_settings.WindowOpen) s_win?.Open();
            else s_win?.Close();

            if (s_settings.ShowOverlay) s_overlay?.Open();
            else s_overlay?.Close();
        }
        finally { s_syncing = false; }
    }

    public static void Toggle() => PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.WindowOpen), !s_settings.WindowOpen);
    public static void Open() => PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.WindowOpen), true);
    public static void ToggleOverlay() => PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.ShowOverlay), !s_settings.ShowOverlay);

    static string BuildMainXml() => PzaLayout.Doc(
        PzaLayout.WindowMin("Root", "PZA SCENE SCOUTER", 0.62, 0.08, 0.36, 0.78,
            PzaLayout.Text("lbBiome", 0.03, 0.02, 0.94, 0.04),
            PzaLayout.Text("lbPose", 0.03, 0.06, 0.94, 0.04),
            PzaLayout.Text("lbCode", 0.03, 0.10, 0.94, 0.04),
            PzaLayout.Tabs("Tabs", 0.02, 0.15, 0.96, 0.56,
                ("ICONIC (20)", [PzaLayout.List("lstIconic", 0.02, 0.02, 0.96, 0.96)]),
                ("ALL BIOMES", [PzaLayout.List("lstBiomes", 0.02, 0.02, 0.96, 0.96)]),
                ("PLACE ACTORS", [
                    PzaLayout.List("lstScenes", 0.02, 0.02, 0.96, 0.30),
                    PzaLayout.List("lstActors", 0.02, 0.34, 0.96, 0.40),
                    PzaLayout.Button("btnGoScene", 0.02, 0.76, 0.47, 0.10),
                    PzaLayout.Button("btnSetHere", 0.51, 0.76, 0.47, 0.10),
                    PzaLayout.Button("btnTurn", 0.02, 0.88, 0.47, 0.10),
                    PzaLayout.Button("btnClear", 0.51, 0.88, 0.47, 0.10)]),
                PzaLayout.HelpList("HELP", "lstHelp")),
            PzaLayout.Button("btnCapture", 0.03, 0.73, 0.45, 0.06),
            PzaLayout.Button("btnOverlay", 0.52, 0.73, 0.45, 0.06),
            PzaLayout.Button("btnTitleSpot", 0.03, 0.81, 0.45, 0.06),
            PzaLayout.Button("btnBack", 0.52, 0.81, 0.45, 0.06),
            PzaLayout.Text("lbStatus", 0.03, 0.89, 0.94, 0.09, wrap: true)));

    static string BuildOverlayXml() => PzaLayout.Doc(
        "<Widget type=\"Widget\" skin=\"PanelEmpty\" position_real=\"0 0 1 1\" layer=\"Back\" name=\"Root\">"
        + PzaLayout.Text("ovMenu", 0.02, 0.18, 0.24, 0.58, wrap: true, align: "Center")
        + PzaLayout.Text("ovLogo", 0.68, 0.03, 0.29, 0.14, wrap: true, align: "Center")
        + PzaLayout.Text("ovWanderer", 0.28, 0.78, 0.12, 0.17, wrap: true, align: "Center")
        + PzaLayout.Text("ovFight", 0.68, 0.82, 0.16, 0.13, wrap: true, align: "Center")
        + "</Widget>");

    static void BindOverlay(UiBindings b)
    {
        b.Text["ovMenu"] = "[ MENU & SAVE CARD ZONE ]\nKeep background clean here";
        b.Text["ovLogo"] = "[ KENSHI LOGO ]";
        b.Text["ovWanderer"] = "|\n[ WANDERER ]\n(0.34, 0.93)";
        b.Text["ovFight"] = "[ BG FIGHT ]\n(0.70 - 0.81)";
    }

    static void BindMain(UiBindings b)
    {
        b.Text["lbBiome"] = $"Biome: {ScoutDriver.CurrentBiomeName}  ({ScoutDriver.CurrentBiomeId})";
        b.Text["lbPose"] = ScoutDriver.CurrentPoseText;
        b.Text["lbCode"] = $"Code: {ScoutDriver.CurrentCameraCode}";

        PzaWindow.Lines(b, "lstIconic", ScoutDriver.Iconic.Select(s => $"{s.Label}  [{s.Source}]"), s_selectedIconic);
        PzaWindow.Lines(b, "lstBiomes", ScoutDriver.AllBiomes.Select(s => s.Label), s_selectedBiome);
        s_win!.Paragraphs(b, "lstHelp",
            "Click any biome in ICONIC or ALL BIOMES to teleport your Free Camera there instantly (camera leash is turned off automatically while scouting).\n\n"
            + "Open/close via the draggable SCOUT button, Settings > Mods > PZA's Scene Scouter, F10 debug menu, or console 'scout ui'. No keyboard hotkeys (zero conflicts).\n\n"
            + "Fly with WASD + mouse to frame your title shot. Toggle OVERLAY to see where the menu, Kenshi logo, and protagonist sit.\n\n"
            + "Click CAPTURE SCENE to append the exact WorldCameraCode and biome to captured-scenes.json in the mod folder.\n\n"
            + "PLACE ACTORS: pick a captured scene (GO TO SCENE flies the camera to its view), pick an actor (the wanderer, Gigachad Beep, Cat-Lon, or one of the region's creatures from regional-mobs.json), aim the + at the screen's centre at the ground and press SET HERE. It faces the camera; TURN 45 turns it, CLEAR gives it back to the title's own placement. Labels show where each placed actor stands while this window is open. The title uses a placed spot when the scene is picked (its height is read from the ground there); Beep poses there, or sets off from there into the fight; Cat-Lon and the creatures stand there; the wanderer stands there too (the ridge he normally stands on stays where it is). Saved in captured-scenes.json under the scene's \"actors\".\n\n"
            + "TOWN ROWS (0.7.1): a scene whose view looks at a town (within 400 m) takes that town's row in regional-mobs.json ('town') before spot names: Tengu's Vault (in a Great Desert capture) and Catun get Samurai guarding the gate the camera can see.\n\n"
            + "LIVING SCENES (0.7.0): Vain shows the Western Hive's workers, soldiers and a prince about their huts (no animals); the Leviathan Coast only its sleeping Leviathans; Catun and Tengu's Vault Samurai on guard at the gates, facing out; Rebirth slaves mining and hauling with Paladins watching, and in its roadside fight Paladins knock slaves out (they get up again); Bast the United Cities' Samurai against the Holy Nation. Both fights are staged even with 'Roadside fight' off. The swamp's dead Red Sabre has lost a leg, which lies by a Blood Spider. Windmills turn on the title (Burn's Tower). The Eye's vortex rages, and settles on 1 launch in 25. Meitou's watchtower shows only in Meitou's own view. Gigachad Beep needs several blows to put a fighter down, and takes heads and limbs off (they lie beside the bodies). Cat-Lon dances out in open ground in the middle distance, not behind the wanderer. The Hub's people are made under the loading cover, so the brawl is there sooner. Older regional-mobs.json and regional-fighters.json are moved aside (.bak-<version>) and the new defaults written.\n\n"
            + "AMBIENT CREATURES (0.6.0): each picked scene's row in regional-mobs.json can now make its people and creatures move: walkers cross the frame (Weak Thralls at the Tower of Abuse), wander about (Swampers in Shark) or come and go at a meeting point (outlaws and drifters at the Hub's bar door, with a brawl spilling onto the street); a corpse lies with creatures feeding round it (Blood Spiders on a Red Sabre or Swamp Ninja in the swamp). Rows can match a spot name before the biome. A scene with a meeting point lists it in PLACE ACTORS as 'Meeting point': set it where the walkers and the brawl should gather (the Hub's default is the nearest bar's door when it is in the frame). Walkers round the meeting point, feeders and brawlers follow their point, not a placed spot. Beep and Cat-Lon now stand clear of the wanderer, to his right (Cat-Lon close, broad Beep further). An older regional-mobs.json is moved aside as regional-mobs.json.bak-<version> and the new defaults are written.\n\n"
            + "MULTIPLAYER (0.8.1): single player only (a dev tool). In a joined game scouting, capture and placing are refused with a note.\n\n"
            + "Console: scout help | scout status | scout ui | scout goto <name> | scout title | scout capture [note] | scout overlay | scout code <hex> | scout back | scout list [filter]. "
            + "help and status are read-only; there are no admin commands (nothing here changes a shared world).");

        BindPlacing(b);
        b.Text["btnCapture"] = $"CAPTURE SCENE ({ScoutDriver.CapturedCount})";
        b.Text["btnOverlay"] = s_settings.ShowOverlay ? "OVERLAY: ON" : "OVERLAY: OFF";
        b.Text["btnTitleSpot"] = "DEFAULT TITLE SPOT";
        b.Text["btnBack"] = ScoutDriver.Scouting ? "RETURN TO SQUAD" : "RETURN (IN PLAY)";
        b.Text["lbStatus"] = ScoutDriver.LastStatus;
        PzaWindow.Enable(b, "btnCapture", "btnOverlay", "btnTitleSpot", "btnBack");
    }

    static void BindPlacing(UiBindings b)
    {
        Placing.Refresh();
        PzaWindow.Lines(b, "lstScenes", Placing.Scenes.Select((s, i) =>
            $"{i + 1}. {s.SpotName} [{s.BiomeName}]{(s.Actors is { Count: > 0 } a ? $"  ({a.Count} placed)" : "")}"), Placing.SceneIndex);
        PzaWindow.Lines(b, "lstActors", Placing.Actors.Select(a => $"{a.Label}   {Placing.Describe(a.Key)}"), Placing.ActorIndex);
        b.Text["btnGoScene"] = "GO TO SCENE";
        b.Text["btnSetHere"] = "SET HERE (+)";
        b.Text["btnTurn"] = "TURN 45";
        b.Text["btnClear"] = "CLEAR";
        PzaWindow.Enable(b, "btnGoScene", "btnSetHere", "btnTurn", "btnClear");
    }

    /// <summary>The window is open over the world (not the title): the crosshair and the placed actors' labels show.</summary>
    internal static bool PlacingShown => s_win?.IsOpen == true && !TitleSwitcher.OnTitle;

    static void OnMainEvent(MyGuiEvent e)
    {
        switch (e.Action)
        {
            case "btnCapture":
                ScoutDriver.QueueCapture();
                return;
            case "btnOverlay":
                ToggleOverlay();
                return;
            case "btnTitleSpot":
                ScoutDriver.QueueCameraCode(ScoutCore.DefaultTitleCode, "Meitou Default Title (Okran's Pride)");
                return;
            case "btnBack":
                ScoutDriver.QueueReturn();
                return;
            case "btnGoScene":
                if (Placing.Scene is { } go) ScoutDriver.QueueCameraCode(go.CameraCode, $"Scene {Placing.SceneIndex + 1}: {go.SpotName}");
                return;
            case "btnSetHere":
                if (Placing.ActorKey is { } setKey) ScoutDriver.QueuePlace(Placing.SceneIndex, setKey);
                return;
            case "btnTurn":
                if (Placing.ActorKey is { } turnKey) ScoutDriver.QueueTurn(Placing.SceneIndex, turnKey);
                return;
            case "btnClear":
                if (Placing.ActorKey is { } clearKey) ScoutDriver.QueueClear(Placing.SceneIndex, clearKey);
                return;
        }

        if (e.Action is "select" or "accept")
        {
            int idx = (int)MathF.Round(e.Value);
            if (e.Widget == "lstIconic" && (uint)idx < (uint)ScoutDriver.Iconic.Count)
            {
                s_selectedIconic = idx;
                ScoutDriver.QueueTeleport(ScoutDriver.Iconic[idx]);
            }
            else if (e.Widget == "lstScenes") Placing.SelectScene(idx);
            else if (e.Widget == "lstActors") Placing.SelectActor(idx);
            else if (e.Widget == "lstBiomes" && (uint)idx < (uint)ScoutDriver.AllBiomes.Count)
            {
                s_selectedBiome = idx;
                ScoutDriver.QueueTeleport(ScoutDriver.AllBiomes[idx]);
            }
        }
    }
}
