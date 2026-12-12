// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Title easter egg "Cat-Lon dance" (setting Off / 1 in 100 / Always; rolled once per title-scene build, only in a picked Ashlands scene):
// Mad Cat-Lon (CHARACTER 1533858-rebirth.mod, race Skeleton P4MkII, whose mesh Skeleton_MkII.mesh uses the human male_skeleton) stands beside
// the wanderer facing the camera (0.7.0: out in open ground in the middle distance), dancing PZA's Motion Lab "hip_thrust" on a loop.
// The clip: anim/pza_hip_thrust.skeleton in the mod folder, our own Motion Lab output (moves.py dance_moves, baked on human_male, exported by
// motionlab.kenshi_export.build against male_skeleton's bind pose, travel removed) written as animations only: no bones of the game's file.
// How it plays: Meitou finds a pose's clip by name on the body's SkeletonRig (SkeletonRig.Layer -> Clip, cached in its _clips). The mod reads
// the file with Meitou's own Ogre reader, compiles it with the rig's own Compile and puts it in that cache under "pza_hip_thrust" (a name no
// game clip has), on the rig the renderer uses for his look (CharacterRigs.For, shared with the renderer). He is a drawn extra, not a character
// of any world: a postfix on TitleScreen.FillTitleCharacters adds his draw instance with that pose at the looping time, as TitleComposition adds
// the wanderer's.
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Ogre;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation.Population;

namespace PZA.SceneScout.Meitou;

static class TitleCatLon
{
    internal const string CatLonName = "Mad Cat-Lon";
    internal const string ClipName = "pza_hip_thrust";
    internal const string ClipFile = "anim/pza_hip_thrust.skeleton";
    internal const int Odds = 100;
    internal static readonly string[] Regions = ["Ashlands"];

    static Action<string> s_log = _ => { };
    internal static Func<string> Mode = () => "1 in 100";
    static string s_folder = "";
    static FieldInfo? s_host, s_composition, s_popData, s_rigs, s_camera;
    static bool s_on;
    static CharacterAppearance? s_look;
    static float s_length;
    static int s_said;
    static (Vector3 At, float Yaw)? s_spot;
    static Vector3 s_spotFor;
    static readonly Stopwatch s_clock = Stopwatch.StartNew();

