// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Entry point: Settings > Mods group, draggable SCOUT tiny button, F10 debug commands, Harmony patches, and `scout` console commands.
using HarmonyLib;
using Meitou.Game.Host.Cameras;
using Meitou.Modding;
using PZA.MeitouUi;

namespace PZA.SceneScout.Meitou;

public sealed class ScoutMod : IMod
{
    const string Version = "0.8.2";
    const string Usage = "scout help | status | ui | goto <biome or town> | title | capture [note] | overlay | code <hex> | back | list [filter]";

    /// <summary>
    /// "scout help": every subcommand, who may run it, and where to read more. Scene Scout is a single player dev tool: it has no admin
    /// subcommands (no on/off, reset or reload), and in a joined game everything but help, status, ui, overlay and list is refused.
    /// </summary>
    const string HelpText = "PZA's Scene Scouter console (single player only: a dev tool; keep it off multiplayer servers):\n"
        + "  scout help              this list (anyone)\n"
        + "  scout status            version, joined or not, scouting, captured scenes, the title scene (anyone, read-only)\n"
        + "  scout ui | overlay      the Scouter window / the title overlay\n"
        + "  scout list [filter]     iconic spots and biomes\n"
        + "  scout goto <name> | title | code <hex> | back    move the free camera (single player only)\n"
        + "  scout capture [note]    save the current view as a title scene (single player only)\n"
        + "No admin subcommands: nothing here changes a shared world. More: the README's \"Console and admin commands\".";
    static Action<string> s_log = _ => { };
    static readonly ScoutSettings s_settings = new();

    public void Initialize(ModContext context)
    {
        s_log = context.Log;
        context.AddTranslations("pza.scenescout");   // locale/<language>/LC_MESSAGES/pza.scenescout.po: the settings' texts
        var group = context.AddSettings(s_settings);
        foreach (var line in PzaSettings.Keep(group, context.Folder)) context.Log(line);

        var missing = Access.ResolveAll();
        if (missing.Count > 0)
        {
            context.Log("Scene Scouter stays OFF: missing " + string.Join(", ", missing));
            return;
        }

        ScoutDriver.Init(context.Population, context.Folder, context.Log);

        var h = context.Harmony;
        try
        {
            h.Patch(Access.ApplyCamera, postfix: Hook(nameof(ApplyCameraPostfix)));
            if (Access.UpdateCameraLeash is { } leash)
                h.Patch(leash, postfix: Hook(nameof(UpdateCameraLeashPostfix)));
        }
        catch (Exception e)
        {
            h.UnpatchAll(h.Id);
            context.Log("Scene Scouter patch failed: " + e.Message);
            return;
        }

        PzaUi.Log = context.Log;
        try { TitleSwitcher.Init(context, h, group, s_settings); }
        catch (Exception e) { context.Log("Title scene picker failed: " + e.Message); }
        ScoutWindow.Init(s_settings, group);
        context.AddUi(new PlacementMarks());
        PzaUi.Install(context);

        context.AddDebugCommand("PZA's Scene Scouter: toggle window", _ => { ScoutWindow.Toggle(); return "toggled Scene Scouter"; });
        context.AddDebugCommand("PZA's Scene Scouter: capture current scene", CaptureFromDebug);
        context.AddConsoleCommand("scout", Usage,
            "PZA Scene Scouter: teleport Free Cam to any biome/landmark and capture Title Screen WorldCameraCodes",
            ctx => RunConsole(ctx.Arguments));
        context.Log("PZA Scene Scouter " + Version + " ready (SCOUT button, Settings > Mods, F10, or 'scout ui').");
    }

    static string RunConsole(IReadOnlyList<string> args)
    {
        if (args.Count == 0) { ScoutWindow.Toggle(); return "toggled Scene Scouter window"; }
        string verb = args[0].ToLowerInvariant();
        if (verb is ("title" or "back" or "capture" or "code" or "goto") && ScoutDriver.Refused()) return ScoutDriver.JoinedNote;

        switch (verb)
        {
            case "help":
                return HelpText;
            case "status":
                return Status();
            case "ui":
                ScoutWindow.Toggle();
                return "toggled Scene Scouter window";
            case "overlay":
                ScoutWindow.ToggleOverlay();
                return ScoutWindow.OverlayOpen ? "overlay ON" : "overlay OFF";
            case "title":
                ScoutDriver.QueueCameraCode(ScoutCore.DefaultTitleCode, "Meitou Default Title (Okran's Pride)");
                return "queued jump to Meitou default title spot (Okran's Pride)";
            case "back":
                ScoutDriver.QueueReturn();
                return "queued return to squad";
            case "capture":
            {
                string note = args.Count > 1 ? string.Join(' ', args.Skip(1)) : "";
                ScoutDriver.QueueCapture(note);
                return $"queued capture (biome: {ScoutDriver.CurrentBiomeName}, note: '{note}')";
            }
            case "code":
                if (args.Count < 2) return "usage: scout code <50-hex-camera-code>";
                ScoutDriver.QueueCameraCode(args[1], "CameraCode");
                return $"queued jump to camera code {args[1]}";
            case "goto":
            {
                if (args.Count < 2) return "usage: scout goto <biome or town>";
                string q = string.Join(' ', args.Skip(1));
                var spot = ScoutCore.FindSpot(q, ScoutDriver.Iconic, ScoutDriver.AllBiomes, ScoutDriver.Towns);
                if (spot is null) return $"no biome or town matching '{q}'. Try 'scout list {q}'";
                ScoutDriver.QueueTeleport(spot);
                return $"queued teleport to {spot.Label} [{spot.BiomeName}] ({spot.Position.X:0}, {spot.Position.Z:0}) via {spot.Source}";
            }
            case "list":
            {
                string f = args.Count > 1 ? string.Join(' ', args.Skip(1)) : "";
                var matches = ScoutDriver.Iconic
                    .Concat(ScoutDriver.AllBiomes)
                    .Where(s => f.Length == 0 || s.Label.Contains(f, StringComparison.OrdinalIgnoreCase) || s.BiomeName.Contains(f, StringComparison.OrdinalIgnoreCase))
                    .Take(30)
                    .Select(s => s.IsIconic ? $"* {s.Label} ({s.Source})" : $"  {s.Label}");
                return string.Join("\n", matches);
            }
            default:
                return Usage;
        }
    }

    static string Status()
    {
        string where = ScoutDriver.Joined ? "a joined game (scouting and capture off: single player only)" : "single player";
        return $"PZA's Scene Scouter {Version}: {where}; scouting {(ScoutDriver.Scouting ? "on" : "off")}; "
            + $"{ScoutDriver.CapturedCount} captured scenes; {TitleSwitcher.StatusText()}";
    }

    static string CaptureFromDebug(DebugCommandContext _)
    {
        if (ScoutDriver.Refused()) return ScoutDriver.JoinedNote;

        ScoutDriver.QueueCapture();
        return "queued capture";
    }

    static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(ScoutMod), name));

    static void ApplyCameraPostfix(object __instance, CameraState s)
    {
        try
        {
            if (PzaHostShape.HostOf(__instance, Access.GameHost) is { } host)
                ScoutDriver.OnApplyCamera(host, s);
        }
        catch (Exception e) { s_log("ApplyCamera error: " + e.Message); }
    }

    static void UpdateCameraLeashPostfix(object __instance)
    {
        try
        {
            if (PzaHostShape.HostOf(__instance, Access.GameHost) is { } host)
                ScoutDriver.OnUpdateCameraLeash(host);
        }
        catch (Exception e) { s_log("UpdateCameraLeash error: " + e.Message); }
    }
}
