// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Reflection access to GameHost, Camera, Session, Scene.GroundAt, and UpdateCameraLeash (works on both 0.26.2 and 0.26.3+/0.27.0).
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Game.Host.Cameras;
using Meitou.Game.Host.Input;
using Meitou.Game.Rendering.Frame;
using PZA.MeitouUi;

namespace PZA.SceneScout.Meitou;

public static class Access
{
    public static Type GameHost = null!;
    public static MethodInfo ApplyCamera = null!;
    public static MethodInfo? UpdateCameraLeash;

    /// GameHost.Session: a WorldSession field to Meitou 0.27.1-nightly.20261211.2, a ClientSession field after (PzaSession); null on a replica.
    public static PzaSessionGetter Session = null!;

    /// <summary>
    /// GameHost.Session as stored, typed object: a WorldSession in a local game (single player or a server's host), another ClientSession on a
    /// joined server's replica (Meitou 0.27.1 nightlies). A field before 0.27.1-nightly.20261212.2, a field or property after.
    /// </summary>
    static Func<object, object?>? s_rawSession;
    public static AccessTools.FieldRef<object, WorldCamera> Camera = null!;
    public static AccessTools.FieldRef<object, object> Player = null!;
    public static AccessTools.FieldRef<object, object>? Scene;
    static MethodInfo? s_groundAt;
    static MethodInfo? s_notice;

    public static List<string> ResolveAll()
    {
        var missing = new List<string>();
        var game = typeof(WorldSession).Assembly;
        GameHost = game.GetType("Meitou.Game.GameHost")!;
        var player = game.GetType("Meitou.Game.PlayerInterface");
        if (GameHost is null) missing.Add("type Meitou.Game.GameHost");
        if (player is null) missing.Add("type Meitou.Game.PlayerInterface");
        if (missing.Count > 0) return missing;

        ApplyCamera = Need(PzaHostShape.Find(GameHost!, "ApplyCamera", [typeof(CameraState)], out _),
            "GameHost.ApplyCamera(CameraState) (or CameraSync)", missing);
        UpdateCameraLeash = PzaHostShape.Find(GameHost!, "UpdateCameraLeash", [typeof(bool)], out _);

        if (PzaSession.Bind(GameHost) is { } session) Session = session;
        else missing.Add("GameHost.Session (" + PzaSession.Shape(GameHost) + ")");
        s_rawSession = RawSessionReader(GameHost!);
        if (s_rawSession is null) missing.Add("GameHost.Session (raw read)");
        Camera = Field<WorldCamera>(GameHost!, "Camera", missing);

        var pf = AccessTools.Field(GameHost, "Player");
        if (pf is null || pf.FieldType != player) missing.Add("field GameHost.Player");
        else Player = AccessTools.FieldRefAccess<object, object>(pf);

        var sf = AccessTools.Field(GameHost, "Scene");
        if (sf is not null)
        {
            Scene = AccessTools.FieldRefAccess<object, object>(sf);
            s_groundAt = AccessTools.Method(sf.FieldType, "GroundAt", [typeof(float), typeof(float)]);
        }

        s_notice = AccessTools.Method(player!, "Notice", [typeof(string), typeof(bool), typeof(string)]);
        return missing;
    }

    public static float GroundAt(object host, float x, float z)
    {
        try
        {
            if (Scene is not null && s_groundAt is not null && Scene(host) is { } scene)
                if (s_groundAt.Invoke(scene, [x, z]) is float y && float.IsFinite(y)) return y;
        }
        catch { }
        return 0f;
    }

    /// <summary>
    /// True on a joined server's replica: the host holds a session that is not a WorldSession. A failed read counts as not joined.
    /// </summary>
    public static bool Joined(object host)
    {
        try
        {
            return s_rawSession?.Invoke(host) is { } session && session is not WorldSession;
        }
        catch
        {
            return false;
        }
    }

    static Func<object, object?>? RawSessionReader(Type owner)
    {
        if (AccessTools.Field(owner, "Session") is { IsStatic: false } f) return f.GetValue;
        if (AccessTools.Property(owner, "Session") is { GetMethod.IsStatic: false } p) return o => p.GetValue(o);
        return null;
    }

    public static void Notice(object host, string text)
    {
        try
        {
            if (s_notice is not null && Player(host) is { } p)
                s_notice.Invoke(p, [text, false, "pza.scenescout"]);
        }
        catch { }
    }

    static MethodInfo Need(MethodInfo? m, string name, List<string> missing)
    {
        if (m is null) missing.Add("method " + name);
        return m!;
    }

    static AccessTools.FieldRef<object, T> Field<T>(Type t, string name, List<string> missing)
    {
        var f = AccessTools.Field(t, name);
        if (f is null || f.FieldType != typeof(T)) { missing.Add($"field {t.Name}.{name}"); return null!; }
        return AccessTools.FieldRefAccess<T>(t, name);
    }
}
