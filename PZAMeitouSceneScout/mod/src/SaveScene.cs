// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later).
// 0.8.0: the title scene from the player's last save. Pure core, kept apart from the title patches (it needs only Meitou.Data) so it can be
// offered upstream on its own:
// - SavePlaces.Read: where the player's squad stood in a save, read from its quick.save without loading the world. The PLATOON records of
//   quick.save hold every squad's position (docs/formats/save.md "Player platoons"); the player's are those of the player faction
//   (SaveGame.PlayerFaction). The squad nearest the CAMERA record's pivot (`pos`) is the one the player was looking at; with no camera, the
//   first in the squad order. Parsing a 9 MB quick.save takes ~50 ms, so a read is cached by the save's folder and quick.save time.
// - SceneChoice.Choose: that place to a title scene: the scene of the town the squad is in, else the nearest scene within reach, else the
//   region's (the BIOME_GROUP under the squad, or the save's region banner), else none (the caller keeps the player's own pick).
using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Meitou.Data.Save;

namespace PZA.SceneScout.Meitou;

/// <summary>
/// A player squad as a save lists it: its name, position, member count, whether it is dead, and its place in the squad order.
/// </summary>
public sealed record SquadPlace(string Name, Vector3 Position, int Members, bool Dead, int SquadIndex);

/// <summary>
/// Where the player's squad stood in a save: the save's folder and quick.save time (UTC ticks), the position, the squad's name, the save's region
/// banner (CAMERA <c>area</c>) and how the place was found.
/// </summary>
public sealed record SavePlace(string Folder, long ModifiedTicks, Vector3 Position, string Squad, string Area, string How);

public static class SavePlaces
{
    #region Reading a save

    /// <summary>
    /// A squad this far (game units, 10 cm) from the camera pivot or nearer is "looked at"; past it, the camera was elsewhere (a free camera).
    /// </summary>
    public const float LookedAtReach = 30000;

    /// <summary>
    /// The player squad's place in the save at <paramref name="folder"/> (its quick.save written at <paramref name="modifiedUtc"/>); null when the
    /// save has no quick.save, no camera and no live player squad. Throws on a file that does not read.
    /// </summary>
    public static SavePlace? Read(string folder, DateTime modifiedUtc)
    {
        string quick = Path.Combine(folder, SaveFolder.QuickSaveName);
        if (!File.Exists(quick)) return null;

        var game = new SaveGame(SaveFile.Read(File.ReadAllBytes(quick)));
        string playerId = game.PlayerFaction?.Id ?? "";
        var squads = game.Platoons
            .Where(p => playerId.Length > 0 && p.FactionId == playerId)
            .Select(p => new SquadPlace(p.Record.StringId, p.Position, p.CharCount, p.IsDead,
                p.Record.Ints.TryGetValue("squad index", out int i) ? i : int.MaxValue))
            .ToList();
        Vector3? camera = game.Camera.Record.Vector3S.TryGetValue("pos", out var pos) ? pos : null;

        var (squad, how) = PickSquad(squads, camera);
        if (squad is not null) return new SavePlace(folder, modifiedUtc.Ticks, squad.Position, squad.Name, game.Camera.Area, how);
        if (camera is not { } at || !Finite(at) || at == Vector3.Zero) return null;
        return new SavePlace(folder, modifiedUtc.Ticks, at, "", game.Camera.Area, how);
    }

    /// <summary>
    /// The squad the player was with: of the live squads (not dead, members, a finite place off the origin), the one nearest the camera pivot
    /// within <see cref="LookedAtReach"/>; else the first in the squad order. Null (with "camera") when there is none; the caller then uses the
    /// camera pivot itself.
    /// </summary>
    public static (SquadPlace? Squad, string How) PickSquad(IReadOnlyList<SquadPlace> squads, Vector3? camera)
    {
        var live = squads.Where(Live).ToList();
        if (live.Count == 0) return (null, "camera pivot (no live player squad)");

        if (camera is { } c && Finite(c) && c != Vector3.Zero)
        {
            var near = live.MinBy(s => Flat(s.Position, c));
            if (near is not null && Flat(near.Position, c) <= LookedAtReach)
                return (near, $"squad nearest the camera ({Flat(near.Position, c):0} units)");
        }

        var first = live.OrderBy(s => s.SquadIndex).ThenBy(s => s.Name, StringComparer.Ordinal).First();
        return (first, "first squad in the squad order");
    }

