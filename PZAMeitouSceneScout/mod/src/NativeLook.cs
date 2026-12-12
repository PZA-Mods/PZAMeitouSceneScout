// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Native weather and time in a picked title scene (setting on by default). Meitou's TitleScreen.DrawTitleWorld dresses the title in its own sky
// (SkyWeather.Default, cloud cover 0.38, no regional weather (Gpu.Weather = null), placed fog hidden, the sun turned into the view, moon fill,
// thick warm air, warm fill on the characters) at 0.75 h after sunrise, then calls WorldFrame.Draw and puts everything back in a finally.
// Rather than copying that method, three small hooks:
//   - a prefix on DrawTitleWorld notes the world's own values before the title overrides them (and a finalizer forgets them);
//   - a prefix on WorldFrame.Draw, called inside it, puts those own values back for this one draw and sets the hour to the scene's captured
//     hour (unless a scene transition is fading the hour). The world's weather then runs as in play: WorldWeather.Update samples the weather
//     region at the camera's eye, so the title camera's region gives the sky, clouds, fog and weather particles;
//   - a prefix on the TitleHour getter answers the captured hour, so the loading sky that fades into the title and a new game's load agree.
// DrawTitleWorld's finally then restores the same values it found. Only a picked scene is touched: Meitou's own view is drawn as before.
// 0.3.3: the title draws with its own particle scene (its dust, kept apart from the map's effect placers), so a picked scene lost the map's
// placed effects (Black Desert City's fire plumes, smoke, steam). The draw prefix now also gives the frame the world's particle scene (its
// placers are set when the renderer is built and spawn round whatever camera Update is given: WorldFrame's particle stage updates it with
// the title camera) with its density and weather-particle switch, and an animation clock that carries on from that scene's last update (its
// step is clamped to 0..0.25 s, so the title's real-time clock, behind the game's, would hold it still). The menu dust and the twister easter
// egg's funnels live in the title's scene, so they don't show in a picked scene.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Game.Rendering.Post;
using Meitou.Data.World;
using Meitou.Game.Rendering.Sky;

namespace PZA.SceneScout.Meitou;

static class NativeLook
{
    static Action<string> s_log = _ => { };

    /// <summary>The captured hour to show (0-24), or null: Meitou's title look. Set by TitleSwitcher.</summary>
    internal static Func<float?> Hour = () => null;

    static FieldInfo? s_host, s_gpu, s_scene, s_transitions;
    static FieldInfo? s_sky, s_weather, s_fog, s_chars, s_post, s_clock;
    static FieldInfo? s_presentation;
    static PropertyInfo? s_hidePlaced, s_fill;
    static FieldInfo? s_particles, s_density, s_weatherParticles, s_makeParticles, s_lastSeconds;
    static double s_worldSeconds = double.NaN;
    static long s_lastTicks;

    sealed class Own
    {
        public object Gpu = null!, Scene = null!;
        public SkyRenderer Sky = null!;
        public SkyWeather Weather = null!;
        public float? Coverage;
        public Vector2 Wind;
        public object? Regions;
        public object? Clock;
        public PostOptions? Shafts;
        public float Air, Strength;
        public Vector3 Balance;
        public object? Host;
        public object? Particles;
        public float Density;
        public bool WeatherParticles;
    }

    [ThreadStatic] static Own? t_own;
    static int s_drawn, s_failed;

    /// <summary>Resolves the members and patches; null when ready, else what is missing (then nothing is patched).</summary>
    internal static string? Init(Harmony h, Action<string> log)
    {
        s_log = log;
        var (draw, title, hour, frame, missing) = Resolve();
        if (missing is not null) return missing;
        h.Patch(draw, prefix: Hook(nameof(DrawTitlePrefix)), finalizer: Hook(nameof(DrawTitleFinalizer)));
        h.Patch(frame, prefix: Hook(nameof(FrameDrawPrefix)));
        h.Patch(hour, prefix: Hook(nameof(TitleHourPrefix)));
        _ = title;
        return null;
    }

    static HarmonyMethod Hook(string name) => new(AccessTools.Method(typeof(NativeLook), name));

