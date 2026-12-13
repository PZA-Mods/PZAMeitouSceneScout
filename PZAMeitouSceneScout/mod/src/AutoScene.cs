// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later).
// 0.8.0: Settings > Mods > "Title scene" = "From my last save": the title shows the captured scene of where the player's squad was in the save
// Continue loads. The save is the one Meitou's own title names (PlayerInterface.Frontend.ContinueSlot, else UserConfig.ContinueFolder, its
// own rule); before the title shows, the newest save of Meitou's save folder is read ahead on a worker so the first title frame is already
// right. The read and the choice are SaveScene.cs; this file only finds the save, runs the read off the frame thread and hands the scene to
// TitleSwitcher. With no Continue save (a fresh install, a client joined to a server: no local saves), a save that does not read, or no
// scene near or in the squad's region, the title keeps the scene picked by hand.
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Save;
using Meitou.Game.Host.Cameras;
using Meitou.Game.Rendering.Frame;
using Meitou.Simulation.Saving;

namespace PZA.SceneScout.Meitou;

internal static class AutoScene
{
    #region State

    /// <summary>
    /// The settings value of the automatic choice and of the hand pick.
    /// </summary>
    internal const string FromSave = "From my last save", ByHand = "Pick by hand";

    /// <summary>
    /// The log, the cache file (save-place-cache.json in the mod folder).
    /// </summary>
    static Action<string> s_log = _ => { };
    static string s_cacheFile = "";

    /// <summary>
    /// The save being read or last read (folder and quick.save time), its worker, and the choice it gave (null: none yet).
    /// </summary>
    static readonly object s_gate = new();
    static (string Folder, DateTime Modified) s_save;
    static Task<SavePlace?>? s_read;
    static bool s_applied;

    /// <summary>
    /// Reflection to Meitou's Continue save: PlayerInterface.Frontend, FrontendScreens.ContinueSlot, GameHost.Config / Install,
    /// UserConfig.ContinueFolder(GameInstall).
    /// </summary>
    static PropertyInfo? s_frontend;
    static FieldInfo? s_continueSlot, s_config, s_install;
    static MethodInfo? s_continueFolder;

    #endregion

    #region Entry points

    /// <summary>
    /// At mod start: binds Meitou's Continue members and reads the newest save of Meitou's save folder ahead (its cached place at once).
    /// </summary>
    internal static void Init(string folder, Action<string> log, bool read)
    {
        s_log = log;
        s_cacheFile = Path.Combine(folder, "save-place-cache.json");
        Bind();
        if (!read) return;

        try
        {
            if (TestSave() is { } test) Begin(test.Folder, test.Modified, "test save (PZA_SCOUT_TEST_SAVE)");
            else if (SaveCatalog.Scan(QuickSave.DefaultRoot).FirstOrDefault() is { } newest) Begin(newest.Folder, newest.ModifiedUtc, "newest save, read ahead");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            s_log("Title scene from the last save: the save folder could not be listed: " + e.Message);
        }
    }

    /// <summary>
    /// The title has come up (its first frame, or again after a game): the save Continue loads now, read when it is not the one read ahead.
    /// False when there is none (no local save, a joined server's client): the hand pick stays.
    /// </summary>
    internal static bool OnTitleShown(object host)
    {
        if (Access.Session?.Invoke(host) is null)
        {
            Forget("a client joined to a server (no local world): the scene picked by hand stays");
            return false;
        }

        if (ContinueSave(host) is not { } save)
        {
            Forget("no Continue save: the scene picked by hand stays");
            return false;
        }

        Begin(save.Folder, save.Modified, "the save Continue loads");
        return true;
    }

    /// <summary>
    /// On the frame thread: the scene the finished read chooses, once per read; null while it runs, after it was taken, or when it chose none
    /// (logged; the caller then keeps the hand pick). <paramref name="fallback"/> is true when the hand pick should be shown.
    /// </summary>
    internal static TitleScene? Take(IReadOnlyList<TitleScene> scenes, out bool fallback)
    {
        fallback = false;
        Task<SavePlace?>? read;
        lock (s_gate)
        {
            if (s_applied || s_read is not { IsCompleted: true }) return null;
            s_applied = true;
            read = s_read;
        }

        if (read.IsFaulted)
        {
            s_log("Title scene from the last save: the save did not read (" + read.Exception?.GetBaseException().Message + "): the scene picked by hand");
            fallback = true;
            return null;
        }

        return Choose(read.Result, scenes, out fallback);
    }

