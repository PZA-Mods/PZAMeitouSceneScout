// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Handles camera teleportation (Free Cam + leash off), composition overlay toggle, and 1-click scene capture to captured-scenes.json.
using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using Meitou.Game.Host;
using Meitou.Game.Host.Cameras;
using Meitou.Game.Host.Input;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation.Population;
using PZA.MeitouUi;

namespace PZA.SceneScout.Meitou;

public static class ScoutDriver
{
    static PopulationData? s_pop;
    static Action<string> s_log = _ => { };
    static string s_capturePath = "";

    public static IReadOnlyList<ScoutSpot> Iconic { get; private set; } = [];
    public static IReadOnlyList<ScoutSpot> AllBiomes { get; private set; } = [];
    public static IReadOnlyList<ScoutSpot> Towns { get; private set; } = [];

    /// <summary>True while we have teleported away from the player's squad (keeps CameraLeash disabled).</summary>
    public static volatile bool Scouting;
    static CameraRig.Saved? s_savedRig;

    /// <summary>Live readout updated each frame in ApplyCamera.</summary>
    public static string CurrentBiomeId { get; private set; } = "";
    public static string CurrentBiomeName { get; private set; } = "(waiting for frame)";
    public static string CurrentCameraCode { get; private set; } = "";
    public static string CurrentPoseText { get; private set; } = "";
    public static string LastStatus { get; private set; } = "Click SCOUT, use Settings > Mods, F10, or 'scout ui' to open.";
    public static string LastSpotName { get; private set; } = "";
    public static int CapturedCount { get; private set; }

    readonly record struct PendingAction(string Kind, Vector3 Pos, string Label, string CodeOrNote);
    static readonly ConcurrentQueue<PendingAction> s_queue = new();

    static readonly Dictionary<string, string> s_biomeNames = new(StringComparer.Ordinal);

    public static void Init(PopulationData pop, string modFolder, Action<string> log)
    {
        s_pop = pop;
        s_log = log;
        s_capturePath = Path.Combine(modFolder, "captured-scenes.json");
        (Iconic, AllBiomes, Towns) = ScoutCore.BuildCatalog(pop);

        s_biomeNames.Clear();
        if (pop.Biomes is { } bm)
            foreach (var g in bm.Groups) s_biomeNames[g.Id] = g.Name;

        CapturedCount = ScoutCore.LoadCaptured(s_capturePath).Count;
        log($"catalog ready: {Iconic.Count} iconic, {AllBiomes.Count} biomes, {Towns.Count} towns; {CapturedCount} captured scenes in {s_capturePath}");
    }

    /// <summary>The BIOME_GROUP id and name under (x, z); empty before the catalog is read or off every painted region.</summary>
    internal static (string Id, string Name) BiomeAt(Vector2 at)
    {
        string id = s_pop?.BiomeGroupAt(at) ?? "";
        return (id, s_biomeNames.TryGetValue(id, out var name) ? name : "");
    }

    #region Joined game (multiplayer)

    /// <summary>
    /// The note for a joined game: scouting moves the game's own camera, squad and title files, which a replica doesn't have.
    /// </summary>
    public const string JoinedNote = "PZA's Scene Scouter multiplayer: scouting and capture are not available in a joined game (a single player "
        + "dev tool: it needs the game's own world); they stay off until you play single player.";

    /// <summary>
    /// True while this game is a joined server's replica (read once a frame in <see cref="OnApplyCamera"/>).
    /// </summary>
    static volatile bool s_joined;

    /// <summary>
    /// True while this game is a joined server's replica.
    /// </summary>
    public static bool Joined => s_joined;

    /// <summary>
    /// The note was logged for this join; armed again when a local game is back.
    /// </summary>
    static bool s_noted;

    /// <summary>
    /// The host seen last frame, for the message line.
    /// </summary>
    static object? s_host;

    /// <summary>
    /// Refuses a scouting action in a joined game: the note goes to the status line and the game's message line. True when refused.
    /// </summary>
    public static bool Refused()
    {
        if (!s_joined) return false;

        LastStatus = JoinedNote;
        if (s_host is { } host) Access.Notice(host, JoinedNote);
        return true;
    }

