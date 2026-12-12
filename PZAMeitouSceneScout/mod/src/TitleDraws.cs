// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// 0.7.0 (user 2026-12-11): what a picked title scene draws besides its characters, through three hooks round the title's one world draw
// (TitleScreen.DrawTitleWorld, and WorldFrame.Draw inside it):
//   - severed limbs lying on the ground (the swamp corpse's leg by a Blood Spider, the limbs Gigachad Beep takes off): the debris renderer's
//     pieces (WorldGpu.DebrisPieces), drawn with the severed-limb look the game gives a cut limb on the ground (Debris.LimbLookOf), added for the
//     title's draw only and taken out again after it;
//   - windmills and other rotors turn (Burn's Tower): the gameplay's building sync (BuildingSync.UpdateRotors) advances the object renderer's
//     rotating parts, and on the title nothing does, so they stood still; the title draw advances them by its real time, with a breeze of at
//     least TitleWind where the weather is calm;
//   - The Eye's vortex (the map's "Permanent-dust-storm" placer, drawn with the world's particle scene, NativeLook 0.3.3) rages on most launches;
//     on 1 launch in VortexOdds it has settled: its placer groups are hidden for the title's draw (rolled once per launch, logged);
//   - Meitou's staged watchtower (TitleComposition's ridge piece "Watchtower") belongs to its own view only: left out of a picked scene's
//     ridge (a postfix on TitleComposition's constructor).
using System.Collections;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Particles;
using Meitou.Data.World;
using Meitou.Game.Rendering.Objects;
using Meitou.Game.Rendering.Particles;
using Meitou.Simulation.Population;

namespace PZA.SceneScout.Meitou;

static class TitleDraws
{
    static Action<string> s_log = _ => { };
    static FieldInfo? s_host, s_gpu, s_pieces, s_debrisRenderer, s_objects, s_particles, s_debris, s_staged;
    static MethodInfo? s_limbLook;

    /// <summary>The picked scene (null: Meitou's own view); set by TitleSwitcher.</summary>
    internal static Func<TitleScene?> Scene = () => null;

    /// <summary>The limbs lying in the title scene, by owner ("mobs", "beep"), each a piece and how it was made.</summary>
    static readonly Dictionary<string, List<DebrisPiece>> s_limbs = [];
    static readonly object s_gate = new();

    /// <summary>The least wind (units a second) the title's rotors turn in: a breeze where the weather is calm.</summary>
    internal const float TitleWind = 35;

    /// <summary>1 launch in this many shows The Eye's vortex settled (user 2026-12-11: "1 in 25 chance on load the Eye vortex is settled").</summary>
    internal const int VortexOdds = 25;

    /// <summary>The vortex's effect names (the map's placer); words matched in an effect's name.</summary>
    internal static readonly string[] VortexEffects = ["Permanent-dust-storm", "twister", "tornado"];

    /// <summary>This launch's roll: the vortex has settled.</summary>
    internal static readonly bool VortexSettled = Random.Shared.Next(VortexOdds) == 0;

