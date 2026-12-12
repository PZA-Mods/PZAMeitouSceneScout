// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Pure core: curated iconic biomes, BiomeMap medoid calculation, town/biome lookup, and captured-scenes.json I/O.
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation.Population;

namespace PZA.SceneScout.Meitou;

public sealed record ScoutSpot(
    string Label,
    string BiomeId,
    string BiomeName,
    Vector3 Position,
    bool IsIconic,
    string Source);

public sealed record CapturedScene(
    string BiomeId,
    string BiomeName,
    string SpotName,
    string CameraCode,
    float[] Target,
    float[] Eye,
    float YawDeg,
    float PitchDeg,
    float Distance,
    float FovDeg,
    float Hour,
    string Note,
    string CapturedUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, ActorPlace>? Actors = null);

/// <summary>Where an actor stands in a captured scene (0.5.0, placed in the Scene Scouter window): world x, y, z and facing (radians).</summary>
public sealed record ActorPlace(float X, float Y, float Z, float Yaw)
{
    [JsonIgnore] public Vector3 At => new(X, Y, Z);
}

/// <summary>The keys of a scene's actors in captured-scenes.json "actors".</summary>
public static class ActorKeys
{
    public const string Wanderer = "wanderer", Beep = "beep", CatLon = "catlon";

    /// <summary>0.6.0: the scene's meeting point (the bar's door at the Hub), where "comego" walkers and a brawl gather.</summary>
    public const string Anchor = "anchor";

    /// <summary>The key of the <paramref name="index"/>-th (0-based) creature of kind <paramref name="creature"/>.</summary>
    public static string Mob(string creature, int index) => $"mob:{creature}:{index}";
}

public static class ScoutCore
{
    /// <summary>Meitou's built-in Okran's Pride title screen WorldCameraCode (for side-by-side reference).</summary>
    public const string DefaultTitleCode = "01D8183CC7662DD3442850C8C60D2BA740BE448EBDEE49D345";

    /// <summary>WeatherAreas cell size and origin (64x64 grid).</summary>
    public const float CellSize = 4608f;
    public const int GridOrigin = 32;

    /// <summary>
    /// Curated iconic biomes (display label, exact BIOME_GROUP name, preferred landmark town names in priority order).
    /// </summary>
    public static readonly (string Label, string BiomeName, string[] Landmarks)[] IconicSpecs =
    [
        ("Gut (Iron Trees)", "Gut", ["Iron HQ", "No-Face's", "Strange Camp"]),
        ("Obedience (Giant Hands)", "Obedience", []),
        ("The Swamp (Shark)", "The Swamp", ["Shark", "Rot", "Mud Town"]),
        ("Fog Islands (Mongrel)", "Fog Islands", ["Mongrel"]),
        ("Ashlands (Cat-Lon / Domes)", "Ashlands", ["Cat-Lon's Exile", "Ashland Dome I", "Ashland Dome II"]),
        ("Great Desert (Heft)", "The Great Desert", ["Heft", "Sho-Battai", "Stoat"]),
        ("Vain (Hive Village)", "Vain", ["Hive Village"]),
        ("Black Desert (BDC)", "The Black Desert", ["Black Desert City", "Scraphouse"]),
        ("Deadlands (Iron Spires)", "Deadlands", ["Black Desert City", "Workshop Complex"]),
        ("Venge (Tower of Abuse)", "Venge", ["Tower of Abuse", "Waystation"]),
        ("The Eye (Vortex)", "The Eye", []),
        ("Leviathan Coast", "Leviathan Coast", ["Ancient Tech Lab", "Lost Armoury"]),
        ("Floodlands (Burn's Tower)", "Floodlands", ["Burn's Tower"]),
        ("Shem (Oases)", "Shem", ["Settled Nomads", "Smugglers Bar"]),
        ("Flats Lagoon (Stilt Town)", "Flats Lagoon", ["Flats Lagoon"]),
        ("Bonefields (Catun)", "Bonefields", ["Catun", "Mourn"]),
        ("Border Zone (The Hub)", "Border Zone", ["The Hub", "Dust King Tower"]),
        ("Okran's Pride (Default)", "Okran's Pride", ["Okran's Shield", "Blister Hill", "Bad Teeth"]),
        ("Stobe's Garden (Statue)", "Stobe's Garden", ["Ark", "Spring"]),
        ("The Crater", "The Crater", ["Grid", "Ancient Lab"]),
    ];

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>World (X, Z) center of a WeatherAreas cell (cx, cz).</summary>
    public static Vector2 CellCenter(int cx, int cz) =>
        new((cx - GridOrigin + 0.5f) * CellSize, (cz - GridOrigin + 0.5f) * CellSize);

