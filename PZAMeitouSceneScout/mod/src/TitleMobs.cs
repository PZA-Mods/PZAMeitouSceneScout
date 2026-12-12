// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Ambient creatures in a picked title scene (setting "Ambient creatures in picked scenes", on by default): the region's own animals and people
// from regional-mobs.json (Leviathan Coast: sleeping Leviathans and grazing Garru; Arach: Skin Spiders; Fog Islands: Fogmen...), drawn as extras
// beside the staged scene, not in any world, as Meitou's TitleComposition draws its wanderer: a postfix on TitleScreen.FillTitleCharacters adds a
// draw instance per creature, its look as the game makes it (PopulationData.Appearances: an animal's species look), playing a clip of its own
// skeleton (an animal's rig takes the skeleton's animation names: SkeletonRig.Layer(.., animal: true)) on a loop, each at its own phase.
// Where: the ground under screen points spread over the middle and right of the frame (TitleComposition.GroundUnder, the title's own ground ray),
// clear of the menu, the wanderer and the roadside fight; each point moves up the frame (further off) until its ground is at least the group's
// minimum distance from the camera (Leviathans 90 m), so big ones never reach the near plane. A point whose ray misses the ground is dropped.
// Meitou's own view gets none.
// Never blocks the title (0.5.1, user 2026-12-11: the title hung at 99%): Meitou's loading cover waits until every drawn character's look is
// prepared (CharacterRenderer.ContentPending), so the creatures join the draw list only once the cover has lifted (SceneTransitions.Warming
// seen on, then off; without that field, 30 s after the first title frame), and a creature whose look is still not prepared 20 s after it
// joined is left out for this scene with a log line naming it.
// 0.6.0 (user 2026-12-11): scenes that live. Movers walk paths computed from the title clock each frame (no world runs them): "cross" runs
// across the frame and round again (Weak Thralls at the Tower of Abuse), "comego" walks between the meeting point and off-screen with pauses
// (the Hub's outlaws and drifters at the bar's door), "wander" a small loop (Shark's Swampers); each frame's ground height comes from the
// world's GroundAt. A "corpse" lies (sleeponfloor) with "feeding" creatures round it facing it (Blood Spiders eating a Red Sabre in the swamp);
// "chat" stands in pairs facing each other; a "brawl" puts side a against side b at the meeting point, swaying out into the street. The
// meeting point ("anchor": "bar") is the street side of the nearest building whose interior is a bar (the world's level data, read through
// the title's WorldScene.Objects.Levels), when it shows in the frame; else the ground under the frame's middle right; a "Meeting point"
// placed in the Scene Scouter wins. Each member gets its own look (its own face and kit). At most 14 extras per scene.
// 0.7.0 (user 2026-12-11): looks made and fetched at the scene's first title frame and drawn under the loading cover (at the view's target,
// hidden by it) for at most 20 s, so the cover waits for them and they show with the scene (the Hub's brawl came in 5 s late: its looks were
// only drawn once the cover was down); groups "around" "buildings" stand by the
// buildings in the frame (Vain's Hivers by their huts) and "gates" two by each gate, facing out (Samurai at Catun's gates); a corpse with
// "sever" lies without that limb and the cut limb lies by the first creature feeding on it (TitleDraws, the debris renderer).
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.World;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation.Population;

namespace PZA.SceneScout.Meitou;

static class TitleMobs
{
    static Action<string> s_log = _ => { };
    static string s_tablePath = "";
    static FieldInfo? s_composition;
    static FieldInfo? s_host, s_popData, s_rigs, s_camera, s_scene, s_transitions, s_warming;
    static PropertyInfo? s_activeChars;
    static MethodInfo? s_isPrepared, s_prefetch;
    static bool s_prefetched;
    static float s_firstFill = -1, s_joined = -1, s_diagAt = -1;
    static bool s_sawWarming;
    static bool[]? s_dropped;
    const float NoFlagWait = 10, PrepareLimit = 20;
    static MethodInfo? s_groundUnder, s_groundAt;
    static float s_drawReach = 8;
    internal static Func<bool> Enabled = () => true;

    /// <summary>Whether this scene's creatures have joined the title (the loading cover is down, the view at the picked scene).</summary>
    internal static bool Joined => s_joined >= 0;

    /// <summary>A clip step: its layers (name, length), played together.</summary>
    sealed record Clips((string Name, float Length)[][] Steps)
    {
        public float[] Lengths { get; } = [.. Steps.Select(s => s.Max(l => l.Length))];
    }

    /// <summary>One drawn extra: its look, its clips, where it stands (or the path it walks) and its phase.</summary>
    sealed class Extra
    {
        public required CharacterAppearance Look;
        public required Clips Still;
        public Clips? Moving;
        public required string Label;
        public Vector3 At;
        public float Yaw;
        public float Phase;
        public float Scale = 1;
        /// <summary>Its path (null: stands at <see cref="At"/>): where it is at a time, its facing and whether it walks.</summary>
        public Func<float, (Vector2 At, float Yaw, bool Moving)>? Path;
        public Vector3 Drawn;
    }

    static TitleScene? s_for;
    static List<Extra>? s_staged;
    /// <summary>0.7.0: the scene's looks, made and fetched at its first title frame, by (creature, slot).</summary>
    static readonly Dictionary<(string Name, int Slot), CharacterAppearance?> s_looks = [];
    static bool s_warmed;
    static float s_allBuiltAt = -1;
    static Func<float, float, float>? s_ground;
    static readonly Stopwatch s_clock = Stopwatch.StartNew();