    /// <summary>
    /// The choice of the last read again (the setting was switched back to "From my last save"): taken anew by <see cref="Take"/>.
    /// </summary>
    internal static void Retake()
    {
        lock (s_gate) s_applied = false;
    }

    #endregion

    #region Finding the save

    /// <summary>
    /// Binds the members that name Meitou's Continue save; missing ones are logged (the read ahead still works).
    /// </summary>
    static void Bind()
    {
        var game = typeof(global::Meitou.Game.Host.WorldSession).Assembly;
        s_frontend = game.GetType("Meitou.Game.PlayerInterface") is { } player ? AccessTools.Property(player, "Frontend") : null;
        s_continueSlot = s_frontend is null ? null : AccessTools.Field(s_frontend.PropertyType, "ContinueSlot");
        s_config = AccessTools.Field(Access.GameHost, "Config");
        s_install = AccessTools.Field(Access.GameHost, "Install");
        s_continueFolder = s_config is null || s_install is null ? null : AccessTools.Method(s_config.FieldType, "ContinueFolder", [s_install.FieldType]);

        if (s_continueSlot is null && s_continueFolder is null)
            s_log("Title scene from the last save: Meitou's Continue save not found in this Meitou; the newest save is used");
    }

    /// <summary>
    /// The save Continue loads (its folder and quick.save time): the title's ContinueSlot, else UserConfig.ContinueFolder, else the newest save.
    /// </summary>
    static (string Folder, DateTime Modified)? ContinueSave(object host)
    {
        try
        {
            if (TestSave() is { } test) return test;
            if (Access.Player(host) is { } player && s_frontend?.GetValue(player) is { } frontend && s_continueSlot?.GetValue(frontend) is SaveSlot slot)
                return (slot.Folder, slot.ModifiedUtc);

            if (s_continueFolder is not null && s_config!.GetValue(host) is { } config
                && s_continueFolder.Invoke(config, [s_install!.GetValue(host)]) is string { Length: > 0 } folder)
            {
                string quick = Path.Combine(folder, SaveFolder.QuickSaveName);
                return File.Exists(quick) ? (Path.GetFullPath(folder), File.GetLastWriteTimeUtc(quick)) : null;
            }

            return SaveCatalog.Scan(QuickSave.DefaultRoot).FirstOrDefault() is { } newest ? (newest.Folder, newest.ModifiedUtc) : null;
        }
        catch (Exception e)
        {
            s_log("Title scene from the last save: the Continue save could not be found: " + e.GetBaseException().Message);
            return null;
        }
    }

    /// <summary>
    /// Headless runs only: the save folder in PZA_SCOUT_TEST_SAVE (a copy) stands for the Continue save, since a run cannot move Meitou's save
    /// folder off the player's own. Null when the variable is unset or the folder has no quick.save.
    /// </summary>
    static (string Folder, DateTime Modified)? TestSave()
    {
        if (Environment.GetEnvironmentVariable("PZA_SCOUT_TEST_SAVE") is not { Length: > 0 } folder) return null;

        string quick = Path.Combine(folder, SaveFolder.QuickSaveName);
        return File.Exists(quick) ? (Path.GetFullPath(folder), File.GetLastWriteTimeUtc(quick)) : null;
    }