    /// <summary>The members the hooks need in this Meitou (the offline check calls it too).</summary>
    internal static (MethodInfo? DrawTitle, Type? Title, MethodInfo? Hour, MethodInfo? FrameDraw, string? Missing) Resolve()
    {
        var game = typeof(global::Meitou.Game.Host.WorldSession).Assembly;
        var title = game.GetType("Meitou.Game.Title.TitleScreen");
        var hostType = game.GetType("Meitou.Game.GameHost");
        var frame = game.GetType("Meitou.Game.Rendering.Frame.WorldFrame");
        if (title is null || hostType is null || frame is null) return (null, null, null, null, "TitleScreen / GameHost / WorldFrame");
        var drawTitle = AccessTools.Method(title, "DrawTitleWorld", [typeof(int), typeof(int)]);
        var hour = AccessTools.PropertyGetter(title, "TitleHour");
        var draw = AccessTools.GetDeclaredMethods(frame).FirstOrDefault(m => m.Name == "Draw" && m.IsStatic && m.GetParameters() is { Length: >= 7 } p
            && p[6].Name == "hour" && p[6].ParameterType == typeof(float));
        s_host = AccessTools.GetDeclaredFields(title).FirstOrDefault(f => !f.IsStatic && f.FieldType == hostType);
        s_gpu = AccessTools.Field(hostType, "Gpu");
        s_scene = AccessTools.Field(hostType, "Scene");
        s_transitions = AccessTools.Field(hostType, "Transitions");
        s_presentation = s_transitions is null ? null : AccessTools.Field(s_transitions.FieldType, "PresentationHour");
        if (s_gpu is not null)
        {
            s_sky = AccessTools.Field(s_gpu.FieldType, "Sky");
            s_weather = AccessTools.Field(s_gpu.FieldType, "Weather");
            s_fog = AccessTools.Field(s_gpu.FieldType, "FogVolumes");
            s_chars = AccessTools.Field(s_gpu.FieldType, "Characters");
            s_post = AccessTools.Field(s_gpu.FieldType, "Post");
        }
        s_clock = s_scene is null ? null : AccessTools.Field(s_scene.FieldType, "Clock");
        s_hidePlaced = s_fog is null ? null : AccessTools.Property(s_fog.FieldType, "HidePlaced");
        s_fill = s_chars is null ? null : AccessTools.Property(s_chars.FieldType, "Fill");
        if (s_gpu is not null)
        {
            s_particles = AccessTools.Field(s_gpu.FieldType, "Particles");
            s_density = AccessTools.Field(s_gpu.FieldType, "ParticleDensity");
            s_weatherParticles = AccessTools.Field(s_gpu.FieldType, "WeatherParticles");
            s_makeParticles = AccessTools.Field(s_gpu.FieldType, "MakeParticles");
        }
        s_lastSeconds = s_particles is null ? null : AccessTools.Field(s_particles.FieldType, "_lastSeconds");

        var gone = new List<string>();
        if (drawTitle is null) gone.Add("TitleScreen.DrawTitleWorld(int, int)");
        if (hour is null) gone.Add("TitleScreen.TitleHour");
        if (draw is null) gone.Add("WorldFrame.Draw(.., float hour, ..)");
        if (s_host is null) gone.Add("TitleScreen's host");
        if (s_gpu is null || s_scene is null) gone.Add("GameHost.Gpu / Scene");
        if (s_sky is null || s_sky.FieldType != typeof(SkyRenderer)) gone.Add("WorldGpu.Sky");
        if (s_weather is null) gone.Add("WorldGpu.Weather");
        if (s_clock is null) gone.Add("WorldScene.Clock");
        if (s_fog is null || s_hidePlaced is null) gone.Add("FogVolumes.HidePlaced");
        if (s_chars is null || s_fill is null) gone.Add("CharacterRenderer.Fill");
        if (s_post is null) gone.Add("WorldGpu.Post");
        if (s_particles is null || s_density?.FieldType != typeof(float) || s_weatherParticles?.FieldType != typeof(bool) || s_makeParticles is null)
            gone.Add("WorldGpu.Particles / ParticleDensity / WeatherParticles / MakeParticles");
        if (s_lastSeconds?.FieldType != typeof(double)) gone.Add("ParticleRenderer._lastSeconds");
        if (draw is not null && !draw.GetParameters().Any(p => p.Name == "time" && p.ParameterType == typeof(float))) gone.Add("WorldFrame.Draw(.., float time, ..)");
        return (drawTitle, title, hour, draw, gone.Count == 0 ? null : string.Join(", ", gone));
    }