    static void WatchJoin(object host)
    {
        s_host = host;
        bool joined = Access.Joined(host);
        if (joined == s_joined) return;

        s_joined = joined;
        if (!joined)
        {
            s_noted = false;
            return;
        }

        // Joined: drop anything queued before the switch and leave scouting.
        s_queue.Clear();
        Scouting = false;
        LastStatus = JoinedNote;
        if (s_noted) return;

        s_noted = true;
        s_log(JoinedNote);
    }

    #endregion

    public static void QueueTeleport(ScoutSpot spot)
    {
        if (Refused()) return;
        LastSpotName = spot.Label;
        s_queue.Enqueue(new PendingAction("goto", spot.Position, spot.Label, ""));
    }

    public static void QueueCameraCode(string code, string label)
    {
        if (Refused()) return;
        LastSpotName = label;
        s_queue.Enqueue(new PendingAction("code", Vector3.Zero, label, code));
    }

    public static void QueueReturn()
    {
        if (Refused()) return;
        s_queue.Enqueue(new PendingAction("back", Vector3.Zero, "", ""));
    }

    public static void QueueCapture(string note = "")
    {
        if (Refused()) return;
        s_queue.Enqueue(new PendingAction("capture", Vector3.Zero, LastSpotName, note));
    }

    // ---- Placing the title's actors (0.5.0): the ground under the crosshair at the screen's centre, facing the camera ----

    /// <summary>The camera of the last frame (eye, forward, field of view) for the window's crosshair and labels.</summary>
    public static Vector3 LastEye { get; private set; }
    public static Vector3 LastForward { get; private set; } = Vector3.UnitZ;
    public static float LastFov { get; private set; } = 50f * MathF.PI / 180f;
    public static string CapturePath => s_capturePath;