    /// <summary>
    /// A squad with members, alive, at a finite place off the origin.
    /// </summary>
    static bool Live(SquadPlace s) => !s.Dead && s.Members > 0 && Finite(s.Position) && s.Position != Vector3.Zero;

    /// <summary>
    /// The ground distance (x, z) between two points.
    /// </summary>
    public static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new(a.X, a.Z), new(b.X, b.Z));

    /// <summary>
    /// Whether every component is finite.
    /// </summary>
    public static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    #endregion

    #region Cache

    /// <summary>
    /// How many saves the cache file keeps (the newest read first).
    /// </summary>
    public const int CacheSize = 8;

    /// <summary>
    /// The cached place of <paramref name="folder"/> as written at <paramref name="modifiedUtc"/>; null when the file has none for that time.
    /// </summary>
    public static SavePlace? Cached(string cacheFile, string folder, DateTime modifiedUtc) =>
        LoadCache(cacheFile).FirstOrDefault(p => Same(p, folder, modifiedUtc.Ticks));

    /// <summary>
    /// Puts <paramref name="place"/> first in the cache file (an older entry of its folder dropped; at most <see cref="CacheSize"/> kept).
    /// </summary>
    public static void Remember(string cacheFile, SavePlace place)
    {
        var list = LoadCache(cacheFile).Where(p => !string.Equals(p.Folder, place.Folder, StringComparison.OrdinalIgnoreCase)).ToList();
        list.Insert(0, place);

        var rows = list.Take(CacheSize).Select(p => new Dictionary<string, object>
        {
            ["folder"] = p.Folder,
            ["ticks"] = p.ModifiedTicks,
            ["x"] = p.Position.X,
            ["y"] = p.Position.Y,
            ["z"] = p.Position.Z,
            ["squad"] = p.Squad,
            ["area"] = p.Area,
            ["how"] = p.How,
        });
        string tmp = cacheFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, cacheFile, overwrite: true);
    }

    /// <summary>
    /// The cache file's entries; none when it is missing or does not read. An entry without a folder or a finite place is skipped.
    /// </summary>
    public static List<SavePlace> LoadCache(string cacheFile)
    {
        var result = new List<SavePlace>();
        try
        {
            if (!File.Exists(cacheFile)) return result;
            using var doc = JsonDocument.Parse(File.ReadAllText(cacheFile));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (ReadEntry(e) is { } p) result.Add(p);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }

        return result;
    }

    /// <summary>
    /// One cache entry, or null when it lacks a folder, a time or a finite place.
    /// </summary>
    static SavePlace? ReadEntry(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;
        string Str(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        float Num(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float f) ? f : float.NaN;

        string folder = Str("folder");
        if (folder.Length == 0 || !e.TryGetProperty("ticks", out var t) || t.ValueKind != JsonValueKind.Number || !t.TryGetInt64(out long ticks))
            return null;
        var at = new Vector3(Num("x"), Num("y"), Num("z"));
        return Finite(at) ? new SavePlace(folder, ticks, at, Str("squad"), Str("area"), Str("how")) : null;
    }

    /// <summary>
    /// Whether <paramref name="p"/> is the place of <paramref name="folder"/> written at <paramref name="ticks"/>.
    /// </summary>
    static bool Same(SavePlace p, string folder, long ticks) =>
        p.ModifiedTicks == ticks && string.Equals(Path.GetFullPath(p.Folder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);

    #endregion
}

/// <summary>
/// A title scene as the choice sees it: its index in the scene list, name, camera target on the ground (x, z), and region (BIOME_GROUP id and name).
/// </summary>
public sealed record SceneSpot(int Index, string Name, Vector2 Target, string BiomeId, string BiomeName);

/// <summary>
/// A town: its name and place (x, z).
/// </summary>
public sealed record TownSpot(string Name, Vector2 At);

/// <summary>
/// The scene chosen for a place: the scene (null: none fits), the town the place is in (empty for none) and why, in a line for the log.
/// </summary>
public sealed record SceneChoiceResult(SceneSpot? Scene, string Town, string Why);

public static class SceneChoice
{
    /// <summary>
    /// A place this near a town's centre (game units, 10 cm) is in the town.
    /// </summary>
    public const float TownReach = 5000;
    /// <summary>
    /// A scene whose target is this near a town's centre is that town's scene.
    /// </summary>
    public const float TownSceneReach = 8000;
    /// <summary>
    /// A scene whose target is this near the place shows the place.
    /// </summary>
    public const float NearReach = 10000;

    /// <summary>
    /// The scene for <paramref name="at"/> (x, z): (1) the place is within <see cref="TownReach"/> of a town that has a scene within
    /// <see cref="TownSceneReach"/>: that scene; (2) a scene within <see cref="NearReach"/>: the nearest; (3) a scene of the place's region
    /// (<paramref name="biomeId"/>, else the save's banner <paramref name="area"/> against a scene's region name): the nearest of them; (4) none.
    /// Ties go to the lower index, so the choice is the same at every launch.
    /// </summary>
    public static SceneChoiceResult Choose(Vector2 at, string biomeId, string area, IReadOnlyList<SceneSpot> scenes, IReadOnlyList<TownSpot> towns)
    {
        if (!float.IsFinite(at.X) || !float.IsFinite(at.Y)) return new(null, "", "the place is not finite");

        var town = Nearest(towns, t => t.At, at, TownReach);
        if (town is not null && Nearest(scenes, s => s.Target, town.At, TownSceneReach) is { } townScene)
            return new(townScene, town.Name, $"in {town.Name} ({Vector2.Distance(town.At, at):0} units from its centre); its scene");

        if (Nearest(scenes, s => s.Target, at, NearReach) is { } near)
            return new(near, town?.Name ?? "", $"nearest scene, {Vector2.Distance(near.Target, at):0} units away");

        var regional = scenes.Where(s => SameRegion(s, biomeId, area)).ToList();
        if (Nearest(regional, s => s.Target, at, float.PositiveInfinity) is { } region)
            return new(region, town?.Name ?? "", $"the region's scene ({RegionName(region, area)}), {Vector2.Distance(region.Target, at):0} units away");

        return new(null, town?.Name ?? "", $"no scene within {NearReach:0} units or in the region '{(area.Length > 0 ? area : biomeId)}'");
    }

    /// <summary>
    /// The item nearest <paramref name="at"/> within <paramref name="reach"/> (ties: the earlier in the list); null when none.
    /// </summary>
    static T? Nearest<T>(IReadOnlyList<T> items, Func<T, Vector2> place, Vector2 at, float reach) where T : class
    {
        T? best = null;
        float bestDistance = reach;
        foreach (var item in items)
        {
            var p = place(item);
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y)) continue;

            float d = Vector2.Distance(p, at);
            if (d > bestDistance || best is not null && d == bestDistance) continue;
            best = item;
            bestDistance = d;
        }

        return best;
    }

    /// <summary>
    /// Whether scene <paramref name="s"/> is in the place's region: the same BIOME_GROUP id, or (no id on either side) the banner name.
    /// </summary>
    static bool SameRegion(SceneSpot s, string biomeId, string area)
    {
        if (biomeId.Length > 0 && s.BiomeId.Length > 0) return string.Equals(s.BiomeId, biomeId, StringComparison.Ordinal);
        return area.Length > 0 && string.Equals(s.BiomeName, area, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The region's name for the log.
    /// </summary>
    static string RegionName(SceneSpot s, string area) => s.BiomeName.Length > 0 ? s.BiomeName : area;

    /// <summary>
    /// A position for the log: "(x, z)".
    /// </summary>
    public static string Show(Vector3 v) => string.Create(CultureInfo.InvariantCulture, $"({v.X:0}, {v.Z:0})");
}