    static void DrawTitlePrefix(object __instance)
    {
        t_own = null;
        if (Hour() is null) return;
        try
        {
            var host = s_host!.GetValue(__instance);
            if (host is null || s_gpu!.GetValue(host) is not { } gpu || s_scene!.GetValue(host) is not { } scene) return;
            if (s_sky!.GetValue(gpu) is not SkyRenderer sky) return;
            var post = s_post!.GetValue(gpu) as PostProcess;
            var shafts = post?.Options;
            t_own = new Own
            {
                Host = host, Gpu = gpu, Scene = scene, Sky = sky, Weather = sky.Weather, Coverage = sky.CloudCoverage, Wind = sky.CloudWind,
                Regions = s_weather!.GetValue(gpu), Clock = s_clock!.GetValue(scene),
                Shafts = shafts, Air = shafts?.ShaftAir ?? 0, Strength = shafts?.ShaftStrength ?? 0, Balance = shafts?.Balance ?? Vector3.One,
                // The world's particle scene (made now if the game never made it: MakeParticles returns the world's one).
                Particles = s_particles!.GetValue(gpu) ?? (s_makeParticles!.GetValue(gpu) as Delegate)?.DynamicInvoke(),
                Density = (float)s_density!.GetValue(gpu)!, WeatherParticles = (bool)s_weatherParticles!.GetValue(gpu)!,
            };
        }
        catch (Exception ex) { if (s_failed++ < 3) s_log("Native look: " + ex.Message); }
    }

    static Exception? DrawTitleFinalizer(Exception? __exception)
    {
        t_own = null;
        return __exception;
    }

    static void FrameDrawPrefix(object gpu, ref float hour, ref float time)
    {
        if (t_own is not { } own || !ReferenceEquals(gpu, own.Gpu)) return;
        t_own = null;   // the title's one draw
        try
        {
            var sky = own.Sky;
            (sky.Weather, sky.CloudCoverage, sky.CloudWind, sky.PlanetTurn, sky.PlanetFill) = (own.Weather, own.Coverage, own.Wind, Quaternion.Identity, 0);
            s_weather!.SetValue(own.Gpu, own.Regions);
            s_clock!.SetValue(own.Scene, own.Clock);
            if (s_fog!.GetValue(own.Gpu) is { } fog) s_hidePlaced!.SetValue(fog, false);
            if (s_chars!.GetValue(own.Gpu) is { } chars) s_fill!.SetValue(chars, Vector3.Zero);
            if (own.Shafts is { } shafts) (shafts.ShaftAir, shafts.ShaftStrength, shafts.Balance) = (own.Air, own.Strength, own.Balance);
            if (own.Particles is { } world)
            {
                s_particles!.SetValue(own.Gpu, world);
                s_density!.SetValue(own.Gpu, own.Density);
                s_weatherParticles!.SetValue(own.Gpu, own.WeatherParticles);
                time = (float)(WorldSeconds(world) / SecondsPerTimeUnit % 1e4);
            }

            bool fading = s_transitions?.GetValue(own.Host) is { } tr && s_presentation?.GetValue(tr) is float;
            if (!fading && Hour() is float h) hour = h;
            if (s_drawn++ == 0)
                s_log($"Native look: the picked scene is drawn under its region's own weather at {hour:0.00} h{(own.Regions is null ? " (this world has no weather regions)" : "")}" +
                    (own.Particles is null ? "; no world particle scene" : "; with the world's particles (map effects: fires, smoke, steam)"));
        }
        catch (Exception ex) { if (s_failed++ < 3) s_log("Native look: " + ex.Message); }
    }

    static bool TitleHourPrefix(ref float __result)
    {
        if (Hour() is not float h) return true;
        __result = h;
        return false;
    }

    /// <summary>WorldFrame.Draw's time unit: 1/600 s (its time is seconds / 600).</summary>
    const double SecondsPerTimeUnit = 600;

    /// <summary>
    /// The world particle scene's clock for this frame: from its last update on (game seconds when the game drew it last), forward by the real time
    /// since the title's last frame (at most 0.25 s), so its step is never held at 0 by a clock behind it.
    /// </summary>
    internal static double WorldSeconds(object particles)
    {
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        double step = s_lastTicks == 0 ? 0 : Math.Clamp((now - s_lastTicks) / (double)System.Diagnostics.Stopwatch.Frequency, 0, 0.25);
        s_lastTicks = now;
        double last = s_lastSeconds?.GetValue(particles) is double l && !double.IsNaN(l) ? l : double.NaN;
        if (double.IsNaN(s_worldSeconds) || !double.IsNaN(last) && Math.Abs(last - s_worldSeconds) > 1) s_worldSeconds = double.IsNaN(last) ? 0 : last;
        s_worldSeconds += step;
        return s_worldSeconds;
    }

    /// <summary>Logs the next frame again (a new pick).</summary>
    internal static void Relog() => s_drawn = 0;
}
