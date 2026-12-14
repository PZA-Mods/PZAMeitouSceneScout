// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Title-screen scene picker: a small list in the bottom-right corner of Meitou's title menu (only there) with Meitou's own view and every
// scene in captured-scenes.json. A pick moves the title's camera to that scene's WorldCameraCode: a postfix on TitleComposition.Place (the
// title calls it every frame from TitleScreen.ApplyTitleCamera) applies the picked pose over the default one; the world's renderers stream
// round the title camera as round any camera. The title's staged wanderer, fight, ridge and ruins stay at Okran's Pride, so other scenes show
// the bare world. The pick is kept in title-scene.txt in the mod folder and shown again at the next launch.
// 0.3.0: a picked scene keeps its region's own weather and its captured hour (NativeLook), its roadside fight is fought by the region's people
// (TitleFight, regional-fighters.json), and the Gigachad Beep easter egg (TitleBeep) can join any title.
using System.Numerics;
using System.Reflection;
using System.Text.Json;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game.Host;
using Meitou.Game.Host.Cameras;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Ui;
using Meitou.Modding;

namespace PZA.SceneScout.Meitou;

/// <summary>A title scene: Meitou's own view (empty code) or a captured one, with what captured-scenes.json says of it.</summary>
public sealed record TitleScene(string Name, string Code, float? Hour = null, string BiomeId = "", string BiomeName = "", string SpotName = "",
    IReadOnlyDictionary<string, ActorPlace>? Actors = null, int FileIndex = -1);

public static class TitleSwitcher
{
    static Action<string> s_log = _ => { };
    static string s_folder = "", s_pickPath = "";
    static readonly object s_gate = new();
    static List<TitleScene> s_scenes = [];
    static TitleScene? s_picked;   // null: Meitou's own view
    static string s_pickedCode = "";   // "" = Meitou's own title view
    static string s_pickedName = "Meitou default";
    static WorldCameraCode.Pose? s_pose;
    static bool s_open;
    static PropertyInfo? s_titleOpen;
    static int s_placeLogged;