    /// <summary>Whether a scene is The Eye's (biome or spot name).</summary>
    internal static bool IsEye(TitleScene? scene) => scene is not null
        && (scene.BiomeName.Equals("The Eye", StringComparison.OrdinalIgnoreCase) || scene.SpotName.Contains("The Eye", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether an effect is the vortex.</summary>
    internal static bool IsVortex(string effect) => VortexEffects.Any(w => effect.Contains(w, StringComparison.OrdinalIgnoreCase));

    internal static string? Init(Harmony h, Action<string> log)
    {
        s_log = log;
        var game = typeof(global::Meitou.Game.Host.WorldSession).Assembly;
        var screen = game.GetType("Meitou.Game.Title.TitleScreen");
        var hostType = game.GetType("Meitou.Game.GameHost");
        var frame = game.GetType("Meitou.Game.Rendering.Frame.WorldFrame");
        var comp = game.GetType("Meitou.Game.Title.TitleComposition");
        if (screen is null || hostType is null || frame is null || comp is null) return "TitleScreen / GameHost / WorldFrame / TitleComposition";
        var drawTitle = AccessTools.Method(screen, "DrawTitleWorld", [typeof(int), typeof(int)]);
        var draw = AccessTools.GetDeclaredMethods(frame).FirstOrDefault(m => m.Name == "Draw" && m.IsStatic && m.GetParameters() is { Length: >= 7 } p
            && p[0].Name == "gpu");
        s_host = AccessTools.GetDeclaredFields(screen).FirstOrDefault(f => !f.IsStatic && f.FieldType == hostType);
        s_gpu = AccessTools.Field(hostType, "Gpu");
        s_debris = AccessTools.Field(hostType, "Debris");
        s_limbLook = s_debris is null ? null : AccessTools.Method(s_debris.FieldType, "LimbLookOf", [typeof(string)]);
        if (s_gpu is not null)
        {
            s_pieces = AccessTools.Field(s_gpu.FieldType, "DebrisPieces");
            s_debrisRenderer = AccessTools.Field(s_gpu.FieldType, "Debris");
            s_objects = AccessTools.Field(s_gpu.FieldType, "Objects");
            s_particles = AccessTools.Field(s_gpu.FieldType, "Particles");
        }
        s_staged = AccessTools.Field(comp, "<Staged>k__BackingField");
        var ctor = AccessTools.GetDeclaredConstructors(comp).FirstOrDefault(c => c.GetParameters().Length >= 4);
        var gone = new List<string>();
        if (drawTitle is null) gone.Add("TitleScreen.DrawTitleWorld");
        if (draw is null) gone.Add("WorldFrame.Draw(gpu, ..)");
        if (s_host is null || s_gpu is null) gone.Add("TitleScreen's host / GameHost.Gpu");
        if (s_pieces?.FieldType != typeof(List<DebrisPiece>)) gone.Add("WorldGpu.DebrisPieces");
        if (s_objects?.FieldType != typeof(WorldObjectRenderer)) gone.Add("WorldGpu.Objects");
        if (s_particles?.FieldType != typeof(ParticleRenderer)) gone.Add("WorldGpu.Particles");
        if (s_limbLook is null) gone.Add("GameHost.Debris.LimbLookOf");
        if (s_staged is null || ctor is null) gone.Add("TitleComposition's constructor / Staged");
        if (gone.Count > 0) return string.Join(", ", gone);
        h.Patch(drawTitle, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleDraws), nameof(DrawTitlePrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(TitleDraws), nameof(DrawTitleFinalizer))));
        // After NativeLook's prefix (which hands the frame the world's particle scene), so the vortex hidden is the one drawn.
        h.Patch(draw, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleDraws), nameof(FrameDrawPrefix))) { priority = Priority.Low });
        h.Patch(ctor, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleDraws), nameof(CompositionPostfix))));
        return null;
    }

    /// <summary>Sets (or clears, with null) the limbs one owner lays in the title scene.</summary>
    internal static void SetLimbs(string owner, List<DebrisPiece>? pieces)
    {
        lock (s_gate)
        {
            if (pieces is null || pieces.Count == 0) s_limbs.Remove(owner);
            else s_limbs[owner] = pieces;
        }
    }

    /// <summary>Adds one limb to an owner's.</summary>
    internal static void AddLimb(string owner, DebrisPiece piece)
    {
        lock (s_gate)
        {
            if (!s_limbs.TryGetValue(owner, out var list)) s_limbs[owner] = list = [];
            list.Add(piece);
        }
    }

    /// <summary>
    /// The piece of a <paramref name="race"/>'s cut limb <paramref name="slot"/> (0 left arm .. 3 right leg) lying on the ground at
    /// <paramref name="at"/> (its foot on the ground there), its long side along <paramref name="along"/>, drawn <paramref name="scale"/> times
    /// its size; null when the race drops no such limb or this Meitou can't draw it. The look is the game's own for a cut limb on the ground.
    /// </summary>
    internal static DebrisPiece? LimbPiece(object host, GameDatabase db, GameRecord? race, int slot, Vector3 at, Vector2 along, float scale = 1)
    {
        if (race is null) return null;
        var item = race.GetReferences("severed limbs").Where(r => r.Values.Value0 == slot).Select(r => db.Find(r.TargetStringId)).FirstOrDefault(r => r is not null);
        if (item is null) return null;
        string mesh = WorldObjectLayout.ItemMesh(item);
        var look = s_debris?.GetValue(host) is { } debris ? s_limbLook?.Invoke(debris, [item.StringId]) as LimbLook : null;
        if (look is null) return null;
        // Laid on its thinnest side, its long axis across the ground along 'along': the mesh's longest bound turned onto that heading.
        Vector3 extent = Vector3.One;
        if (s_gpu?.GetValue(host) is { } gpu && s_debrisRenderer?.GetValue(gpu) is DebrisRenderer renderer && renderer.Extent(mesh, null, look) is { } e) extent = e;
        var rotation = LieAlong(extent, along);
        float thin = MathF.Min(extent.X, MathF.Min(extent.Y, extent.Z)) * scale;
        return new DebrisPiece(mesh, scale, rotation, at + new Vector3(0, thin, 0), 1, look);
    }

    /// <summary>The rotation that lays a mesh of half-size <paramref name="extent"/> with its longest axis along <paramref name="along"/> (x, z) and
    /// its thinnest axis up.</summary>
    internal static Quaternion LieAlong(Vector3 extent, Vector2 along)
    {
        var axes = new[] { (Vector3.UnitX, extent.X), (Vector3.UnitY, extent.Y), (Vector3.UnitZ, extent.Z) }.OrderBy(a => a.Item2).ToArray();
        var thin = axes[0].Item1; var length = axes[2].Item1;
        // First the thin axis to world up, then turn about up so the long axis follows 'along'.
        var up = FromTo(thin, Vector3.UnitY);
        var lying = Vector3.Transform(length, up);
        float have = MathF.Atan2(lying.X, lying.Z), want = along.LengthSquared() > 1e-8f ? MathF.Atan2(along.X, along.Y) : 0;
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, want - have) * up);
    }

    static Quaternion FromTo(Vector3 a, Vector3 b)
    {
        float d = Vector3.Dot(a, b);
        if (d > 0.9999f) return Quaternion.Identity;
        if (d < -0.9999f) return Quaternion.CreateFromAxisAngle(MathF.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ, MathF.PI);
        var axis = Vector3.Normalize(Vector3.Cross(a, b));
        return Quaternion.CreateFromAxisAngle(axis, MathF.Acos(Math.Clamp(d, -1, 1)));
    }

    // ---- the title's draw ----

    [ThreadStatic] static object? t_gpu;
    [ThreadStatic] static List<DebrisPiece>? t_added;
    [ThreadStatic] static List<EffectGroup>? t_hidden;
    static readonly System.Diagnostics.Stopwatch s_clock = new();
    static int s_rotorSaid, s_vortexSaid, s_limbSaid;
    static TitleScene? s_vortexFor;

    /// <summary>The title's game host (seen at its last draw), for the limbs' looks.</summary>
    internal static object? Host { get; private set; }

    static void DrawTitlePrefix(object __instance)
    {
        t_gpu = null;
        try { Host = s_host!.GetValue(__instance) ?? Host; } catch { }
        if (Scene() is null) return;
        try { if (s_host!.GetValue(__instance) is { } host) t_gpu = s_gpu!.GetValue(host); }
        catch { t_gpu = null; }
    }

    static void FrameDrawPrefix(object gpu)
    {
        if (t_gpu is null || !ReferenceEquals(gpu, t_gpu)) return;
        try
        {
            TurnRotors(gpu);
            HideVortex(gpu);
            List<DebrisPiece> mine;
            lock (s_gate) mine = [.. s_limbs.Values.SelectMany(l => l)];
            if (mine.Count > 0 && s_pieces!.GetValue(gpu) is List<DebrisPiece> pieces)
            {
                if (s_debrisRenderer!.GetValue(gpu) is null)
                {
                    if (s_limbSaid++ == 0) s_log("Title limbs: this title has no debris renderer (the Blood setting's renderer was never made); the cut limbs are not drawn");
                    return;
                }
                pieces.AddRange(mine);
                t_added = mine;
                if (s_limbSaid++ == 0) s_log($"Title limbs: {mine.Count} cut limb(s) drawn on the ground ({string.Join(", ", mine.Select(p => $"{Path.GetFileName(p.Mesh)} at ({p.Position.X:0}, {p.Position.Z:0})"))})");
            }
        }
        catch (Exception ex) { if (s_limbSaid++ < 3) s_log("Title draws: " + ex.Message); }
    }

    static Exception? DrawTitleFinalizer(Exception? __exception)
    {
        try
        {
            if (t_gpu is { } gpu)
            {
                if (t_added is { } added && s_pieces?.GetValue(gpu) is List<DebrisPiece> pieces)
                    foreach (var p in added) pieces.Remove(p);
                if (t_hidden is { } hidden) foreach (var g in hidden) g.Hidden = false;
            }
        }
        catch { }
        t_gpu = null;
        t_added = null;
        t_hidden = null;
        return __exception;
    }

    /// <summary>The title's rotors (windmills, turbines) turned by the real time since the title's last draw, in a breeze at least TitleWind.</summary>
    static void TurnRotors(object gpu)
    {
        if (s_objects!.GetValue(gpu) is not WorldObjectRenderer objects) return;
        float dt = s_clock.IsRunning ? (float)Math.Min(s_clock.Elapsed.TotalSeconds, 0.25) : 0;
        s_clock.Restart();
        var rotors = objects.Rotors;
        var wind = rotors.Wind;
        rotors.Wind = (x, z) =>
        {
            var (speed, direction) = wind?.Invoke(x, z) ?? (0, Vector2.Zero);
            if (direction.LengthSquared() < 1e-6f) direction = Vector2.Normalize(new Vector2(1, 0.4f));
            return (MathF.Max(speed, TitleWind), direction);
        };
        try { rotors.Advance(dt); }
        finally { rotors.Wind = wind; }
        if (s_rotorSaid++ == 0) s_log($"Title rotors: the picked scene's windmills and rotors turn on the title (frame {rotors.Frame}, a breeze of at least {TitleWind / 10:0.0} m/s)");
    }

    /// <summary>The Eye's vortex, on a settled launch: its groups hidden for this draw. Logged once per scene either way.</summary>
    static void HideVortex(object gpu)
    {
        var scene = Scene();
        if (!IsEye(scene) || s_particles!.GetValue(gpu) is not ParticleRenderer particles) return;
        var groups = particles.PlacerGroups.Concat(particles.Groups).Where(g => IsVortex(g.Effect.Name)).ToList();
        if (!ReferenceEquals(s_vortexFor, scene) && s_vortexSaid < 20)
        {
            s_vortexFor = scene;
            s_vortexSaid++;
            var all = particles.PlacerGroups.Select(g => g.Effect.Name).Distinct().ToList();
            s_log($"The Eye: the vortex {(VortexSettled ? "has SETTLED this launch (1 in " + VortexOdds + ")" : "RAGES this launch (settled 1 launch in " + VortexOdds + ")")}; "
                + $"vortex groups {groups.Count} [{string.Join(", ", groups.Select(g => g.Effect.Name).Distinct())}]; placer effects here [{string.Join(", ", all.Take(12))}]");
        }
        if (!VortexSettled || groups.Count == 0) return;
        t_hidden = [];
        foreach (var g in groups)
            if (!g.Hidden) { g.Hidden = true; t_hidden.Add(g); }
    }

    /// <summary>Meitou's watchtower (its ridge piece "Watchtower") left out of a picked scene: it belongs to Meitou's own title view.</summary>
    static void CompositionPostfix(object __instance)
    {
        if (Scene() is null) return;
        try
        {
            if (s_staged!.GetValue(__instance) is not IReadOnlyList<PlacedMesh> staged) return;
            var kept = staged.Where(p => !IsWatchtower(p.PlacementId)).ToList();
            if (kept.Count == staged.Count) return;
            s_staged.SetValue(__instance, kept);
            s_log($"Title: Meitou's watchtower left out of the picked scene ({staged.Count - kept.Count} piece(s); it stays in Meitou's own view)");
        }
        catch (Exception ex) { s_log("Title: the watchtower could not be left out: " + ex.Message); }
    }

    /// <summary>Whether a staged piece is Meitou's title watchtower (TitleComposition names a building piece "meitou title &lt;name&gt;").</summary>
    internal static bool IsWatchtower(string placementId) => placementId.StartsWith("meitou title Watchtower", StringComparison.OrdinalIgnoreCase);
}