    /// <summary>Sets actor <paramref name="key"/> of scene <paramref name="sceneIndex"/> on the ground under the crosshair, facing the camera.</summary>
    public static void QueuePlace(int sceneIndex, string key)
    {
        if (Refused()) return;
        s_queue.Enqueue(new PendingAction("place", Vector3.Zero, key, sceneIndex.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Turns actor <paramref name="key"/> a further 45 degrees (clockwise seen from above).</summary>
    public static void QueueTurn(int sceneIndex, string key)
    {
        if (Refused()) return;
        s_queue.Enqueue(new PendingAction("turn", Vector3.Zero, key, sceneIndex.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Clears actor <paramref name="key"/>: the title places it itself again.</summary>
    public static void QueueClear(int sceneIndex, string key)
    {
        if (Refused()) return;
        s_queue.Enqueue(new PendingAction("clear", Vector3.Zero, key, sceneIndex.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>Raised (host thread) after a placement was written; the window and the title re-read the file.</summary>
    public static event Action? PlacementsChanged;

    /// <summary>
    /// Where the view ray from <paramref name="eye"/> along <paramref name="forward"/> first meets the ground, marching 2 units at a time out to
    /// 20000 (the title's own ground ray, TitleComposition.GroundUnder); null when it never does (looking at the sky).
    /// </summary>
    public static Vector3? GroundUnderRay(Vector3 eye, Vector3 forward, Func<float, float, float> ground)
    {
        if (forward.LengthSquared() < 1e-8f) return null;
        forward = Vector3.Normalize(forward);
        for (float t = 2; t < 20000; t += 2)
        {
            var p = eye + forward * t;
            float y = ground(p.X, p.Z);
            if (p.Y <= y) return p with { Y = y };
        }
        return null;
    }

    /// <summary>The facing (radians, the game's: atan2(x, z) toward) from <paramref name="at"/> to <paramref name="eye"/>.</summary>
    public static float FacingToward(Vector3 at, Vector3 eye) => MathF.Atan2(eye.X - at.X, eye.Z - at.Z);

    static void PlaceActor(object host, WorldCamera cam, string kind, string key, int index)
    {
        try
        {
            ActorPlace? place = null;
            if (kind == "place")
            {
                if (GroundUnderRay(cam.Eye, cam.Forward, (x, z) => Access.GroundAt(host, x, z)) is not { } p)
                {
                    LastStatus = "Place: the crosshair is not on the ground (tilt the camera down).";
                    return;
                }
                place = new ActorPlace(MathF.Round(p.X, 1), MathF.Round(p.Y, 1), MathF.Round(p.Z, 1), MathF.Round(FacingToward(p, cam.Eye), 4));
            }
            else if (kind == "turn")
            {
                var scenes = ScoutCore.LoadCapturedStrict(s_capturePath);
                if ((uint)index >= (uint)scenes.Count || scenes[index].Actors?.GetValueOrDefault(key) is not { } old)
                {
                    LastStatus = $"Turn: {key} is not placed yet (SET HERE first).";
                    return;
                }
                float yaw = old.Yaw + MathF.PI / 4;
                if (yaw > MathF.PI) yaw -= MathF.Tau;
                place = old with { Yaw = MathF.Round(yaw, 4) };
            }

            ScoutCore.SetActor(s_capturePath, index, key, place);
            LastStatus = place is null ? $"Scene {index + 1}: {key} cleared (the title places it itself)."
                : string.Format(CultureInfo.InvariantCulture, "Scene {0}: {1} at ({2:0}, {3:0}, {4:0}) facing {5:0} deg, {6:0} m from the camera",
                    index + 1, key, place.X, place.Y, place.Z, place.Yaw * 180 / MathF.PI, Vector3.Distance(place.At, cam.Eye) / 10);
            s_log(LastStatus);
            TitleSwitcher.Reload();
            TitleSwitcher.Restage();
            PlacementsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            LastStatus = $"Placing failed ({ex.Message}); captured-scenes.json is unchanged.";
            s_log(LastStatus);
        }
    }

    public static void OnUpdateCameraLeash(object host)
    {
        if (!Scouting) return;
        var session = Access.Session(host);
        if (session?.Camera?.Leash is { } leash) leash.Enabled = false;
    }

    public static void OnApplyCamera(object host, CameraState state)
    {
        WatchJoin(host);
        var session = Access.Session(host);
        var cam = Access.Camera(host);
        if (session is null || cam is null) return;

        // Process any queued teleport / capture / return on the host thread
        while (s_queue.TryDequeue(out var act))
        {
            switch (act.Kind)
            {
                case "goto":
                    TeleportTo(host, session, cam, act.Pos, act.Label);
                    break;
                case "code":
                    TeleportToCode(host, session, cam, act.CodeOrNote, act.Label);
                    break;
                case "back":
                    ReturnToSquad(host, session);
                    break;
                case "capture":
                    CaptureCurrent(host, session, cam, act.Label, act.CodeOrNote);
                    break;
                case "place" or "turn" or "clear":
                    PlaceActor(host, cam, act.Kind, act.Label, int.Parse(act.CodeOrNote, CultureInfo.InvariantCulture));
                    break;
            }
        }

        // Update live readout
        (LastEye, LastForward, LastFov) = (cam.Eye, cam.Forward, cam.FieldOfView);
        CurrentCameraCode = WorldCameraCode.Encode(cam);
        float yawDeg = cam.Yaw * 180f / MathF.PI;
        float pitchDeg = cam.Pitch * 180f / MathF.PI;
        var e = cam.Eye;
        var t = cam.Target;
        CurrentPoseText = string.Format(CultureInfo.InvariantCulture,
            "Eye ({0:0}, {1:0}, {2:0})  Yaw {3:0.0}  Pitch {4:0.0}  Dist {5:0}  FOV {6:0}",
            e.X, e.Y, e.Z, yawDeg, pitchDeg, cam.Distance, cam.FieldOfView * 180f / MathF.PI);

        if (s_pop is not null)
        {
            string bId = s_pop.BiomeGroupAt(new Vector2(t.X, t.Z))
                ?? s_pop.BiomeGroupAt(new Vector2(e.X, e.Z))
                ?? "";
            CurrentBiomeId = bId;
            CurrentBiomeName = bId.Length > 0 && s_biomeNames.TryGetValue(bId, out var bn) ? bn : "(unknown)";
        }
    }

    static void TeleportTo(object host, WorldSession session, WorldCamera cam, Vector3 pos, string label)
    {
        s_savedRig ??= session.Camera.Save();
        Scouting = true;
        session.Camera.Leash.Enabled = false;

        float groundY = Access.GroundAt(host, pos.X, pos.Z);
        float y = pos.Y != 0 ? MathF.Max(pos.Y, groundY) : groundY;
        var target = new Vector3(pos.X, y + 60f, pos.Z);

        // Scenic initial framing: ~1800 units back, looking slightly down at the landmark/biome center, in Free Cam so you can fly freely.
        const float yaw = 0.6f, pitch = 0.25f, dist = 1800f;
        session.Camera.Place(new Vector2(target.X, target.Z), yaw, pitch, dist, target.Y);
        session.Camera.TakeOver(session.Camera.Current, strategy: false);
        cam.Target = target;
        cam.Yaw = yaw;
        cam.Pitch = pitch;
        cam.Distance = dist;

        LastStatus = $"Teleported to {label} ({pos.X:0}, {pos.Z:0}) — Free Cam ON, Leash OFF";
        s_log(LastStatus);
        Access.Notice(host, $"Scene Scout: {label} (Free Cam)");
    }

    static void TeleportToCode(object host, WorldSession session, WorldCamera cam, string code, string label)
    {
        if (WorldCameraCode.Decode(code) is not { } pose)
        {
            LastStatus = $"Invalid camera code: {code}";
            s_log(LastStatus);
            return;
        }
        s_savedRig ??= session.Camera.Save();
        Scouting = true;
        session.Camera.Leash.Enabled = false;

        session.Camera.Place(new Vector2(pose.Target.X, pose.Target.Z), pose.Yaw, pose.Pitch, pose.Distance, pose.Target.Y);
        session.Camera.TakeOver(session.Camera.Current, strategy: false);
        WorldCameraCode.Apply(pose, cam);
        cam.FieldOfView = 50f * MathF.PI / 180f;

        LastStatus = $"Jumped to {label} ({pose.Target.X:0}, {pose.Target.Z:0})";
        s_log(LastStatus);
        Access.Notice(host, $"Scene Scout: {label}");
    }

    static void ReturnToSquad(object host, WorldSession session)
    {
        Scouting = false;
        if (s_savedRig is { } saved)
        {
            session.Camera.Restore(saved);
            s_savedRig = null;
            LastStatus = "Returned camera to squad (Leash restored).";
        }
        else
        {
            LastStatus = "No saved camera to restore.";
        }
        s_log(LastStatus);
        Access.Notice(host, LastStatus);
    }

    static void CaptureCurrent(object host, WorldSession session, WorldCamera cam, string spotName, string note)
    {
        string code = WorldCameraCode.Encode(cam);
        var t = cam.Target;
        var e = cam.Eye;
        string bId = s_pop?.BiomeGroupAt(new Vector2(t.X, t.Z))
            ?? s_pop?.BiomeGroupAt(new Vector2(e.X, e.Z))
            ?? "";
        string bName = bId.Length > 0 && s_biomeNames.TryGetValue(bId, out var bn) ? bn : "Unknown";
        float hour = (float)session.Clock.HourOfDay;

        var scene = new CapturedScene(
            BiomeId: bId,
            BiomeName: bName,
            SpotName: string.IsNullOrWhiteSpace(spotName) ? bName : spotName,
            CameraCode: code,
            Target: [MathF.Round(t.X, 1), MathF.Round(t.Y, 1), MathF.Round(t.Z, 1)],
            Eye: [MathF.Round(e.X, 1), MathF.Round(e.Y, 1), MathF.Round(e.Z, 1)],
            YawDeg: MathF.Round(cam.Yaw * 180f / MathF.PI, 2),
            PitchDeg: MathF.Round(cam.Pitch * 180f / MathF.PI, 2),
            Distance: MathF.Round(cam.Distance, 1),
            FovDeg: MathF.Round(cam.FieldOfView * 180f / MathF.PI, 1),
            Hour: MathF.Round(hour, 2),
            Note: note,
            CapturedUtc: DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));

        try
        {
            CapturedCount = ScoutCore.AppendCaptured(s_capturePath, scene);
            LastStatus = $"CAPTURED #{CapturedCount} [{bName}]: {code}";
            s_log($"CAPTURED #{CapturedCount} biome={bName} ({bId}) code={code} file={s_capturePath}");
            Access.Notice(host, $"Captured #{CapturedCount}: {bName}");
        }
        catch (Exception ex)
        {
            LastStatus = $"Capture failed: {ex.Message}";
            s_log(LastStatus);
        }
    }
}
