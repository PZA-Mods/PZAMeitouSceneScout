// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// 0.5.0: placing the title's actors by hand. The PLACE ACTORS tab of the Scene Scouter window lists the captured scenes and, for the chosen
// one, its actors: the wanderer, Gigachad Beep, Cat-Lon and each creature of the region's row in regional-mobs.json ("Leviathan 1",
// "Leviathan 2"...). SET HERE puts the chosen actor on the ground under the + at the screen's centre, facing the camera (ScoutDriver, on the
// host thread); the spot goes into captured-scenes.json under the scene's "actors" (ScoutCore.SetActor). While the window is open over the
// world, PlacementMarks draws the + and a label at each placed actor of the chosen scene.
// A mouse pick of the ground is not reachable from a mod in this Meitou (its ground picks are internal to the build / item tools), so the
// aim is the screen centre: the Free Cam's own aim.
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace PZA.SceneScout.Meitou;

static class Placing
{
    internal static IReadOnlyList<CapturedScene> Scenes { get; private set; } = [];
    internal static int SceneIndex { get; private set; } = -1;
    internal static int ActorIndex { get; private set; }
    internal static IReadOnlyList<(string Key, string Label)> Actors { get; private set; } = [];
    static long s_stamp = -1;

    internal static CapturedScene? Scene => (uint)SceneIndex < (uint)Scenes.Count ? Scenes[SceneIndex] : null;
    internal static string? ActorKey => (uint)ActorIndex < (uint)Actors.Count ? Actors[ActorIndex].Key : null;

    /// <summary>Re-reads captured-scenes.json when it changed (the window binds every frame); the last scene is chosen at first.</summary>
    internal static void Refresh()
    {
        string path = ScoutDriver.CapturePath;
        long stamp = path.Length > 0 && File.Exists(path) ? File.GetLastWriteTimeUtc(path).Ticks : 0;
        if (stamp == s_stamp) return;
        s_stamp = stamp;
        Scenes = path.Length > 0 ? ScoutCore.LoadCaptured(path) : [];
        if (SceneIndex < 0 || SceneIndex >= Scenes.Count) SceneIndex = Scenes.Count - 1;
        Actors = ActorsOf(Scene);
        if (ActorIndex >= Actors.Count) ActorIndex = 0;
    }

    internal static void SelectScene(int index)
    {
        if ((uint)index >= (uint)Scenes.Count) return;
        SceneIndex = index;
        Actors = ActorsOf(Scene);
        ActorIndex = 0;
    }

    internal static void SelectActor(int index)
    {
        if ((uint)index < (uint)Actors.Count) ActorIndex = index;
    }

    /// <summary>A scene's actors: the wanderer, Beep, Cat-Lon, the meeting point (0.6.0, rows with one), then each creature of its region's row in
    /// regional-mobs.json (walkers round the meeting point, feeders round the corpse and brawlers follow their point, not a placed spot).</summary>
    internal static List<(string Key, string Label)> ActorsOf(CapturedScene? scene)
    {
        var list = new List<(string, string)> { (ActorKeys.Wanderer, "Wanderer"), (ActorKeys.Beep, "Gigachad Beep"), (ActorKeys.CatLon, "Cat-Lon (Ashlands)") };
        if (scene is null) return list;
        string folder = Path.GetDirectoryName(ScoutDriver.CapturePath) ?? "";
        var rules = folder.Length > 0 ? RegionalMobs.Load(Path.Combine(folder, RegionalMobs.FileName), _ => { }) : RegionalMobs.Defaults();
        if (RegionalMobs.Choose(rules, scene.BiomeId, scene.BiomeName, scene.SpotName) is { } rule)
        {
            if (rule.UsesAnchor) list.Add((ActorKeys.Anchor, "Meeting point (comers, goers, brawl)"));
            foreach (var g in rule.Mobs)
                for (int i = 0; i < g.Count; i++) list.Add((ActorKeys.Mob(g.Creature, i), $"{g.Creature} {i + 1}"));
        }
        return list;
    }