    /// <summary>
    /// Computes the medoid cell world position (an actual cell inside the biome closest to its centroid) for every BIOME_GROUP in <paramref name="map"/>.
    /// </summary>
    public static Dictionary<string, (string Name, Vector2 Center)> ComputeBiomeCenters(BiomeMap? map)
    {
        var result = new Dictionary<string, (string Name, Vector2 Center)>(StringComparer.Ordinal);
        if (map is null) return result;

        var cellsByGroup = new List<(int Cx, int Cz)>[map.Groups.Count];
        for (int i = 0; i < cellsByGroup.Length; i++) cellsByGroup[i] = [];

        for (int cz = 0; cz < WeatherAreas.Cells; cz++)
            for (int cx = 0; cx < WeatherAreas.Cells; cx++)
            {
                int g = map.GroupOf(cx, cz);
                if ((uint)g < (uint)cellsByGroup.Length) cellsByGroup[g].Add((cx, cz));
            }

        for (int i = 0; i < map.Groups.Count; i++)
        {
            var group = map.Groups[i];
            var cells = cellsByGroup[i];
            if (cells.Count == 0 || string.Equals(group.Name, "NONE", StringComparison.OrdinalIgnoreCase)) continue;

            double sumX = 0, sumZ = 0;
            foreach (var (cx, cz) in cells) { sumX += cx; sumZ += cz; }
            double meanX = sumX / cells.Count, meanZ = sumZ / cells.Count;

            (int Cx, int Cz) best = cells[0];
            double bestDist = double.MaxValue;
            foreach (var c in cells)
            {
                double dx = c.Cx - meanX, dz = c.Cz - meanZ;
                double d = dx * dx + dz * dz;
                if (d < bestDist) { bestDist = d; best = c; }
            }

            result[group.Id] = (group.Name, CellCenter(best.Cx, best.Cz));
        }

        return result;
    }