/// <summary>0.7.0: looks with limbs or the head cut off, as the game's own appearance builder draws them (Loadout.Limbs, Loadout.Decapitated).</summary>
static class TitleLooks
{
    /// <summary>A loadout's body (record, race, sex, face, limbs) without its kit.</summary>
    internal static Loadout Copy(Loadout loadout)
    {
        var copy = new Loadout
        {
            Seed = loadout.Seed, Character = loadout.Character, Faction = loadout.Faction, Race = loadout.Race, Female = loadout.Female,
            Appearance = loadout.Appearance, Generated = loadout.Generated, MorphIndex = loadout.MorphIndex,
        };
        for (int k = 0; k < loadout.Limbs.Length; k++) copy.Limbs[k] = loadout.Limbs[k];
        return copy;
    }

    /// <summary>A loadout with its whole kit.</summary>
    internal static Loadout Dressed(Loadout loadout)
    {
        var copy = Copy(loadout);
        foreach (var c in loadout.Clothing) copy.Clothing.Add(c);
        copy.Backpack = loadout.Backpack;
        foreach (var w in loadout.Weapons) copy.Weapons.Add(w);
        copy.Crossbow = loadout.Crossbow;
        copy.Decapitated = loadout.Decapitated;
        return copy;
    }

    /// <summary>
    /// <paramref name="look"/> again with limbs <paramref name="stumps"/> cut off (0 left arm .. 3 right leg) and, when asked, the head; the look
    /// itself when it has no loadout or the game can't build the new one.
    /// </summary>
    internal static CharacterAppearance Cut(PopulationData data, CharacterAppearance look, IEnumerable<int> stumps, bool head = false)
    {
        if (look.Loadout is not { Character: { } who } loadout) return look;
        var cut = Dressed(loadout);
        foreach (int k in stumps) if (k is >= 0 and < 4) cut.Limbs[k] = new LoadoutLimb(1);
        if (head) cut.Decapitated = true;
        return data.Appearances?.Create(who.StringId, cut) ?? look;
    }

    internal static readonly string[] LimbNames = ["left arm", "right arm", "left leg", "right leg"];
}