    internal static string? Init(Harmony h, string folder, Action<string> log)
    {
        s_log = log;
        s_tablePath = Path.Combine(folder, RegionalMobs.FileName);
        RegionalMobs.Load(s_tablePath, log);   // writes the defaults for the player to edit (and upgrades an older table)
        var (fill, missing) = Resolve();
        if (missing is not null) return missing;
        h.Patch(fill, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleMobs), nameof(FillPostfix))));
        return null;
    }

    /// <summary>The members the hook needs (the offline check calls it too).</summary>
    internal static (MethodInfo? Fill, string? Missing) Resolve()
    {
        var game = typeof(global::Meitou.Game.Host.WorldSession).Assembly;
        var screen = game.GetType("Meitou.Game.Title.TitleScreen");
        var hostType = game.GetType("Meitou.Game.GameHost");
        var comp = game.GetType("Meitou.Game.Title.TitleComposition");
        var battle = game.GetType("Meitou.Game.Title.TitleBattle");
        if (screen is null || hostType is null || comp is null) return (null, "TitleScreen / GameHost / TitleComposition");
        var fill = AccessTools.Method(screen, "FillTitleCharacters", [typeof(CharacterDrawList)]);
        s_host = AccessTools.GetDeclaredFields(screen).FirstOrDefault(f => !f.IsStatic && f.FieldType == hostType);
        s_composition = AccessTools.Field(screen, "_titleComposition");   // optional: the wanderer, for groups on his level
        s_popData = AccessTools.Field(hostType, "PopData");
        s_rigs = AccessTools.Field(hostType, "CharacterRigs");
        s_camera = AccessTools.Field(hostType, "Camera");
        s_scene = AccessTools.Field(hostType, "Scene");
        s_groundAt = s_scene is null ? null : AccessTools.Method(s_scene.FieldType, "GroundAt", [typeof(float), typeof(float)]);
        s_groundUnder = AccessTools.Method(comp, "GroundUnder", [typeof(WorldCamera), typeof(Vector2), typeof(Func<float, float, float>)]);
        // Optional: only used to keep the creatures from holding the loading cover (missing = the fallback wait).
        s_transitions = AccessTools.Field(hostType, "Transitions");
        s_warming = s_transitions is null ? null : AccessTools.Field(s_transitions.FieldType, "Warming");
        s_activeChars = AccessTools.Property(hostType, "ActiveCharacters");
        s_isPrepared = s_activeChars is null ? null : AccessTools.Method(s_activeChars.PropertyType, "IsPrepared", [typeof(CharacterAppearance)]);
        s_prefetch = s_activeChars is null ? null : AccessTools.Method(s_activeChars.PropertyType, "Prefetch", [typeof(CharacterAppearance)]);
        if (battle is not null && AccessTools.Field(battle, "DrawReach") is { IsLiteral: true } reach && reach.GetRawConstantValue() is float r) s_drawReach = r;
        if (fill is null || s_host is null || s_popData is null || s_rigs is null || s_camera is null || s_groundAt is null || s_groundUnder is null)
            return (null, "TitleScreen.FillTitleCharacters / host / GameHost.PopData, CharacterRigs, Camera, Scene.GroundAt / TitleComposition.GroundUnder");
        return (fill, null);
    }

    /// <summary>The level data behind the title's world (WorldScene.Objects.Levels), for the bars; null when this Meitou hides it.</summary>
    internal static WorldLevelData? Levels(object? world)
    {
        if (world is null) return null;
        var objects = world.GetType().GetField("Objects", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(world);
        return objects?.GetType().GetProperty("Levels", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(objects) as WorldLevelData;
    }

    /// <summary>A new title scene is being built: its creatures are staged at its first drawn frame.</summary>
    internal static void Reset(TitleScene? scene)
    {
        s_for = Enabled() ? scene : null;
        s_firstFill = s_joined = s_diagAt = -1;
        s_sawWarming = false;
        s_prefetched = false;
        s_dropped = null;
        s_staged = null;
        s_looks.Clear();
        s_town = null;
        s_warmed = false;
        s_allBuiltAt = -1;
        TitleDraws.SetLimbs("mobs", null);
    }

    /// <summary>The look of member <paramref name="slot"/> of a group (made once per scene: <see cref="Warm"/> makes them early); its limbs cut as the
    /// group says.</summary>
    static CharacterAppearance? LookOf(PopulationData data, MobGroup group, string name, global::Meitou.Data.GameRecord record, int slot)
    {
        if (s_looks.TryGetValue((name, slot), out var known)) return known;
        var look = data.Appearances?.Create(record.StringId, null, 4242 + slot);
        if (look is not null && group.Severed.Length > 0) look = TitleLooks.Cut(data, look, group.Severed);
        return s_looks[(name, slot)] = look;
    }

    /// <summary>
    /// 0.7.0: every look the scene's row can draw (each alternative of each member), made and fetched urgently at the scene's first title frame,
    /// under the loading cover; the placing waits for the cover as before. Logged with the time.
    /// </summary>
    static void Warm(object host, TitleScene scene, float now)
    {
        s_warmed = true;
        if (s_popData!.GetValue(host) is not PopulationData data) return;
        var rules = RegionalMobs.Load(s_tablePath, s_log);
        if (RegionalMobs.Choose(rules, scene.BiomeId, scene.BiomeName, scene.SpotName, TownOf(host, data.Db, scene)) is not { } rule) return;
        var chars = s_activeChars?.GetValue(host);
        int slot = 0, made = 0;
        foreach (var group in rule.Mobs)
        {
            for (int k = 0; k < group.Count; k++, slot++)
                foreach (var name in group.Creatures)
                    if (Creature(data.Db, name) is { } record && LookOf(data, group, name, record, slot) is { } look)
                    {
                        made++;
                        if (chars is not null) s_prefetch?.Invoke(chars, [look]);
                    }
        }
        s_log($"Ambient creatures: {made} look(s) for '{scene.Name}' made and fetched at the first title frame (t=0 s), before the loading cover lifts");
    }

    /// <summary>The CHARACTER or ANIMAL_CHARACTER record of that English name (animals first), or null.</summary>
    internal static global::Meitou.Data.GameRecord? Creature(global::Meitou.Data.GameDatabase db, string name) =>
        db.OfType(FcsRecordType.AnimalCharacter).FirstOrDefault(r => r.BaseName == name)
        ?? db.OfType(FcsRecordType.Character).FirstOrDefault(r => r.BaseName == name);

    static void FillPostfix(object __instance, CharacterDrawList list)
    {
        if (s_for is not { } scene) return;
        try
        {
            var host = s_host!.GetValue(__instance);
            if (host is null) return;
            float now = (float)s_clock.Elapsed.TotalSeconds;
            if (s_firstFill < 0) s_firstFill = now;
            if (!s_warmed) Warm(host, scene, now);
            if (!CoverLifted(host, now))
            {
                // 0.7.0: under the loading cover the scene's looks are drawn at the view's target (hidden by the cover), so the renderer builds
                // them and the cover waits for them: they show with the scene, not seconds after it (the Hub's brawl). At most PrepareLimit
                // seconds, so a look that never builds can't hold the cover (the 0.5.1 hang); never culled as tiny (FullRateAnimation).
                if (now - s_firstFill < PrepareLimit && WorldCameraCode.Decode(scene.Code) is { } pose)
                {
                    int w = 0;
                    foreach (var look in s_looks.Values)
                        if (look is not null)
                            list.Add(new CharacterInstance(long.MinValue + 200 + w++, look, pose.Target, 0, [])
                                { DrawDistanceScale = s_drawReach, FullRateAnimation = true });
                }
                return;
            }   // never part of what the loading cover waits for
            // 0.5.2: placed once the cover is down, so the title camera already looks at the picked scene (0.4.0-0.5.1 placed them at the first
            // title frame, from Meitou's default title camera: 15.8 km from the picked scene, never built, never seen).
            if (s_staged is null)
            {
                Vector3? wanderer = s_composition?.GetValue(__instance) is { } comp
                    && comp.GetType().GetProperty("Wanderer")?.GetValue(comp) is Vector3 w ? w : null;
                s_staged = Stage(host, scene, wanderer);
                s_dropped = new bool[s_staged.Count];
            }
            // 0.5.2: the title's own characters are fetched urgently once (TitleScreen.EnsureTitleScene: CharacterRenderer.Prefetch); ours too.
            if (!s_prefetched && s_prefetch is not null && s_activeChars?.GetValue(host) is { } chars0)
            {
                s_prefetched = true;
                foreach (var e0 in s_staged) s_prefetch.Invoke(chars0, [e0.Look]);
            }
            if (s_joined < 0) { s_joined = now; s_log($"Ambient creatures: the loading cover lifted; {s_staged.Count} creature(s) join the title"); }
            if (now - s_joined > PrepareLimit) DropUnprepared(host);
            for (int i = 0; i < s_staged.Count; i++)
            {
                if (s_dropped![i]) continue;
                var e = s_staged[i];
                float t = now + e.Phase;
                var at = e.At;
                float yaw = e.Yaw;
                var clips = e.Still;
                if (e.Path is { } path)
                {
                    var (p, y, moving) = path(now);
                    float gy = s_ground?.Invoke(p.X, p.Y) ?? e.At.Y;
                    at = new Vector3(p.X, float.IsFinite(gy) ? gy : e.At.Y, p.Y);
                    yaw = y;
                    if (moving && e.Moving is { } m) clips = m;
                }
                e.Drawn = at;
                list.Add(new CharacterInstance(long.MinValue + 200 + i, e.Look, at, yaw, Poses(clips, t))
                {
                    Scale = e.Scale,
                    DrawDistanceScale = s_drawReach,
                    // 0.5.2: Meitou culls a far, small character as "tiny" before building its look (CharacterRenderer.CullTiny) while the title's
                    // loading cover still counts that look as wanted (ContentPending): a never-built Landbat held the title at 99% for good.
                    // A full-rate character is never culled as tiny, so its look is built.
                    FullRateAnimation = true,
                });
            }
            if (now - s_diagAt >= 5) { s_diagAt = now; Diag(host, now); }
        }
        catch (Exception ex)
        {
            s_for = null;
            s_log("Ambient creatures stopped: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    /// <summary>The poses of a clip set at time <paramref name="t"/>: the step playing then, each of its layers at full weight.</summary>
    static CharacterPose[] Poses(Clips clips, float t)
    {
        var (step, local) = RegionalMobs.StepAt(clips.Lengths, t);
        var layers = clips.Steps[step];
        var poses = new CharacterPose[layers.Length];
        for (int k = 0; k < layers.Length; k++)
        {
            float len = layers[k].Length;
            poses[k] = new CharacterPose(layers[k].Name, len > 0 ? local % len : 0, 1);
        }
        return poses;
    }

    /// <summary>True once Meitou's loading cover is down (SceneTransitions.Warming false), or NoFlagWait seconds after the first title frame
    /// when that field is not there.</summary>
    static bool CoverLifted(object host, float now)
    {
        // Warming only turns on a little after the title starts drawing (0.5.1 took the early false for "lifted"): lifted = seen on, then off.
        if (s_transitions?.GetValue(host) is { } tr && s_warming is not null)
        {
            bool warming = s_warming.GetValue(tr) is true;
            if (warming) s_sawWarming = true;
            if (s_sawWarming) return !warming;
        }
        return now - s_firstFill >= NoFlagWait * 3;
    }

    /// <summary>One line every 5 s: the cover flag, whether the creatures joined, and each one's look state and distance now.</summary>
    static void Diag(object host, float now)
    {
        if (s_staged is null) return;
        object? chars = s_activeChars?.GetValue(host);
        string warming = s_transitions?.GetValue(host) is { } tr && s_warming is not null ? (s_warming.GetValue(tr) is true ? "on" : "off") : "n/a";
        var looks = new List<string>();
        var cam = s_camera?.GetValue(host) as WorldCamera;
        for (int i = 0; i < s_staged.Count; i++)
        {
            var e = s_staged[i];
            string prep = chars is null || s_isPrepared is null ? "?" : s_isPrepared.Invoke(chars, [e.Look]) is true ? "built" : "not built";
            string dist = cam is not null ? $" {Vector3.Distance(cam.Eye, e.Drawn) / 10:0}m" : "";
            string scr = cam is not null && Placing.ToScreen(e.Drawn, cam.Eye, cam.Forward, cam.FieldOfView, 16f / 9) is { } s ? $" @{s.X:0.00},{s.Y:0.00}" : "";
            looks.Add($"{i + 1}:{e.Label} {prep}{dist}{scr}{(s_dropped is { } d && d[i] ? "(out)" : "")}");
        }
        object? pending = chars?.GetType().GetProperty("ContentPending")?.GetValue(chars);
        if (s_allBuiltAt < 0 && chars is not null && s_isPrepared is not null && s_staged.Count > 0
            && s_staged.All(e => s_isPrepared.Invoke(chars, [e.Look]) is true))
        {
            s_allBuiltAt = now;
            s_log($"Ambient creatures: all {s_staged.Count} look(s) built by t={now - s_firstFill:0} s ({(s_joined >= 0 ? $"{now - s_joined:0} s after joining" : "before joining")})");
        }
        s_log($"Ambient creatures diag t={now - s_firstFill:0}s: cover warming={warming} seen-on={s_sawWarming} joined={(s_joined >= 0 ? $"{now - s_joined:0}s ago" : "no")} "
            + $"renderer={(chars is null ? "none" : "ok")} contentPending={pending ?? "?"} [{string.Join(", ", looks)}]");
    }

    /// <summary>Leaves out, for this scene, every creature whose look the character renderer has still not prepared (logged once each).</summary>
    static void DropUnprepared(object host)
    {
        if (s_staged is null || s_dropped is null || s_isPrepared is null || s_activeChars?.GetValue(host) is not { } chars) return;
        for (int i = 0; i < s_staged.Count; i++)
        {
            if (s_dropped[i] || s_isPrepared.Invoke(chars, [s_staged[i].Look]) is true) continue;
            s_dropped[i] = true;
            s_log($"Ambient creatures: creature {i + 1} ({s_staged[i].Label}) still not loaded {PrepareLimit:0} s after it joined; left out of this scene");
        }
    }

    /// <summary>A clip spec resolved on a rig: the steps whose every layer it has (names it lacks go to <paramref name="missing"/>); null: none.</summary>
    static Clips? Resolve(SkeletonRig? rig, global::Meitou.Data.GameDatabase db, string spec, bool animal, List<string> missing)
    {
        if (rig is null || spec.Trim().Length == 0) return null;
        var steps = new List<(string, float)[]>();
        foreach (var step in RegionalMobs.Steps(spec))
        {
            var layers = new List<(string, float)>();
            foreach (var name in step)
            {
                if (rig.Layer(db, name, animal) is not { } layer) { missing.Add(name); layers.Clear(); break; }
                layers.Add((name, layer.Clip.Length));
            }
            if (layers.Count > 0) steps.Add([.. layers]);
        }
        return steps.Count == 0 ? null : new Clips([.. steps]);
    }

    static MethodInfo? s_floorAt, s_featureBelow;
    static readonly Func<string, int> s_groundFloor = _ => 0;

    /// <summary>
    /// 0.6.0: what people stand on at (x, z): the terrain, or a building's ground floor or a map feature's top above it (at most 6 m up), as
    /// the game's object space knows them (GameHost.ObjectSpace: FloorHeightAt, FeatureHeightBelow). The Hub's plaza and Shark's boardwalks lie
    /// over the terrain: on the bare terrain their people stood under the floor, unseen (headless check 2026-12-11). The terrain alone when
    /// this Meitou hides the object space.
    /// </summary>
    static Func<float, float, float> Surface(object host, Func<float, float, float> terrain)
    {
        try
        {
            var space = host.GetType().GetProperty("ObjectSpace", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(host);
            if (space is null) { s_log("Ambient creatures: no object space; people stand on the bare terrain"); return terrain; }
            var t = space.GetType();
            s_floorAt = AccessTools.Method(t, "FloorHeightAt", [typeof(float), typeof(float), typeof(Func<string, int>)]);
            s_featureBelow = AccessTools.Method(t, "FeatureHeightBelow", [typeof(float), typeof(float), typeof(float)]);
            if (s_floorAt is null && s_featureBelow is null) return terrain;
            return (x, z) =>
            {
                float g = terrain(x, z), best = g, top = g + 60;
                if (s_floorAt?.Invoke(space, [x, z, s_groundFloor]) is float f && f > best && f <= top) best = f;
                if (s_featureBelow?.Invoke(space, [x, z, top]) is float h && h > best && h <= top) best = h;
                return best;
            };
        }
        catch (Exception ex) { s_log("Ambient creatures: object space unreadable (" + ex.Message + "); bare terrain"); return terrain; }
    }

    static readonly Regex s_barLayout = new(@"\bbar\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// The street side of the nearest bar (a building whose interior layout is a bar) within 150 m of <paramref name="target"/>: its centre moved
    /// 6 m toward the camera. Null when the level data is not reachable or no bar is near.
    /// </summary>
    internal static (Vector2 Door, Vector2 Centre, string Name)? NearestBar(WorldLevelData levels, global::Meitou.Data.GameDatabase db, Vector2 target, Vector2 eye)
    {
        (Vector2, Vector2, string)? best = null;
        float bestD = 1500;
        foreach (var b in levels.Buildings())
        {
            var c = new Vector2(b.Position.X, b.Position.Z);
            float d = Vector2.Distance(c, target);
            if (d >= bestD || b.StateId is null) continue;
            var state = levels.Zones.GetValueOrDefault(b.Zone)?.Records.GetValueOrDefault(b.StateId);
            if (!s_barLayout.IsMatch(b.LayoutName(state, false))) continue;
            var toEye = eye - c;
            var door = c + (toEye.LengthSquared() > 1 ? Vector2.Normalize(toEye) : Vector2.UnitX) * 60;
            bestD = d;
            best = (door, c, db.Records.GetValueOrDefault(b.BuildingId)?.BaseName ?? b.BuildingId);
        }
        return best;
    }

    static List<Extra> Stage(object host, TitleScene scene, Vector3? wanderer)
    {
        var staged = new List<Extra>();
        if (s_popData!.GetValue(host) is not PopulationData data || s_rigs!.GetValue(host) is not CharacterRigs rigs
            || s_camera!.GetValue(host) is not WorldCamera camera || s_scene!.GetValue(host) is not { } world) return staged;
        var terrain = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>), world, s_groundAt!);
        var ground = Surface(host, terrain);
        s_ground = ground;

        var rules = RegionalMobs.Load(s_tablePath, s_log);
        if (RegionalMobs.Choose(rules, scene.BiomeId, scene.BiomeName, scene.SpotName, TownOf(host, data.Db, scene)) is not { } rule)
        {
            s_log($"Ambient creatures: no row for '{scene.Name}' [{scene.BiomeName}]");
            return staged;
        }

        var eye = camera.Eye;
        var eye2 = new Vector2(eye.X, eye.Z);
        var fwd3 = camera.Forward with { Y = 0 };
        var fwd = fwd3.LengthSquared() > 1e-6f ? Vector2.Normalize(new Vector2(fwd3.X, fwd3.Z)) : Vector2.UnitY;
        var right = new Vector2(-fwd.Y, fwd.X);   // the screen's right on the ground: Cross(forward, up)
        float halfAcross = MathF.Tan(camera.FieldOfView / 2) * 16 / 9;   // half the frame's width per unit of depth
        var rng = new Random(scene.Code.GetHashCode());
        var said = new List<string>();

        // The meeting point (for comers and goers and the brawl).
        Vector3? anchor = null;
        string anchorFrom = "";
        if (rule.UsesAnchor)
        {
            if (TitleSwitcher.PickedActor(ActorKeys.Anchor) is { } pin) { anchor = pin.At; anchorFrom = "placed by hand"; }
            else if (rule.Anchor.Trim().Equals("bar", StringComparison.OrdinalIgnoreCase))
            {
                var levels = Levels(world);
                var target = WorldCameraCode.Decode(scene.Code) is { } pose ? new Vector2(pose.Target.X, pose.Target.Z) : eye2 + fwd * 300;
                if (levels is null) anchorFrom = "the level data is not reachable";
                else if (NearestBar(levels, data.Db, target, eye2) is not { } bar) anchorFrom = "no bar within 150 m";
                else
                {
                    var door = new Vector3(bar.Door.X, ground(bar.Door.X, bar.Door.Y), bar.Door.Y);
                    var scr = Placing.ToScreen(door, eye, camera.Forward, camera.FieldOfView, 16f / 9);
                    float dist = Vector3.Distance(eye, door);
                    if (scr is { } s && s.X > 0.1f && s.X < 0.97f && s.Y > 0.25f && s.Y < 0.92f && dist > 100 && dist < 2500)
                    {
                        // In the frame: out along the street to the right until it is clear of the menu and the wanderer (x >= 0.45), at most 25 m.
                        var at = door;
                        int steps = 0;
                        while (steps < 50 && Placing.ToScreen(at, eye, camera.Forward, camera.FieldOfView, 16f / 9) is { X: < 0.45f })
                        {
                            steps++;
                            var p2 = new Vector2(at.X, at.Z) + right * 5;
                            at = new Vector3(p2.X, ground(p2.X, p2.Y), p2.Y);
                        }
                        var shown = Placing.ToScreen(at, eye, camera.Forward, camera.FieldOfView, 16f / 9) ?? s;
                        anchor = at;
                        anchorFrom = $"the {bar.Name}'s door (a bar, {dist / 10:0} m off, at {s.X:0.00},{s.Y:0.00})"
                            + (steps > 0 ? $", {steps * 0.5f:0.0} m along the street to {shown.X:0.00},{shown.Y:0.00}" : "");
                    }
                    else anchorFrom = $"the {bar.Name} (a bar) is out of the frame ({(scr is { } o ? $"{o.X:0.00},{o.Y:0.00}" : "behind")}, {dist / 10:0} m)";
                }
            }
            if (anchor is null)
            {
                var p = Place(camera, ground, RegionalMobs.AnchorOnScreen.X, 140, [], RegionalMobs.AnchorOnScreen.Y);
                if (p is { } a) { anchor = a; anchorFrom = (anchorFrom.Length > 0 ? anchorFrom + "; " : "") + "the ground under the frame's middle right"; }
            }
            s_log($"Ambient creatures: meeting point for '{scene.Name}': {(anchor is { } m ? $"({m.X:0}, {m.Z:0}), " : "none, ")}{anchorFrom}");
        }

        int columnsWanted = rule.Mobs.Where(m => m.UsesColumns && m.Area is null).Sum(m => m.KindName == "chat" ? (m.Count + 1) / 2 : m.Count);
        var area = RegionalMobs.AreaOf(rule);
        var columns = RegionalMobs.ScreenColumns(columnsWanted, area.Left, area.Right);
        int column = 0, slot = 0;
        Vector3? corpse = null;
        (GameRecord? Race, int[] Slots, Vector3 At)? cut = null;   // the corpse's cut limbs, laid by its first feeder
        var limbs = new List<global::Meitou.Game.Rendering.Objects.DebrisPiece>();
        BuildingPlaces? places = null;
        Vector2? approach = null;   // 0.7.1: the open ground on a far gate's approach
        int brawlPairs = rule.Mobs.Where(m => m.KindName == "brawl").Select(m => m.Count).DefaultIfEmpty(0).Max();
        var toEyeAnchor = anchor is { } an0 ? eye2 - new Vector2(an0.X, an0.Z) : -fwd;
        var street = toEyeAnchor.LengthSquared() > 1 ? Vector2.Normalize(toEyeAnchor) : -fwd;   // out of the door, toward the camera

        foreach (var group in rule.Mobs)
        {
            var names = group.Creatures;
            if (names.Length == 0 || group.Count <= 0) continue;
            string kind = group.KindName, move = group.MoveKind;
            int placed = 0, pinned = 0;
            var notes = new List<string>();
            int groupColumns = group.UsesColumns ? (kind == "chat" ? (group.Count + 1) / 2 : group.Count) : 0;
            // A group with its own area spreads over that; the others share the row's.
            var gArea = group.Area is null ? area : RegionalMobs.AreaOf(group.Area);
            var gColumns = group.Area is null ? columns : RegionalMobs.ScreenColumns(groupColumns, gArea.Left, gArea.Right);
            int firstColumn = group.Area is null ? column : 0;
            if (group.Area is null) column += groupColumns;
            if ((group.UsesAnchor || kind == "brawl") && anchor is null) { said.Add($"{group.Creature} {group.Doing}: no meeting point"); slot += group.Count; continue; }
            if (kind == "feeding" && corpse is null) { said.Add($"{group.Creature} {group.Doing}: no corpse to feed on"); slot += group.Count; continue; }

            Extra? pairFirst = null;
            float? levelY = null;   // a chat pair's first, whom the second faces
            for (int k = 0; k < group.Count; k++, slot++)
            {
                if (staged.Count >= RegionalMobs.MaxExtras) { notes.Add($"capped at {RegionalMobs.MaxExtras} extras"); break; }
                string name = names[names.Length == 1 ? 0 : rng.Next(names.Length)];
                if (Creature(data.Db, name) is not { } record) { notes.Add($"no '{name}' in the game"); continue; }
                var look = LookOf(data, group, name, record, slot);
                if (look is null) { notes.Add($"no look for '{name}'"); continue; }
                bool animal = look.Animal is not null;
                var rig = rigs.For(look)?.Rig;
                var missing = new List<string>();
                var still = Resolve(rig, data.Db, group.Clip, animal, missing) ?? Resolve(rig, data.Db, group.FallbackClip, animal, missing);
                if (still is null) { notes.Add($"'{name}' has none of the clips {string.Join(", ", missing.Distinct())}"); continue; }
                var moving = move == "still" ? null : Resolve(rig, data.Db, group.MoveClip, animal, missing);
                if (missing.Count > 0) notes.Add($"'{name}' lacks {string.Join(", ", missing.Distinct())}");
                float phase = (float)rng.NextDouble() * 20;
                // 0.6.0: an animal is drawn at its species' own size for its age (Meitou's WorldPublish: AnimalData.Scale(age)); a grown one, 0.85-1.0
                // of the way from young to full size. 0.4-0.5 drew every animal at 1, so Blood Spiders stood far over a person (user 2026-12-11).
                float size = global::Meitou.Data.Gameplay.Bodies.AnimalData.From(record) is { } species ? species.Scale(0.85f + 0.15f * (float)rng.NextDouble()) : 1f;
                var e = new Extra { Look = look, Still = still, Moving = moving, Label = name, Scale = group.Scale * size, Phase = phase };

                var pin = TitleSwitcher.PickedActor(ActorKeys.Mob(group.Creature, k));
                Vector3 at;
                float yaw = (float)(rng.NextDouble() * MathF.Tau);
                if (kind == "feeding")
                {
                    // Round the corpse on its far side and flanks (none between it and the camera, so it shows), facing it.
                    var c = corpse!.Value;
                    float r = group.Radius > 0 ? group.Radius : 11;
                    var away = new Vector2(c.X, c.Z) - eye2;
                    float baseAng = MathF.Atan2(away.X, away.Y);
                    float ang = baseAng + (k - (group.Count - 1) / 2f) * 1.25f + (float)(rng.NextDouble() - 0.5) * 0.3f;
                    var p2 = new Vector2(c.X, c.Z) + new Vector2(MathF.Sin(ang), MathF.Cos(ang)) * r;
                    at = new Vector3(p2.X, ground(p2.X, p2.Y), p2.Y);
                    yaw = RegionalMobs.YawOf(new Vector2(c.X, c.Z) - p2);
                    if (cut is { } limb && k == 0)
                    {
                        // The cut limb by this feeder, on the camera's side of it so it shows: half a step out, lying across the view.
                        var toEye = Vector2.Normalize(eye2 - p2);
                        var side = new Vector2(-toEye.Y, toEye.X);
                        float reach = 9 * e.Scale;
                        foreach (int slotCut in limb.Slots)
                        {
                            var q = p2 + toEye * reach + side * (6 * (slotCut % 2 == 0 ? 1 : -1));
                            if (TitleDraws.LimbPiece(host, data.Db, limb.Race, slotCut, new Vector3(q.X, ground(q.X, q.Y), q.Y), side) is { } piece)
                            {
                                limbs.Add(piece);
                                notes.Add($"the {TitleLooks.LimbNames[slotCut]} by it");
                            }
                            else notes.Add($"no cut {TitleLooks.LimbNames[slotCut]} to lay for that race");
                        }
                        cut = null;
                    }
                }
                else if (group.AroundName is "buildings" or "gates")
                {
                    // 0.7.0: by the buildings in the frame (Vain's huts), or two by each gate facing out of the town (Catun's Samurai).
                    places ??= BuildingSpots(world, data.Db, scene, camera, ground, staged.Count);
                    var spots = group.AroundName == "gates" && places.Gates.Count > 0 ? places.Gates : places.Buildings;
                    if (spots.Count == 0) { notes.Add("no building in the frame"); continue; }
                    var (centre, outward, what) = spots[(k + places.Used++) % spots.Count];
                    var across = new Vector2(-outward.Y, outward.X);
                    Vector2 p2;
                    if (group.AroundName == "gates" && places.Gates.Count > 0)
                    {
                        // A pair at each gate: either side of its way through, a little outside, facing out.
                        int pair = k / 2, gate = pair % spots.Count, row = pair / spots.Count;
                        (centre, outward, what) = spots[gate];
                        across = new Vector2(-outward.Y, outward.X);
                        // More pairs than gates: the next pair a little further out, so no two stand in one place. 0.7.1: the first spot by the
                        // gate the camera can see (outside, then inside the way through), clear of the guards already placed.
                        var gateSide = k % 2 == 0 ? 1f : -1f;
                        var tries = new[] { 35f, -35f, 65f, -65f, 95f, 15f, -15f }.Select(o => centre + outward * (o + 30 * row) + across * (gateSide * 28 * (1 + 0.4f * row))).ToList();
                        p2 = tries.FirstOrDefault(q => Visible(eye, new Vector3(q.X, ground(q.X, q.Y), q.Y), ground)
                            && staged.All(o => Vector2.Distance(new(o.At.X, o.At.Z), q) >= 20), tries[0]);
                        if (!Visible(eye, new Vector3(p2.X, ground(p2.X, p2.Y), p2.Y), ground)) notes.Add("a guard's spot is hidden from the camera");
                        // 0.7.1: a gate over 100 m off shows its guards a few pixels tall (Tengu's Vault 290 m, Catun 116 m at night): the second
                        // pair stands on the approach instead, in open ground the camera sees (OpenGround, toward the gate's side of the frame),
                        // still facing out of the town.
                        if (pair == 1 && Vector2.Distance(centre, eye2) > 1000 && wanderer is { } wv2)
                        {
                            float gx = Placing.ToScreen(new Vector3(centre.X, ground(centre.X, centre.Y), centre.Y), eye, camera.Forward, camera.FieldOfView, 16f / 9)?.X ?? 0.7f;
                            float c0 = Math.Clamp(gx, 0.5f, 0.86f);
                            approach ??= OpenGround(host, camera, wv2, [c0, c0 - 0.06f, c0 + 0.06f, c0 - 0.12f, c0 + 0.12f, 0.6f, 0.7f]) is { } og ? new Vector2(og.X, og.Z) : eye2;
                            if (approach != eye2)
                            {
                                // Side by side across the frame, the second to the right (away from the wanderer).
                                p2 = approach.Value + right * (gateSide > 0 ? 0 : 22);
                                if (!notes.Contains("a pair on the approach")) notes.Add("a pair on the approach");
                            }
                        }
                        yaw = RegionalMobs.YawOf(outward);
                    }
                    else
                    {
                        p2 = centre + outward * (55 + 25 * (float)rng.NextDouble()) + across * (((float)rng.NextDouble() - 0.5f) * 60);
                        yaw = RegionalMobs.YawOf(outward + across * (((float)rng.NextDouble() - 0.5f) * 1.6f));
                    }
                    var fromEye = p2 - eye2;
                    if (fromEye.Length() > NearBuildings && !(group.AroundName == "gates" && places.Gates.Count > 0))   // guards stay at their gate
                    {
                        // Too far to be seen: up the way toward the camera, staggered, keeping its place across the frame.
                        float keep = NearBuildings * (0.55f + 0.45f * (float)rng.NextDouble());
                        p2 = eye2 + Vector2.Normalize(fromEye) * keep;
                    }
                    at = new Vector3(p2.X, ground(p2.X, p2.Y), p2.Y);
                    if (move == "wander")
                    {
                        float r = group.Radius > 0 ? group.Radius : 25;
                        float speed = group.SpeedUsed * (0.8f + 0.3f * (float)rng.NextDouble());
                        float offset = (float)rng.NextDouble() * 60;
                        var dir = rng.Next(2) == 0 ? right : -right;
                        var home = p2;
                        e.Path = t =>
                        {
                            var s = RegionalMobs.Wander(home, dir, r, speed, t + offset);
                            return (s.At, RegionalMobs.YawOf(s.Heading), s.Moving);
                        };
                    }
                    if (!notes.Contains("by " + what)) notes.Add("by " + what);
                }
                else if (kind == "brawl")
                {
                    // Pair k: side a to the left, side b to the right, facing each other across the frame, swaying out into the street.
                    var a2 = new Vector2(anchor!.Value.X, anchor.Value.Z);
                    var centre = a2 + street * (10 + 8 * k) + right * ((k - (brawlPairs - 1) / 2f) * 9);
                    float side = group.Side.Trim().Equals("b", StringComparison.OrdinalIgnoreCase) ? 1 : -1;
                    var home = centre + right * (4.5f * side);
                    var face = RegionalMobs.YawOf(-right * side);
                    float sway = k * 1.7f;
                    e.Phase = k * 0.9f + (side > 0 ? 0.45f : 0);   // the pair trades blows a beat apart
                    e.Path = t =>
                    {
                        float outward = 9 * (1 - MathF.Cos(MathF.Tau * (t + sway) / 26));   // 0..18 units into the street and back
                        return (home + street * outward + right * (1.5f * MathF.Sin(t * 0.8f + sway)), face, false);
                    };
                    at = new Vector3(home.X, ground(home.X, home.Y), home.Y);
                    yaw = face;
                }
                else if (move == "comego")
                {
                    // Between the meeting point (each a little apart) and off-screen to one side, both ways, staggered.
                    var a2 = new Vector2(anchor!.Value.X, anchor.Value.Z);
                    float ang = k * 2.4f + (float)rng.NextDouble();
                    var point = a2 + new Vector2(MathF.Sin(ang), MathF.Cos(ang)) * (4 + 6 * (float)rng.NextDouble()) + street * 4;
                    float depth = MathF.Max(Vector2.Dot(point - eye2, fwd), 50);
                    float side = (slot % 2 == 0) ? 1 : -1;
                    var outside = point + right * (side * depth * halfAcross * 1.25f) + fwd * ((float)rng.NextDouble() * 40 - 10);
                    float speed = group.SpeedUsed * (0.85f + 0.3f * (float)rng.NextDouble());
                    float pauseAt = (group.Pause > 0 ? group.Pause : 5) + (float)rng.NextDouble() * 3;
                    float pauseOut = (group.Pause > 0 ? group.Pause : 5) * 0.6f + (float)rng.NextDouble() * 3;
                    float loop = 2 * Vector2.Distance(outside, point) / speed + pauseAt + pauseOut;
                    float offset = k * loop / group.Count + slot * 1.3f;
                    e.Path = t =>
                    {
                        var s = RegionalMobs.ComeGo(outside, point, speed, pauseAt, pauseOut, t + offset);
                        return (s.At, RegionalMobs.YawOf(s.Heading), s.Moving);
                    };
                    at = new Vector3(point.X, ground(point.X, point.Y), point.Y);
                }
                else
                {
                    // Spread over the frame (a placed actor stands where it was placed): one column each, a chat pair one column.
                    int col = firstColumn + (kind == "chat" ? k / 2 : k);
                    if (pin is { } pp) { (at, yaw) = (pp.At, pp.Yaw); pinned++; }
                    else if (kind == "chat" && k % 2 == 1 && pairFirst is { } first)
                    {
                        // The partner: a step right of the first, the two facing each other.
                        var p2 = new Vector2(first.At.X, first.At.Z) + right * 13;
                        at = new Vector3(p2.X, levelY ?? ground(p2.X, p2.Y), p2.Y);
                        yaw = RegionalMobs.YawOf(-right);
                        first.Yaw = RegionalMobs.YawOf(right);
                    }
                    else if (group.Level.Trim().Equals("wanderer", StringComparison.OrdinalIgnoreCase))
                    {
                        // On his level: under the column's screen points from the area's bottom up, at least 1.2 m from him and the others.
                        if (wanderer is not { } wv || col >= gColumns.Count) continue;
                        Vector3? hit = null;
                        for (float yy = gArea.Bottom; yy >= gArea.Top - 1e-4f && hit is null; yy -= RegionalMobs.RowStep)
                        {
                            var (q, _) = TitleSwitcher.BesideWanderer(wv, new Vector2(gColumns[col], yy), camera);
                            if (Vector2.Distance(new(q.X, q.Z), new(wv.X, wv.Z)) >= 12 && MathF.Abs(q.Y - wv.Y) < 0.5f
                                && staged.All(o => Vector2.Distance(new(o.At.X, o.At.Z), new(q.X, q.Z)) >= 10)) hit = q;
                        }
                        if (hit is not { } h0) continue;
                        at = h0;
                        e.Path = null;
                        levelY = wv.Y;
                    }
                    else if (col < gColumns.Count && Place(camera, ground, gColumns[col], group.MinDistance, staged, gArea.Bottom, gArea.Top) is { } auto) at = auto;
                    else continue;
                    if (kind == "chat" && k % 2 == 0) yaw = RegionalMobs.YawOf(-fwd + right * 0.3f);   // till its partner turns it
                    if (kind == "corpse")
                    {
                        corpse = at;
                        if (group.Severed.Length > 0) cut = (look.Loadout?.Race, group.Severed, at);
                    }

                    var at2 = new Vector2(at.X, at.Z);
                    if (move == "cross")
                    {
                        // Across the whole frame at its depth, out of sight past each edge; the group runs one way, each a little behind the last.
                        float depth = MathF.Max(Vector2.Dot(at2 - eye2, fwd), 50);
                        float half = depth * halfAcross * 1.2f;
                        float dir = rng.Next(2) == 0 ? 1 : -1;
                        var lane = at2 + fwd * ((k - (group.Count - 1) / 2f) * 10);
                        var from = lane - right * (half * dir);
                        var to = lane + right * (half * dir);
                        float speed = group.SpeedUsed * (0.9f + 0.2f * (float)rng.NextDouble());
                        float off = 2 + (float)rng.NextDouble() * 4;
                        float offset = k * 1.1f + (float)rng.NextDouble() * 0.5f;
                        e.Path = t =>
                        {
                            var s = RegionalMobs.Cross(from, to, speed, off, t + offset);
                            return (s.At, RegionalMobs.YawOf(s.Heading), s.Moving);
                        };
                    }
                    else if (move == "wander")
                    {
                        float r = group.Radius > 0 ? group.Radius : 25;
                        float speed = group.SpeedUsed * (0.8f + 0.3f * (float)rng.NextDouble());
                        float offset = (float)rng.NextDouble() * 60;
                        var across = rng.Next(2) == 0 ? right : -right;
                        e.Path = t =>
                        {
                            var s = RegionalMobs.Wander(at2, across, r, speed, t + offset);
                            return (s.At, RegionalMobs.YawOf(s.Heading), s.Moving);
                        };
                    }
                }
                e.At = at;
                e.Yaw = yaw;
                e.Drawn = at;
                staged.Add(e);
                pairFirst = kind == "chat" && k % 2 == 0 ? e : null;
                placed++;
            }
            said.Add($"{placed} {group.Creature} {group.Doing}{(kind.Length > 0 ? " [" + kind + "]" : "")}{(move != "still" ? " [" + move + "]" : "")}"
                + $"{(pinned > 0 ? $", {pinned} placed by hand" : "")}{(notes.Count > 0 ? " (" + string.Join("; ", notes.Distinct()) + ")" : "")}");
        }
        if (cut is { } unlaid)
        {
            // No feeder: by the corpse itself.
            foreach (int slotCut in unlaid.Slots)
            {
                var q = new Vector2(unlaid.At.X, unlaid.At.Z) + right * 14;
                if (TitleDraws.LimbPiece(host, data.Db, unlaid.Race, slotCut, new Vector3(q.X, ground(q.X, q.Y), q.Y), right) is { } piece) limbs.Add(piece);
            }
        }
        TitleDraws.SetLimbs("mobs", limbs);
        if (places is { } pl) s_log($"Ambient creatures: buildings in the frame for '{scene.Name}': {pl.Describe}");
        s_log($"Ambient creatures in '{scene.Name}' [{scene.BiomeName}] (row: {rule.Note}): {string.Join("; ", said)}; {staged.Count} extra(s); "
            + $"standing over the terrain by [{string.Join(", ", staged.Select(e => $"{(e.At.Y - terrain(e.At.X, e.At.Z)) / 10:0.0}m"))}] (water at {WorldWater.Height / 10:0} m, "
            + $"terrain {string.Join("/", staged.Take(3).Select(e => $"{terrain(e.At.X, e.At.Z) / 10:0.0}"))} m)");
        return staged;
    }

    static string? s_town;

    /// <summary>
    /// 0.7.1: the town nearest the scene's view target within 400 m (the world's town list, GAMESTATE town placements), "" when none or the level
    /// data is not reachable; worked out once per scene and logged. Rows naming it ("town") win over spot names.
    /// </summary>
    static string TownOf(object host, GameDatabase db, TitleScene scene)
    {
        if (s_town is not null) return s_town;
        s_town = "";
        try
        {
            if (s_scene?.GetValue(host) is { } world && Levels(world) is { } levels && WorldCameraCode.Decode(scene.Code) is { } pose)
                s_town = NearestTown(levels, db, new Vector2(pose.Target.X, pose.Target.Z)) ?? "";
        }
        catch { }
        s_log($"Ambient creatures: '{scene.Name}' is {(s_town.Length > 0 ? "at " + s_town : "at no town")} (nearest town within 400 m of the view's target)");
        return s_town;
    }

    /// <summary>The name of the town placed nearest <paramref name="target"/> (x, z) within 4000 units; null: none.</summary>
    internal static string? NearestTown(WorldLevelData levels, GameDatabase db, Vector2 target, float reach = 4000) =>
        levels.Towns().Select(t => (Name: db.Find(t.TownId)?.Name ?? "", D: Vector2.Distance(new(t.Position.X, t.Position.Z), target)))
            .Where(t => t.D <= reach && t.Name.Length > 0 && !t.Name.StartsWith("MARKER", StringComparison.OrdinalIgnoreCase))
            .OrderBy(t => t.D).Select(t => t.Name).FirstOrDefault();

    /// <summary>
    /// 0.7.1: whether a point 1.5 m above the ground at <paramref name="p"/> can be seen from <paramref name="eye"/>: no terrain rises over the
    /// line between them (40 samples). Catun's gate in 0.7.0 stood 116 m off behind a hill crest and its guards with it.
    /// </summary>
    internal static bool Visible(Vector3 eye, Vector3 p, Func<float, float, float> ground)
    {
        var top = p + new Vector3(0, 15, 0);
        for (int i = 1; i < 40; i++)
        {
            var q = Vector3.Lerp(eye, top, i / 40f);
            if (ground(q.X, q.Z) > q.Y + 2) return false;
        }
        return true;
    }

    /// <summary>The buildings (and gates among them) that show in the frame: each its centre, the way out of it toward the camera (or out of the
    /// town, for a gate) and its name.</summary>
    sealed class BuildingPlaces
    {
        public List<(Vector2 Centre, Vector2 Outward, string Name)> Buildings = [], Gates = [];
        public int Used;
        public string Describe = "";
    }

    static readonly Regex s_notAHome = new(@"bridge|wall|fence|pontoon|pole|lamp|sign|barricade", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    /// <summary>A building's people stand at most this far from the eye (world units): beyond it they come up the way toward the camera
    /// (Vain's huts lie 200-280 m off, where a person is a few pixels).</summary>
    const float NearBuildings = 800;

    static readonly Regex s_gateName = new(@"\bgate\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// 0.7.0: the buildings within 400 m of the view's target that show in the frame (x 0.40-0.97, y 0.25-0.92, 10-300 m from the eye), nearest
    /// the target first (at most 12); gates are those whose record name says "gate" (a door part is no gate of its own), facing away from the
    /// nearest town's centre (else toward the camera).
    /// </summary>
    static BuildingPlaces BuildingSpots(object world, GameDatabase db, TitleScene scene, WorldCamera camera, Func<float, float, float> ground, int _)
    {
        var result = new BuildingPlaces();
        var levels = Levels(world);
        if (levels is null) { result.Describe = "the level data is not reachable"; return result; }
        var eye = camera.Eye;
        var eye2 = new Vector2(eye.X, eye.Z);
        var target = WorldCameraCode.Decode(scene.Code) is { } pose ? new Vector2(pose.Target.X, pose.Target.Z) : eye2;
        var towns = levels.Towns().Select(t => new Vector2(t.Position.X, t.Position.Z)).Where(t => Vector2.Distance(t, target) < 6000).ToList();
        var found = new List<(float D, Vector2 C, Vector2 Out, string Name, bool Gate)>();
        foreach (var b in levels.Buildings())
        {
            var c = new Vector2(b.Position.X, b.Position.Z);
            float d = Vector2.Distance(c, target);
            if (d > 4000) continue;
            string name = db.Records.GetValueOrDefault(b.BuildingId)?.BaseName ?? b.BuildingId;
            if (s_notAHome.IsMatch(name)) continue;   // a bridge, wall or fence is nobody's place to hang about
            var at = new Vector3(c.X, ground(c.X, c.Y), c.Y);
            float dist = Vector3.Distance(eye, at);
            if (dist < 300 || dist > 3000) continue;
            if (Placing.ToScreen(at, eye, camera.Forward, camera.FieldOfView, 16f / 9) is not { } s || s.X < 0.30f || s.X > 0.97f || s.Y < 0.25f || s.Y > 0.92f) continue;
            bool gateName = s_gateName.IsMatch(name) && !name.Contains("Door", StringComparison.OrdinalIgnoreCase) && !name.Contains("Panel", StringComparison.OrdinalIgnoreCase);
            if (!gateName && s.X < 0.40f) continue;   // only a gate may stand that far left (the wanderer's side)
            bool seen = Visible(eye, at, ground);
            bool gate = s_gateName.IsMatch(name) && !name.Contains("Door", StringComparison.OrdinalIgnoreCase) && !name.Contains("Panel", StringComparison.OrdinalIgnoreCase);
            var toEye = eye2 - c;
            var outward = toEye.LengthSquared() > 1 ? Vector2.Normalize(toEye) : Vector2.UnitX;
            if (gate && towns.Count > 0)
            {
                var town = towns.MinBy(t => Vector2.Distance(t, c));
                var away = c - town;
                if (away.LengthSquared() > 1) outward = Vector2.Normalize(away);
            }
            found.Add((d + (seen ? 0 : 100000), c, outward, $"{name} @{s.X:0.00},{s.Y:0.00} {dist / 10:0}m{(seen ? "" : " hidden")}", gate));
        }
        foreach (var f in found.OrderBy(f => f.D).Take(12)) result.Buildings.Add((f.C, f.Out, f.Name));
        foreach (var f in found.Where(f => f.Gate).OrderBy(f => f.D).Take(4)) result.Gates.Add((f.C, f.Out, f.Name));
        result.Describe = found.Count == 0 ? "none" : $"{result.Buildings.Count} building(s) [{string.Join(", ", result.Buildings.Select(b => b.Name).Distinct().Take(8))}], "
            + $"{result.Gates.Count} gate(s) [{string.Join(", ", result.Gates.Select(g => $"{g.Name} facing {MathF.Atan2(g.Outward.X, g.Outward.Y) * 180 / MathF.PI:0}"))}]";
        return result;
    }

    /// <summary>
    /// 0.7.0 (user 2026-12-11: Cat-Lon stood behind the wanderer's shoulder): open ground in the middle distance for a companion of the wanderer:
    /// the first point, column by column (the right third first, then the lower middle), from low in the frame up, whose ground ray meets the
    /// ground 15-80 m from the eye, at least 6 m from the wanderer and clear of him on screen, not under water. Null when none (or the title's
    /// ground ray is not there).
    /// </summary>
    internal static Vector3? OpenGround(object host, WorldCamera camera, Vector3 wanderer, IReadOnlyList<float>? columns = null)
    {
        if (s_groundUnder is null || s_scene?.GetValue(host) is not { } world || s_groundAt is null) return null;
        var terrain = (Func<float, float, float>)Delegate.CreateDelegate(typeof(Func<float, float, float>), world, s_groundAt);
        var eye = camera.Eye;
        var him = Placing.ToScreen(wanderer, eye, camera.Forward, camera.FieldOfView, 16f / 9) ?? new Vector2(0.337f, 0.93f);
        foreach (float x in columns ?? RegionalMobs.CompanionColumns)
            for (float y = 0.80f; y >= 0.42f; y -= 0.02f)
            {
                if (s_groundUnder.Invoke(null, [camera, new Vector2(x, y), terrain]) is not Vector3 p) continue;
                if (MathF.Abs(terrain(p.X, p.Z) - p.Y) > 2 || p.Y < WorldWater.Height - 1) continue;
                float dist = Vector3.Distance(eye, p);
                if (dist < 150 || dist > 800) continue;
                if (Vector2.Distance(new(p.X, p.Z), new(wanderer.X, wanderer.Z)) < 60) continue;
                if (Vector2.Distance(new(x, y), him) < 0.14f) continue;
                return p;
            }
        return null;
    }

    /// <summary>
    /// The ground under screen column <paramref name="x"/>, from <see cref="RegionalMobs.FirstRow"/> (or <paramref name="firstRow"/>) up the frame,
    /// at the first row whose ground is at least <paramref name="min"/> from the camera and clear of the creatures already placed; null when the
    /// rays miss the ground.
    /// </summary>
    static Vector3? Place(WorldCamera camera, Func<float, float, float> ground, float x, float min, List<Extra> placed, float firstRow = RegionalMobs.FirstRow,
        float topRow = RegionalMobs.TopRow)
    {
        var eye = camera.Eye;
        for (float y = firstRow; y >= topRow - 1e-4f; y -= RegionalMobs.RowStep)
        {
            if (s_groundUnder!.Invoke(null, [camera, new Vector2(x, y), ground]) is not Vector3 p) continue;
            if (MathF.Abs(ground(p.X, p.Z) - p.Y) > 2) continue;   // the ray missed the ground (sky): GroundUnder's fallback point
            if (p.Y < WorldWater.Height - 1) continue;   // 0.6.0: under the water (Shark stands on stilts over the swamp): nobody stands there
            if (Vector3.Distance(eye, p) < min) continue;
            if (placed.Any(e => Vector2.Distance(new(e.At.X, e.At.Z), new(p.X, p.Z)) < 25)) continue;
            return p;
        }
        return null;
    }
}