    /// <summary>
    /// Builds the full spot catalog: curated iconic spots first, then every painted BIOME_GROUP, then every TownSite.
    /// </summary>
    public static (List<ScoutSpot> Iconic, List<ScoutSpot> AllBiomes, List<ScoutSpot> Towns) BuildCatalog(PopulationData pop)
    {
        var centers = ComputeBiomeCenters(pop.Biomes);
        var biomeByName = new Dictionary<string, (string Id, string Name, Vector2 Center)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, (name, center)) in centers)
            biomeByName.TryAdd(name, (id, name, center));

        // Index towns by name and also keep their biome.
        var towns = new List<ScoutSpot>();
        var townByName = new Dictionary<string, List<ScoutSpot>>(StringComparer.OrdinalIgnoreCase);
        foreach (var site in pop.Sites)
        {
            string tName = site.Town.Name;
            if (string.IsNullOrWhiteSpace(tName)) continue;
            string bId = pop.BiomeGroupAt(new Vector2(site.Position.X, site.Position.Z)) ?? "";
            string bName = centers.TryGetValue(bId, out var info) ? info.Name : "";
            var spot = new ScoutSpot(tName, bId, bName, site.Position, false, "town");
            towns.Add(spot);
            if (!townByName.TryGetValue(tName, out var list)) townByName[tName] = list = [];
            list.Add(spot);
        }
        towns.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));

        // Curated iconic list: prefer a matching landmark town inside that biome, else the biome medoid center.
        var iconic = new List<ScoutSpot>();
        foreach (var (label, biomeName, landmarks) in IconicSpecs)
        {
            if (!biomeByName.TryGetValue(biomeName, out var b)) continue;
            ScoutSpot? chosen = null;
            foreach (var lm in landmarks)
            {
                if (townByName.TryGetValue(lm, out var matches))
                {
                    var inBiome = matches.FirstOrDefault(m => string.Equals(m.BiomeId, b.Id, StringComparison.Ordinal));
                    var pick = inBiome ?? matches[0];
                    chosen = new ScoutSpot(label, b.Id, b.Name, pick.Position, true, $"landmark:{pick.Label}");
                    break;
                }
            }
            chosen ??= new ScoutSpot(label, b.Id, b.Name, new Vector3(b.Center.X, 0, b.Center.Y), true, "biome-center");
            iconic.Add(chosen);
        }

        var allBiomes = centers
            .Select(kv => new ScoutSpot(kv.Value.Name, kv.Key, kv.Value.Name, new Vector3(kv.Value.Center.X, 0, kv.Value.Center.Y), false, "biome-center"))
            .OrderBy(s => s.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return (iconic, allBiomes, towns);
    }

    /// <summary>Finds a spot by exact or substring query across iconic spots, biomes, and towns.</summary>
    public static ScoutSpot? FindSpot(string query, IReadOnlyList<ScoutSpot> iconic, IReadOnlyList<ScoutSpot> allBiomes, IReadOnlyList<ScoutSpot> towns)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        string q = query.Trim();

        // 1. Exact biome or label match
        foreach (var list in new[] { iconic, allBiomes, towns })
        {
            var exact = list.FirstOrDefault(s =>
                string.Equals(s.Label, q, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.BiomeName, q, StringComparison.OrdinalIgnoreCase));
            if (exact is not null) return exact;
        }
        // 2. Prefix match
        foreach (var list in new[] { iconic, allBiomes, towns })
        {
            var prefix = list.FirstOrDefault(s =>
                s.Label.StartsWith(q, StringComparison.OrdinalIgnoreCase) ||
                s.BiomeName.StartsWith(q, StringComparison.OrdinalIgnoreCase));
            if (prefix is not null) return prefix;
        }
        // 3. Substring match
        foreach (var list in new[] { iconic, allBiomes, towns })
        {
            var sub = list.FirstOrDefault(s =>
                s.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.BiomeName.Contains(q, StringComparison.OrdinalIgnoreCase));
            if (sub is not null) return sub;
        }
        return null;
    }

    /// <summary>Loads captured scenes from <paramref name="path"/> (empty list if missing or unreadable).</summary>
    public static List<CapturedScene> LoadCaptured(string path)
    {
        try { return LoadCapturedStrict(path); }
        catch { return []; }
    }

    /// <summary>
    /// As <see cref="LoadCaptured"/>, but a file that exists and can't be read throws instead of reading as empty, so a writer never replaces the
    /// player's scenes with nothing.
    /// </summary>
    public static List<CapturedScene> LoadCapturedStrict(string path)
    {
        if (!File.Exists(path)) return [];
        string text = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(text)) return [];
        return JsonSerializer.Deserialize<List<CapturedScene>>(text, JsonOpts) ?? throw new InvalidDataException("captured-scenes.json is not a list");
    }

    /// <summary>Sets (or with null clears) actor <paramref name="key"/> of scene <paramref name="index"/> in <paramref name="path"/>.</summary>
    public static CapturedScene SetActor(string path, int index, string key, ActorPlace? place)
    {
        var list = LoadCapturedStrict(path);
        if ((uint)index >= (uint)list.Count) throw new ArgumentOutOfRangeException(nameof(index), $"no captured scene {index + 1}");
        var actors = new Dictionary<string, ActorPlace>(list[index].Actors ?? [], StringComparer.Ordinal);
        if (place is null) actors.Remove(key);
        else actors[key] = place;
        list[index] = list[index] with { Actors = actors.Count > 0 ? actors : null };
        SaveCaptured(path, list);
        return list[index];
    }

    /// <summary>Appends <paramref name="scene"/> to <paramref name="path"/> atomically and returns the new total count.</summary>
    public static int AppendCaptured(string path, CapturedScene scene)
    {
        var list = LoadCapturedStrict(path);
        list.Add(scene);
        SaveCaptured(path, list);
        return list.Count;
    }

    public static void SaveCaptured(string path, IReadOnlyList<CapturedScene> scenes)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(scenes, JsonOpts));
        File.Move(tmp, path, overwrite: true);
    }
}