    /// <summary>
    /// Reads <paramref name="folder"/> (written at <paramref name="modified"/>) on a worker, unless it is the save already read or being read; a
    /// cached place answers at once.
    /// </summary>
    static void Begin(string folder, DateTime modified, string why)
    {
        folder = Path.GetFullPath(folder);
        lock (s_gate)
        {
            if (s_read is not null && string.Equals(s_save.Folder, folder, StringComparison.OrdinalIgnoreCase) && s_save.Modified == modified) return;
            s_save = (folder, modified);
            s_applied = false;

            if (SavePlaces.Cached(s_cacheFile, folder, modified) is { } cached)
            {
                s_read = Task.FromResult<SavePlace?>(cached with { How = cached.How + "; cached" });
                return;
            }

            s_read = Task.Run(() => ReadAndRemember(folder, modified));
        }

        s_log($"Title scene from the last save: reading '{Path.GetFileName(folder)}' ({why})");
    }

    /// <summary>
    /// The worker: the save's place, kept in the cache file.
    /// </summary>
    static SavePlace? ReadAndRemember(string folder, DateTime modified)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var place = SavePlaces.Read(folder, modified);
        if (place is null) return null;

        try
        {
            SavePlaces.Remember(s_cacheFile, place);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        return place with { How = $"{place.How}; read in {watch.ElapsedMilliseconds} ms" };
    }

    /// <summary>
    /// Drops the save read ahead (the title has none to continue) and logs why, once.
    /// </summary>
    static void Forget(string why)
    {
        lock (s_gate)
        {
            if (s_read is null && s_applied) return;
            s_read = null;
            s_applied = true;
        }

        s_log("Title scene from the last save: " + why);
    }

    #endregion

    #region Choosing the scene

    /// <summary>
    /// The scene for <paramref name="place"/> from <paramref name="scenes"/>, with the one log line that says which save, place, town and scene
    /// and why; null (and <paramref name="fallback"/>) when none fits.
    /// </summary>
    static TitleScene? Choose(SavePlace? place, IReadOnlyList<TitleScene> scenes, out bool fallback)
    {
        fallback = true;
        string save = Path.GetFileName(s_save.Folder);
        if (place is null)
        {
            s_log($"Title scene from the last save: '{save}' has no player squad or camera: the scene picked by hand");
            return null;
        }

        var at = new Vector2(place.Position.X, place.Position.Z);
        var (biomeId, biomeName) = ScoutDriver.BiomeAt(at);
        var spots = Spots(scenes);
        var towns = ScoutDriver.Towns.Select(t => new TownSpot(t.Label, new Vector2(t.Position.X, t.Position.Z))).ToList();
        var choice = SceneChoice.Choose(at, biomeId, place.Area, spots, towns);

        string region = biomeName.Length > 0 ? biomeName : place.Area;
        string squad = place.Squad.Length > 0 ? $"squad '{place.Squad}'" : "camera";
        string head = $"Title scene from the last save: '{save}' (written {new DateTime(place.ModifiedTicks, DateTimeKind.Utc):yyyy-MM-dd HH:mm} UTC), "
            + $"{squad} at {SceneChoice.Show(place.Position)} [{place.How}], region '{region}', town '{(choice.Town.Length > 0 ? choice.Town : "-")}'";
        if (choice.Scene is not { } spot)
        {
            s_log($"{head} -> no scene: {choice.Why}; the scene picked by hand");
            return null;
        }

        fallback = false;
        s_log($"{head} -> '{scenes[spot.Index].Name}': {choice.Why}");
        return scenes[spot.Index];
    }

    /// <summary>
    /// The scenes as the choice sees them: Meitou's own view at Okran's Pride (its pose's target) and every captured one, each with its region
    /// (the captured one's, else the BIOME_GROUP under its target).
    /// </summary>
    static List<SceneSpot> Spots(IReadOnlyList<TitleScene> scenes)
    {
        var spots = new List<SceneSpot>();
        for (int i = 0; i < scenes.Count; i++)
        {
            var s = scenes[i];
            string code = s.Code.Length > 0 ? s.Code : ScoutCore.DefaultTitleCode;
            if (WorldCameraCode.Decode(code) is not { } pose) continue;

            var target = new Vector2(pose.Target.X, pose.Target.Z);
            var (id, name) = s.BiomeId.Length > 0 ? (s.BiomeId, s.BiomeName) : ScoutDriver.BiomeAt(target);
            spots.Add(new SceneSpot(i, s.Name, target, id, name));
        }

        return spots;
    }

    #endregion
}