    public static void Init(ModContext context, Harmony h, ModSettingsGroup group, ScoutSettings settings)
    {
        s_log = context.Log;
        s_folder = context.Folder;
        s_pickPath = Path.Combine(s_folder, "title-scene.txt");
        s_settings = settings;
        s_group = group;
        Reload();
        LoadPick();
        AutoScene.Init(s_folder, context.Log, read: FromSave);

        var game = typeof(WorldSession).Assembly;
        var comp = game.GetType("Meitou.Game.Title.TitleComposition");
        var place = comp is null ? null : AccessTools.Method(comp, "Place", [typeof(WorldCamera)]);
        if (place is null)
        {
            context.Log("Title scene picker OFF: TitleComposition.Place(WorldCamera) not found in this Meitou");
            return;
        }
        h.Patch(place, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(PlacePostfix))));
        // The title builds its wanderer, fight and foreground from TitleComposition.Pose (the view) and streams round Focus (also from Pose):
        // answering the picked pose there stages them in the picked scene. A pick made while the title shows rebuilds the scene once.
        if (AccessTools.PropertyGetter(comp, "Pose") is { } poseGetter)
            h.Patch(poseGetter, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(PosePrefix))));
        else context.Log("Title scene picker: TitleComposition.Pose not found; picked scenes show the bare world");
        var screen = game.GetType("Meitou.Game.Title.TitleScreen");
        s_dispose = screen is null ? null : AccessTools.Method(screen, "DisposeTitleScene");
        if (screen is not null && AccessTools.Method(screen, "StageBattle") is { } stage)
            h.Patch(stage, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(StageBattlePrefix))));
        else context.Log("Title scene picker: TitleScreen.StageBattle not found; the roadside fight can't be left out");
        if (screen is not null && AccessTools.Method(screen, "ApplyTitleCamera") is { } apply)
            h.Patch(apply, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(ApplyTitlePrefix))));

        var hostType = game.GetType("Meitou.Game.GameHost");
        s_hostField = screen is null ? null : AccessTools.GetDeclaredFields(screen).FirstOrDefault(f => !f.IsStatic && f.FieldType == hostType);
        s_sceneField = hostType is null ? null : AccessTools.Field(hostType, "Scene");
        if (AccessTools.PropertyGetter(comp, "Wanderer") is { } wGet && AccessTools.PropertyGetter(comp, "WandererYaw") is { } yGet)
        {
            h.Patch(wGet, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(WandererPostfix))));
            h.Patch(yGet, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleSwitcher), nameof(WandererYawPostfix))));
        }
        else context.Log("Title scene picker: TitleComposition.Wanderer not found; a placed wanderer is not used");

        var player = game.GetType("Meitou.Game.PlayerInterface");
        s_titleOpen = player is null ? null : AccessTools.Property(player, "TitleOpen");

        s_settings = settings;
        NativeLook.Hour = () =>
        {
            if (s_settings is { NativeLook: false }) return null;
            lock (s_gate) return s_pose is null ? null : s_picked?.Hour;
        };
        TitleFight.Scene = () =>
        {
            lock (s_gate) return s_pose is null || s_settings is { StageInScene: false } ? null : s_picked;
        };
        TitleBeep.Mode = () => s_settings?.BeepEgg ?? "1 in 100";
        TitleBeep.Restage = () => s_rebuild = true;
        s_screenType = screen;
        s_composition = screen is null ? null : AccessTools.Field(screen, "_titleComposition");
        try { if (NativeLook.Init(h, context.Log) is { } gone) context.Log("Native look OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Native look OFF: " + ex.Message); }
        try { if (TitleBeep.Init(h, context.Log) is { } gone) context.Log("Gigachad Beep OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Gigachad Beep OFF: " + ex.Message); }
        TitleDraws.Scene = () => { lock (s_gate) return s_pose is null ? null : s_picked; };
        try { if (TitleDraws.Init(h, context.Log) is { } gone) context.Log("Title draws (cut limbs, rotors, The Eye's vortex, the watchtower) OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Title draws OFF: " + ex.Message); }
        TitleMobs.Enabled = () => s_settings?.AmbientMobs ?? true;
        try { if (TitleMobs.Init(h, s_folder, context.Log) is { } gone) context.Log("Ambient creatures OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Ambient creatures OFF: " + ex.Message); }
        TitleCatLon.Mode = () => s_settings?.CatLonEgg ?? "1 in 100";
        try { if (TitleCatLon.Init(h, s_folder, context.Log) is { } gone) context.Log("Cat-Lon dance OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Cat-Lon dance OFF: " + ex.Message); }
        try { if (TitleFight.Init(h, s_folder, context.Log) is { } gone) context.Log("Regional fighters OFF: not found in this Meitou: " + gone); }
        catch (Exception ex) { context.Log("Regional fighters OFF: " + ex.Message); }

        context.AddUi(new TitlePickerUi());
        HookSetting(group, settings);
        context.Log($"Title scene picker ready: {s_scenes.Count} scenes (Meitou default + captured); title scene: {settings.TitleMode}; picked by hand: '{s_pickedName}'");
    }

    // The title calls TitleComposition.Place every frame while it shows (TitleScreen.ApplyTitleCamera), so a Place within the last
    // half second means the title is up. (PzaUi.Player is only captured from PlayerInterface.Steer, which does not run on the title.)
    static readonly System.Diagnostics.Stopwatch s_clock = System.Diagnostics.Stopwatch.StartNew();
    static long s_lastPlaceMs = -100000;
    static bool s_titleLogged;
    internal static bool OnTitle
    {
        get
        {
            bool on = s_clock.ElapsedMilliseconds - System.Threading.Interlocked.Read(ref s_lastPlaceMs) < 500;
            if (!on && PZA.MeitouUi.PzaUi.Player is { } p && s_titleOpen?.GetValue(p) is true) on = true;
            if (on && !s_titleLogged) { s_titleLogged = true; s_log("Title scene picker: title screen seen, button shown"); }
            return on;
        }
    }

    /// <summary>Re-reads captured-scenes.json (Meitou's own view first).</summary>
    internal static void Reload()
    {
        var list = new List<TitleScene> { new("Meitou default (Okran's Pride)", "") };
        try
        {
            string path = Path.Combine(s_folder, "captured-scenes.json");
            if (File.Exists(path))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                int n = 0;
                foreach (var e in doc.RootElement.EnumerateArray())
                {
                    n++;
                    string code = e.TryGetProperty("cameraCode", out var c) ? c.GetString() ?? "" : "";
                    if (code.Length == 0 || WorldCameraCode.Decode(code) is null) continue;
                    string spot = e.TryGetProperty("spotName", out var s) ? s.GetString() ?? "" : "";
                    string biome = e.TryGetProperty("biomeName", out var b) ? b.GetString() ?? "" : "";
                    string note = e.TryGetProperty("note", out var nt) ? nt.GetString() ?? "" : "";
                    string name = spot.Length > 0 ? spot : biome.Length > 0 ? biome : "Scene " + n;
                    if (note.Length > 0) name += " - " + note;
                    float? hour = e.TryGetProperty("hour", out var hr) && hr.ValueKind == JsonValueKind.Number && hr.GetDouble() is var hv
                        && hv >= 0 && hv < 24 ? (float)hv : null;
                    string id = e.TryGetProperty("biomeId", out var bi) ? bi.GetString() ?? "" : "";
                    list.Add(new TitleScene($"{n}. {name}", code, hour, id, biome, spot, ReadActors(e), n - 1));
                }
            }
        }
        catch (Exception ex) { s_log("Title scene picker: captured-scenes.json unreadable: " + ex.Message); }
        lock (s_gate)
        {
            s_scenes = list;
            // The picked scene again from the new file (its placed actors may have changed in the Scene Scouter).
            if (s_picked is { } old)
                s_picked = list.FirstOrDefault(x => x.Code == old.Code && x.FileIndex == old.FileIndex) ?? list.FirstOrDefault(x => x.Code == old.Code) ?? old;
            if (s_hand is { } hand)
                s_hand = list.FirstOrDefault(x => x.Code == hand.Code && x.FileIndex == hand.FileIndex) ?? list.FirstOrDefault(x => x.Code == hand.Code) ?? hand;
        }
    }

    /// <summary>Stages the title scene anew at its next frame (a placement changed).</summary>
    internal static void Restage() => s_rebuild = true;

    /// <summary>A scene's placed actors ("actors": { key: { x, y, z, yaw } }); null when it has none or they don't read.</summary>
    static Dictionary<string, ActorPlace>? ReadActors(JsonElement scene)
    {
        if (!scene.TryGetProperty("actors", out var actors) || actors.ValueKind != JsonValueKind.Object) return null;
        var result = new Dictionary<string, ActorPlace>(StringComparer.Ordinal);
        foreach (var a in actors.EnumerateObject())
        {
            static float F(JsonElement o, string k) => o.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetSingle() : float.NaN;
            if (a.Value.ValueKind != JsonValueKind.Object) continue;
            float x = F(a.Value, "x"), y = F(a.Value, "y"), z = F(a.Value, "z"), yaw = F(a.Value, "yaw");
            if (float.IsFinite(x) && float.IsFinite(z)) result[a.Name] = new ActorPlace(x, float.IsFinite(y) ? y : 0, z, float.IsFinite(yaw) ? yaw : 0);
        }
        return result.Count > 0 ? result : null;
    }

    /// <summary>The picked scene's placed actor <paramref name="key"/> (null: none, or Meitou's own view), its height re-read from the ground.</summary>
    internal static ActorPlace? PickedActor(string key)
    {
        TitleScene? scene;
        lock (s_gate) scene = s_pose is null ? null : s_picked;
        if (scene?.Actors is not { } actors || !actors.TryGetValue(key, out var place)) return null;
        return GroundAt(place.X, place.Z) is float y ? place with { Y = y } : place;
    }

    static object? s_titleHost;
    static FieldInfo? s_hostField, s_sceneField;
    static MethodInfo? s_groundAt;

    /// <summary>The ground height at (x, z) in the title's world; null before the title has shown.</summary>
    internal static float? GroundAt(float x, float z)
    {
        try
        {
            if (s_titleHost is null || s_sceneField?.GetValue(s_titleHost) is not { } world) return null;
            s_groundAt ??= AccessTools.Method(world.GetType(), "GroundAt", [typeof(float), typeof(float)]);
            return s_groundAt?.Invoke(world, [x, z]) is float y && float.IsFinite(y) ? y : null;
        }
        catch { return null; }
    }

    static MethodInfo? s_compPlace;

    /// <summary>The title's view as the title places it (TitleComposition.Place, which our postfix turns to the picked scene); null when missing.</summary>
    internal static WorldCamera? TitleView()
    {
        try
        {
            s_compPlace ??= typeof(WorldSession).Assembly.GetType("Meitou.Game.Title.TitleComposition") is { } comp
                ? AccessTools.Method(comp, "Place", [typeof(WorldCamera)]) : null;
            if (s_compPlace is null) return null;
            var view = new WorldCamera();
            s_compPlace.Invoke(null, [view]);
            return view;
        }
        catch { return null; }
    }

    /// <summary>
    /// 0.6.0 (user 2026-12-11: Beep and Cat-Lon stood where the wanderer stands): where a companion stands by the wanderer, under
    /// <paramref name="screen"/> (a 16:9 frame point, <see cref="RegionalMobs.BeepBeside"/> / <see cref="RegionalMobs.CatLonBeside"/>) on his
    /// level (the plateau he stands on), or on the ground there when he stands on the ground; turned to the camera. A point that lands too
    /// near him or too far (a ray along the plateau) falls back to 1.4 m beside him across the view.
    /// </summary>
    internal static (Vector3 At, float Yaw) BesideWanderer(Vector3 wanderer, Vector2 screen, WorldCamera? camera = null)
    {
        camera ??= TitleView();
        if (camera is null) return (wanderer + new Vector3(14, 0, 0), 0);
        var eye = camera.Eye;
        var forward = camera.Forward;
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        float half = MathF.Tan(camera.FieldOfView / 2);
        var ray = Vector3.Normalize(forward + right * ((screen.X * 2 - 1) * half * 16 / 9) + up * ((1 - screen.Y * 2) * half));
        float groundHere = GroundAt(wanderer.X, wanderer.Z) ?? wanderer.Y;
        bool onPlateau = wanderer.Y > groundHere + 2;
        Vector3 at;
        if (ray.Y < -1e-3f) at = eye + ray * ((wanderer.Y - eye.Y) / ray.Y);
        else at = wanderer + (right with { Y = 0 }) * 14;
        float gap = Vector2.Distance(new(at.X, at.Z), new(wanderer.X, wanderer.Z));
        if (gap < 6 || gap > 80)
        {
            var side = Vector3.Normalize(right with { Y = 0 }) * (screen.X >= 0.337f ? 14 : -14);
            at = wanderer + side;
        }
        at.Y = onPlateau ? wanderer.Y : GroundAt(at.X, at.Z) ?? wanderer.Y;
        return (at, MathF.Atan2(eye.X - at.X, eye.Z - at.Z));
    }

    // The wanderer where the player placed him (TitleComposition.Wanderer / WandererYaw, read by his draw, his flight and the ambush's stage).
    static void WandererPostfix(ref Vector3 __result)
    {
        if (PickedActor(ActorKeys.Wanderer) is { } w) __result = w.At;
    }

    static void WandererYawPostfix(ref float __result)
    {
        if (PickedActor(ActorKeys.Wanderer) is { } w) __result = w.Yaw;
    }

    // Settings > Mods > "Title screen scene": the title hides mod overlays, so this list is the way to pick on the title itself.
    static string[]? s_slots;
    static ScoutSettings? s_settings;
    static void HookSetting(ModSettingsGroup group, ScoutSettings settings)
    {
        s_settings = settings;
        var setting = group.Settings.FirstOrDefault(x => x.Key == nameof(ScoutSettings.TitleScene) || x.Label == "Title screen scene");
        if (setting?.Options is string[] slots)
        {
            s_slots = slots;
            var scenes = Scenes;
            for (int i = 0; i < slots.Length; i++)
                slots[i] = i < scenes.Count ? scenes[i].Name : $"({i}: no scene)";
            if (scenes.Count > slots.Length) s_log($"Title scene picker: {scenes.Count - slots.Length + 0} captured scene(s) beyond the list's {slots.Length} slots are left out");
            settings.TitleScene = PickedName;
            group.Changed += s =>
            {
                if (s.Key == nameof(ScoutSettings.TitleMode))
                {
                    ModeChanged();
                    return;
                }
                if (!ReferenceEquals(s, setting))
                {
                    if (s.Label.StartsWith("Stage the wanderer", StringComparison.Ordinal) || s.Label.StartsWith("Roadside fight", StringComparison.Ordinal)
                        || s.Label.StartsWith("Title easter egg", StringComparison.Ordinal)
                        || s.Label.StartsWith("Ambient creatures", StringComparison.Ordinal)) s_rebuild = true;
                    return;
                }
                int i = Array.IndexOf(slots, settings.TitleScene);
                var list = Scenes;
                if (i >= 0 && i < list.Count) PickByHand(list[i]);
            };
            s_log($"Title scene picker: Settings > Mods > 'Title screen scene' lists {Math.Min(scenes.Count, slots.Length)} scene(s)");
        }
        else s_log("Title scene picker: the settings list was not found; the picker shows only on the overlay");
    }

    /// <summary>
    /// 0.8.0: whether Settings > Mods > "Title scene" says "From my last save" (the default).
    /// </summary>
    static bool FromSave => s_settings?.TitleMode != AutoScene.ByHand;

    /// <summary>
    /// The scene picked by hand (Meitou's own view when null): kept in title-scene.txt, shown with "Pick by hand" and whenever the last save
    /// gives no scene.
    /// </summary>
    static TitleScene? s_hand;
    static ModSettingsGroup? s_group;

    /// <summary>
    /// A pick on the list or the title's overlay: kept as the hand pick, shown, and "Title scene" set to "Pick by hand" so it stays.
    /// </summary>
    internal static void PickByHand(TitleScene scene)
    {
        Pick(scene);
        if (!FromSave || s_settings is null) return;

        s_log("Title scene: picked by hand, so 'Title scene' is now 'Pick by hand'");
        PZA.MeitouUi.PzaSettings.Set(s_group, s_settings, nameof(ScoutSettings.TitleMode), AutoScene.ByHand);
    }

    /// <summary>
    /// "Title scene" changed: the last save's scene again, or the hand pick.
    /// </summary>
    static void ModeChanged()
    {
        s_log("Title scene: " + s_settings?.TitleMode);
        if (FromSave)
        {
            AutoScene.Retake();
            s_titleShownMs = -100000;   // find the Continue save again at the next title frame
            return;
        }

        ShowHand();
    }

    /// <summary>
    /// Shows the hand pick when another scene shows.
    /// </summary>
    static void ShowHand()
    {
        var hand = s_hand ?? Scenes[0];
        if (hand.Code != PickedCode) Pick(hand, save: false);
    }

    /// <summary>
    /// On the title's frame thread: the title came up (the Continue save looked up) and a finished read's scene shown.
    /// </summary>
    static void AutoStep(object host)
    {
        long now = s_clock.ElapsedMilliseconds;
        bool shown = now - s_lastApplyMs > 2000;
        s_lastApplyMs = now;
        if (!FromSave) return;

        if (shown || s_titleShownMs < 0)
        {
            s_titleShownMs = now;
            if (!AutoScene.OnTitleShown(host))
            {
                ShowHand();
                return;
            }
        }

        if (AutoScene.Take(Scenes, out bool fallback) is { } scene)
        {
            if (scene.Code != PickedCode) Pick(scene, save: false, hand: false);
        }
        else if (fallback) ShowHand();
    }

    static long s_lastApplyMs = -100000, s_titleShownMs = -100000;

    static void LoadPick()
    {
        try
        {
            if (!File.Exists(s_pickPath)) return;
            string code = File.ReadAllText(s_pickPath).Trim();
            var hit = s_scenes.FirstOrDefault(x => x.Code == code);
            if (hit is null) { if (code.Length > 0) s_log("Title scene picker: the kept scene is no longer captured; Meitou default"); return; }
            Pick(hit, save: false);
        }
        catch { }
    }

    internal static void Pick(TitleScene scene, bool save = true, bool hand = true)
    {
        string name = scene.Name, code = scene.Code;
        if (hand) s_hand = scene;
        var pose = code.Length == 0 ? null : WorldCameraCode.Decode(code);
        lock (s_gate) { s_pickedCode = code; s_pickedName = name; s_pose = pose; s_picked = pose is null ? null : scene; }
        s_placeLogged = 0;
        s_rebuild = true;
        NativeLook.Relog();
        if (save) try { File.WriteAllText(s_pickPath, code); } catch { }
        s_log($"Title scene{(hand ? "" : " (from the last save)")}: {name}{(code.Length > 0 ? " (" + code + ")" : "")}" +
            (pose is not null ? $" [{scene.BiomeName}; {(scene.Hour is { } h ? $"captured at {h:0.00} h" : "no captured hour")}]" : ""));
    }

    static MethodInfo? s_dispose;
    static volatile bool s_rebuild;
    static int s_rebuilds;

    static bool PosePrefix(ref WorldCameraCode.Pose __result)
    {
        if (s_settings is { StageInScene: false }) return true;
        WorldCameraCode.Pose? pose;
        lock (s_gate) pose = s_pose;
        if (pose is not { } p) return true;
        __result = p;
        return false;
    }

    static int s_fightsSkipped;
    static Type? s_screenType;
    static FieldInfo? s_composition;

    /// <summary>
    /// The roadside fight is about to be made (once per title scene): Beep's roll, and the fight left out of a picked scene when the setting
    /// says so; Beep then poses by the wanderer in a fight of his own.
    /// </summary>
    static bool StageBattlePrefix(object __instance)
    {
        bool beep = TitleBeep.Roll();
        TitleCatLon.Roll(TitleFight.Scene());
        TitleMobs.Reset(TitleFight.Scene());
        TitleFight.BeepAlone = null;
        if (s_settings is null || s_settings.FightInScene || !s_settings.StageInScene) return true;
        bool custom;
        lock (s_gate) custom = s_pose is not null;
        if (!custom) return true;
        // 0.7.0: a row staged always (Bast's war, Rebirth's Paladins beating the slaves) even with the setting off.
        if (TitleFight.Always(TitleFight.Scene()) is { } always)
        {
            if (s_fightsSkipped++ < 5) s_log($"Title scene picker: '{PickedName}' stages its fight always: {always}");
            return true;
        }
        if (beep && s_composition?.GetValue(__instance) is { } composition
            && AccessTools.Property(composition.GetType(), "Wanderer")?.GetValue(composition) is Vector3 at
            && AccessTools.Property(composition.GetType(), "WandererYaw")?.GetValue(composition) is float yaw)
        {
            TitleFight.BeepAlone = (at, yaw);
            return true;
        }
        if (s_fightsSkipped++ < 5) s_log($"Title scene picker: roadside fight left out of '{PickedName}' (setting off)");
        return false;
    }

    static void ApplyTitlePrefix(object __instance)
    {
        if (s_hostField?.GetValue(__instance) is { } host)
        {
            s_titleHost = host;
            try
            {
                AutoStep(host);
            }
            catch (Exception ex)
            {
                s_log("Title scene from the last save: " + ex.Message);
            }
        }
        if (!s_rebuild || s_dispose is null) return;
        s_rebuild = false;
        try
        {
            s_dispose.Invoke(__instance, null);
            if (s_rebuilds++ < 20) s_log($"Title scene picker: title scene rebuilt for '{PickedName}'");
        }
        catch (Exception ex) { s_log("Title scene picker: rebuild failed: " + ex.Message); }
    }

    static void PlacePostfix(WorldCamera camera)
    {
        System.Threading.Interlocked.Exchange(ref s_lastPlaceMs, s_clock.ElapsedMilliseconds);
        WorldCameraCode.Pose? pose;
        lock (s_gate) pose = s_pose;
        if (pose is not { } p) return;
        try
        {
            WorldCameraCode.Apply(p, camera);
            if (s_placeLogged++ == 0) s_log($"Title camera moved to '{s_pickedName}' (target {p.Target.X:0}, {p.Target.Z:0})");
        }
        catch (Exception ex) { if (s_placeLogged++ == 0) s_log("Title scene picker: " + ex.Message); }
    }

    internal static List<TitleScene> Scenes { get { lock (s_gate) return s_scenes; } }
    internal static string PickedCode { get { lock (s_gate) return s_pickedCode; } }
    internal static string PickedName { get { lock (s_gate) return s_pickedName; } }

    /// <summary>
    /// For "scout status": the title-scene mode, the scene now picked and the hand pick.
    /// </summary>
    internal static string StatusText() =>
        $"title scene: {s_settings?.TitleMode ?? AutoScene.FromSave}; showing '{PickedName}'; picked by hand: '{s_hand?.Name ?? "Meitou default"}'; "
        + $"{s_scenes.Count} scenes";
    internal static bool Open { get => s_open; set => s_open = value; }

    /// <summary>The picker on the title's overlay: a header button (opens / closes the list) and one button per scene.</summary>
    sealed class TitlePickerUi : IUiExtension
    {
        public string Id => "pza-scenescout-title";
        string _head = "", _row = "", _rowOn = "", _toggle = "", _pick = "";

        public void Register(UiRegistration r)
        {
            _head = r.RegisterStyle("head", new UiStyle { TextAlign = "Center", Background = new Vector4(0.16f, 0.15f, 0.13f, 0.85f),
                Hover = new Vector4(0.26f, 0.23f, 0.18f, 0.95f), Text = new Vector4(0.95f, 0.9f, 0.78f, 1), TextPadding = new UiInsets(6, 3, 6, 3) });
            _row = r.RegisterStyle("row", new UiStyle { TextAlign = "Left", Background = new Vector4(0.12f, 0.11f, 0.1f, 0.8f),
                Hover = new Vector4(0.26f, 0.23f, 0.18f, 0.95f), Text = new Vector4(0.9f, 0.9f, 0.86f, 1), TextPadding = new UiInsets(8, 2, 6, 2) });
            _rowOn = r.RegisterStyle("rowon", new UiStyle { TextAlign = "Left", Background = new Vector4(0.42f, 0.3f, 0.14f, 0.9f),
                Hover = new Vector4(0.5f, 0.36f, 0.17f, 0.95f), Text = new Vector4(1, 0.96f, 0.86f, 1), TextPadding = new UiInsets(8, 2, 6, 2) });
            _toggle = r.RegisterAction("toggle", _ =>
            {
                Open = !Open;
                if (Open) Reload();
            });
            _pick = r.RegisterAction("pick", ctx =>
            {
                if (!int.TryParse(ctx.Argument, out int i)) return;
                var list = Scenes;
                if (i >= 0 && i < list.Count) PickByHand(list[i]);
            });
            string control = r.RegisterControl("picker", Build);
            r.Contribute(UiSlots.Overlay, c => c.CreateControl(control));
        }

        UiNode Build(UiFrameContext c)
        {
            var root = new UiNode(Id + ".root") { Placement = UiPlacement.Fill, Pickable = false };
            if (!OnTitle) return root;
            float k = Math.Clamp(MathF.Round(c.Viewport.Height / 1080f * 4) / 4, 1, 3);
            float w = MathF.Round(340 * k), h = MathF.Round(26 * k), gap = MathF.Round(2 * k), margin = MathF.Round(16 * k);
            float x = c.Viewport.Width - w - margin;
            var list = Scenes;
            int rows = Open ? list.Count : 0;
            float y = c.Viewport.Height - margin - h - rows * (h + gap);
            root.Children.Add(new UiNode(Id + ".head", UiNodeKind.Button)
            {
                Style = _head, Action = _toggle,
                Text = (Open ? "v " : "^ ") + "Title scene: " + PickedName,
                Placement = new UiPlacement(w, h, x, y),
            });
            string picked = PickedCode;
            for (int i = 0; i < rows; i++)
            {
                y += h + gap;
                root.Children.Add(new UiNode(Id + ".r" + i, UiNodeKind.Button)
                {
                    Style = list[i].Code == picked ? _rowOn : _row, Action = _pick, Argument = i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Text = list[i].Name, Placement = new UiPlacement(w, h, x, y),
                });
            }
            return root;
        }
    }
}