    internal static string? Init(Harmony h, string folder, Action<string> log)
    {
        s_log = log;
        s_folder = folder;
        var game = typeof(global::Meitou.Game.Host.WorldSession).Assembly;
        var screen = game.GetType("Meitou.Game.Title.TitleScreen");
        var hostType = game.GetType("Meitou.Game.GameHost");
        if (screen is null || hostType is null) return "TitleScreen / GameHost";
        var fill = AccessTools.Method(screen, "FillTitleCharacters", [typeof(CharacterDrawList)]);
        s_host = AccessTools.GetDeclaredFields(screen).FirstOrDefault(f => !f.IsStatic && f.FieldType == hostType);
        s_composition = AccessTools.Field(screen, "_titleComposition");
        s_popData = AccessTools.Field(hostType, "PopData");
        s_rigs = AccessTools.Field(hostType, "CharacterRigs");
        s_camera = AccessTools.Field(hostType, "Camera");
        if (fill is null || s_host is null || s_composition is null || s_popData is null || s_rigs is null || s_camera is null)
            return "TitleScreen.FillTitleCharacters / host / _titleComposition / GameHost.PopData, CharacterRigs, Camera";
        if (InjectMember() is { } gone) return gone;
        h.Patch(fill, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleCatLon), nameof(FillPostfix))));
        return null;
    }

    static FieldInfo? s_clips;
    static MethodInfo? s_compile;

    /// <summary>SkeletonRig's clip cache and its compiler (the offline check calls it too).</summary>
    internal static string? InjectMember()
    {
        s_clips = AccessTools.Field(typeof(SkeletonRig), "_clips");
        s_compile = AccessTools.Method(typeof(SkeletonRig), "Compile", [typeof(OgreAnimation)]);
        return s_clips is null || s_compile is null ? "SkeletonRig._clips / Compile(OgreAnimation)" : null;
    }

    /// <summary>The dance clip read from <paramref name="path"/> (Meitou's own Ogre reader); null when absent or unreadable.</summary>
    internal static OgreAnimation? ReadClip(string path)
    {
        if (!File.Exists(path)) return null;
        return OgreSkeletonReader.Read(File.ReadAllBytes(path)).Animations.FirstOrDefault(a => a.Name == ClipName);
    }

    /// <summary>Puts the dance into <paramref name="rig"/>'s clip cache (compiled by the rig itself); false when it can't.</summary>
    internal static bool Inject(SkeletonRig rig, OgreAnimation animation)
    {
        if (s_clips?.GetValue(rig) is not System.Collections.IDictionary clips || s_compile is null) return false;
        if (clips.Contains(ClipName) && clips[ClipName] is not null) return true;
        if (s_compile.Invoke(rig, [animation]) is not { } clip) return false;
        clips[ClipName] = clip;
        return true;
    }

    /// <summary>Rolls for this title scene (called with the other title rolls, once per build); only a picked Ashlands scene can roll.</summary>
    internal static void Roll(TitleScene? scene)
    {
        s_on = false;
        s_look = null;
        s_spot = null;
        if (scene is null || !Regions.Any(r => string.Equals(r, scene.BiomeName, StringComparison.OrdinalIgnoreCase))) return;
        string mode = Mode();
        s_on = mode switch { "Always" => true, "Off" => false, _ => Random.Shared.Next(Odds) == 0 };
        if (s_on && s_said < 20) { s_said++; s_log($"Title easter egg: Cat-Lon dance rolled in '{scene.Name}' ({mode})"); }
    }

    static void Off(string why)
    {
        s_on = false;
        s_log("Title easter egg: Cat-Lon dance left out: " + why);
    }

    static void FillPostfix(object __instance, CharacterDrawList list)
    {
        if (!s_on) return;
        try
        {
            var host = s_host!.GetValue(__instance);
            if (host is null || s_composition!.GetValue(__instance) is not { } composition) return;
            if (s_look is null && !Prepare(host)) return;
            if (s_camera!.GetValue(host) is not WorldCamera camera) return;
            if (AccessTools.Property(composition.GetType(), "Wanderer")?.GetValue(composition) is not Vector3 wanderer) return;

            // 0.6.0: a step left of him and behind on screen, clear of him (0.3.2-0.5.2 stood him 0.18 m off: in the wanderer's own spot, user
            // 2026-12-11), on his level; turned to the camera. Worked out once per scene (the view holds still).
            // 0.7.0 (user 2026-12-11: he stood behind the wanderer's shoulder, half hidden): out in open ground in the middle distance, the right
            // third of the frame first, else the middle ground (TitleMobs.OpenGround, the title's own ground ray), facing the camera; the old
            // spot beside the wanderer only when no ground shows there.
            // Only once the view is at the picked scene and its ground is there (the camera near the wanderer, the creatures joined: the cover
            // is down); till then beside the wanderer, not kept (a spot worked out under the loading cover lay 21 km off and held it at 99%).
            bool ready = Vector3.Distance(camera.Eye, wanderer) < 400 && (TitleMobs.Joined || !TitleMobs.Enabled());
            if (!ready) s_spot = null;
            if (!ready)
            {
                var (bAt, bYaw) = TitleSwitcher.BesideWanderer(wanderer, RegionalMobs.CatLonBeside, camera);
                float t0 = (float)(s_clock.Elapsed.TotalSeconds % Math.Max(s_length, 0.1f));
                list.Add(new CharacterInstance(long.MinValue + 97, s_look!, bAt, bYaw, [new CharacterPose(ClipName, t0, 1)]) { FullRateAnimation = true });
                return;
            }
            if (s_spot is not { } spot || Vector3.DistanceSquared(s_spotFor, wanderer) > 1)
            {
                string how;
                if (TitleMobs.OpenGround(host, camera, wanderer) is { } open)
                {
                    spot = (open, MathF.Atan2(camera.Eye.X - open.X, camera.Eye.Z - open.Z));
                    var scr = Placing.ToScreen(open, camera.Eye, camera.Forward, camera.FieldOfView, 16f / 9);
                    how = $"out in the open at {scr?.X:0.00},{scr?.Y:0.00} on screen, {Vector3.Distance(camera.Eye, open) / 10:0} m from the eye";
                }
                else
                {
                    spot = TitleSwitcher.BesideWanderer(wanderer, RegionalMobs.CatLonBeside, camera);
                    how = "beside the wanderer (no open ground found in the frame)";
                }
                s_spot = spot;
                s_spotFor = wanderer;
                s_log($"Title easter egg: Cat-Lon dances {how}, {Vector2.Distance(new(spot.At.X, spot.At.Z), new(wanderer.X, wanderer.Z)) / 10:0.0} m from the wanderer");
            }
            var (at, yaw) = spot;
            if (TitleSwitcher.PickedActor(ActorKeys.CatLon) is { } placed) (at, yaw) = (placed.At, placed.Yaw);   // placed in the Scene Scouter
            float t = (float)(s_clock.Elapsed.TotalSeconds % Math.Max(s_length, 0.1f));
            list.Add(new CharacterInstance(long.MinValue + 97, s_look!, at, yaw, [new CharacterPose(ClipName, t, 1)])
            {
                FullRateAnimation = true,
            });
        }
        catch (Exception ex) { Off(ex.GetType().Name + ": " + ex.Message); }
    }

    /// <summary>His look (as the sandbox spawns rolls one), the dance read and put on the rig his look is drawn with.</summary>
    static bool Prepare(object host)
    {
        if (s_popData!.GetValue(host) is not PopulationData data || s_rigs!.GetValue(host) is not CharacterRigs rigs) { Off("no game data yet"); return false; }
        var record = data.Db.OfType(FcsRecordType.Character).FirstOrDefault(r => r.BaseName == CatLonName);
        if (record is null) { Off($"the game has no character '{CatLonName}'"); return false; }
        if (data.Appearances?.Create(record.StringId, null, 1533858) is not { } look) { Off("no look for Cat-Lon"); return false; }
        var animation = ReadClip(Path.Combine(s_folder, ClipFile));
        if (animation is null) { Off($"{ClipFile} missing or holds no {ClipName}"); return false; }
        if (rigs.For(look)?.Rig is not { } rig) { Off("no rig for Cat-Lon's body"); return false; }
        if (!Inject(rig, animation)) { Off("the dance could not be put on his rig"); return false; }
        s_length = animation.Length;
        s_look = look;
        s_log($"Title easter egg: Cat-Lon dances '{ClipName}' ({animation.Length:0.00} s loop, {animation.Tracks.Count} bones) beside the wanderer");
        return true;
    }
}