    /// <summary>"placed, 42 m off" or "auto" for actor <paramref name="key"/> of the chosen scene.</summary>
    internal static string Describe(string key)
    {
        if (Scene?.Actors?.GetValueOrDefault(key) is not { } p) return "auto";
        float m = Vector3.Distance(p.At, ScoutDriver.LastEye) / 10;
        return $"placed, {m:0} m off, facing {p.Yaw * 180 / MathF.PI:0}";
    }

    /// <summary>
    /// Where world point <paramref name="p"/> shows on a <paramref name="aspect"/>-wide screen (0..1 across, 0..1 down) from the camera
    /// (<paramref name="eye"/>, <paramref name="forward"/>, vertical <paramref name="fov"/>); null behind the camera. The inverse of the title's
    /// ray through a screen point (TitleComposition.RayThrough).
    /// </summary>
    internal static Vector2? ToScreen(Vector3 p, Vector3 eye, Vector3 forward, float fov, float aspect)
    {
        if (forward.LengthSquared() < 1e-8f) return null;
        forward = Vector3.Normalize(forward);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        var d = p - eye;
        float z = Vector3.Dot(d, forward);
        if (z <= 1) return null;
        float half = MathF.Tan(fov / 2);
        return new Vector2(0.5f + Vector3.Dot(d, right) / (z * half * aspect) / 2, 0.5f - Vector3.Dot(d, up) / (z * half) / 2);
    }
}

/// <summary>The + at the screen's centre and the placed actors' labels, while the Scene Scouter window is open over the world.</summary>
sealed class PlacementMarks : IUiExtension
{
    public string Id => "pza-scenescout-marks";
    string _mark = "", _label = "";

    public void Register(UiRegistration r)
    {
        _mark = r.RegisterStyle("mark", new UiStyle { TextAlign = "Center", Text = new Vector4(1, 0.85f, 0.3f, 1) });
        _label = r.RegisterStyle("label", new UiStyle { TextAlign = "Center", Background = new Vector4(0.1f, 0.09f, 0.08f, 0.7f),
            Text = new Vector4(1, 0.93f, 0.75f, 1), TextPadding = new UiInsets(4, 1, 4, 1) });
        string control = r.RegisterControl("marks", Build);
        r.Contribute(UiSlots.Overlay, c => c.CreateControl(control));
    }

    UiNode Build(UiFrameContext c)
    {
        var root = new UiNode(Id + ".root") { Placement = UiPlacement.Fill, Pickable = false };
        if (!ScoutWindow.PlacingShown) return root;
        float w = c.Viewport.Width, h = c.Viewport.Height, k = Math.Clamp(h / 1080f, 1, 3);
        float s = 24 * k;
        root.Children.Add(new UiNode(Id + ".cross", UiNodeKind.Label)
            { Style = _mark, Text = "+", Pickable = false, Placement = new UiPlacement(s, s, w / 2 - s / 2, h / 2 - s / 2) });

        var scene = Placing.Scene;
        if (scene?.Actors is not { Count: > 0 } actors) return root;
        int i = 0;
        foreach (var (key, place) in actors)
        {
            if (Placing.ToScreen(place.At, ScoutDriver.LastEye, ScoutDriver.LastForward, ScoutDriver.LastFov, w / Math.Max(h, 1)) is not { } at) continue;
            if (at.X < 0 || at.X > 1 || at.Y < 0 || at.Y > 1) continue;
            string text = Placing.Actors.FirstOrDefault(a => a.Key == key).Label ?? key;
            float lw = MathF.Round((40 + 8 * text.Length) * k), lh = MathF.Round(22 * k);
            root.Children.Add(new UiNode(Id + ".l" + i++, UiNodeKind.Label)
            {
                Style = _label, Text = "v " + text, Pickable = false,
                Placement = new UiPlacement(lw, lh, at.X * w - lw / 2, at.Y * h - lh),
            });
        }
        return root;
    }
}
