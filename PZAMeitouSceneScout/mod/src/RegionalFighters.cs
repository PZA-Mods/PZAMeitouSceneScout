// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Pure core of the regional roadside fight: the table (regional-fighters.json in the mod folder, written with the defaults when absent so the
// player can edit it) and the choice of a pair for a captured scene. Names are the game data's English names (BaseName): Character records for
// the fighters, FACTION records for their sides. Every default name was checked against gamedata.base, Newwworld.mod, Dialogue.mod and
// rebirth.mod (and the offline check resolves them through Meitou's own loader when a Kenshi install is found).
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PZA.SceneScout.Meitou;

/// <summary>One row of the table: the scenes it fits, and the pair (fighter A stands where Meitou's paladin stands, B where its bandit does).</summary>
public sealed class FighterRule
{
    /// <summary>BIOME_GROUP names or ids (exact, any case), or words in the scene's spot name; "*" fits every scene no other row fits.</summary>
    [JsonPropertyName("match")] public string[] Match { get; set; } = [];
    [JsonPropertyName("fighterA")] public string FighterA { get; set; } = "";
    [JsonPropertyName("factionA")] public string FactionA { get; set; } = "";
    [JsonPropertyName("fighterB")] public string FighterB { get; set; } = "";
    [JsonPropertyName("factionB")] public string FactionB { get; set; } = "";
    [JsonPropertyName("note")] public string Note { get; set; } = "";
    /// <summary>0.7.0: this fight is staged even with the "Roadside fight in picked scenes" setting off (Bast's war, Rebirth's beatings).</summary>
    [JsonPropertyName("always")] public bool Always { get; set; }
    /// <summary>0.7.0: "b" (or "a"): that side goes down knocked out after <see cref="Blows"/> blows, and gets up again a while later (Paladins
    /// beating Rebirth's slaves); "": nobody goes down (the fight runs with damage off).</summary>
    [JsonPropertyName("knockout")] public string Knockout { get; set; } = "";
    /// <summary>Blows that put a fighter of the knockout side down; 0: 4.</summary>
    [JsonPropertyName("blows")] public int Blows { get; set; }

    [JsonIgnore] public int BlowsUsed => Blows > 0 ? Math.Clamp(Blows, 1, 50) : 4;

    public FighterRule() { }

    public FighterRule(string[] match, string fighterA, string factionA, string fighterB, string factionB, string note = "") =>
        (Match, FighterA, FactionA, FighterB, FactionB, Note) = (match, fighterA, factionA, fighterB, factionB, note);

    public override string ToString() => $"{FighterA} ({FactionA}) vs {FighterB} ({FactionB})";
}

public sealed class FighterTable
{
    /// <summary>The table's version (0: a file written before 0.7.0).</summary>
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("about")] public string About { get; set; } = "";
    [JsonPropertyName("rules")] public List<FighterRule> Rules { get; set; } = [];
}

public static class RegionalFighters
{
    public const string FileName = "regional-fighters.json";

    /// <summary>The built-in table's version; a file with an older one is moved aside and the defaults written (0.7.0: 1).</summary>
    public const int TableVersion = 1;

    const string AboutText =
        "PZA's Scene Scouter: who fights by the road in a picked title scene (Settings > Mods > 'Roadside fight in picked scenes' on). " +
        "A scene takes the first row whose 'match' names its BIOME_GROUP (name or id, exact); failing that, the first row with a word of its " +
        "spot name; failing that, the '*' row. Names are the game data's English names: fighterA / fighterB are CHARACTER records, factionA / " +
        "factionB FACTION records. 'always': staged even with that setting off. 'knockout': 'a' or 'b', that side goes down after 'blows' " +
        "blows and gets up a while later. A name the game does not have makes that scene fall back to Meitou's own fight (the log says why). " +
        "Delete this file to get the defaults back. Re-pick the scene to see a change.";

    /// <summary>The defaults (first pass, from the Meitou lead's feedback: each region its own people, no Holy Nation outside its lands).</summary>
    public static List<FighterRule> Defaults() =>
    [
        // 0.7.0 (user 2026-12-11): "Rebirth should feature Holy Nation Paladins knocking slaves out"; "Bast should show UC and HN soldiers fighting".
        new(["Rebirth"], "Paladin", "The Holy Nation", "Rebirth Slave", "Rebirth Slaves", "Rebirth: Paladins beat the slaves down (user 2026-12-11)")
            { Always = true, Knockout = "b", Blows = 4 },
        new(["Bast"], "Samurai", "United Cities", "Holy Sentinel", "The Holy Nation", "Bast: the United Cities' Samurai against the Holy Nation (user 2026-12-11)")
            { Always = true },
        new(["Okran's Pride", "Okran's Valley", "Okran's Gulf", "Arm of Okran", "Stobe's Garden", "Stobe's Gamble"],
            "Paladin", "The Holy Nation", "Dust Bandit", "Dust Bandits", "Holy Nation lands: Meitou's own pair"),
        new(["Fog Islands", "Mongrel"], "Fogman", "Fogmen", "Drifter", "Mongrel", "Fogmen against Mongrel's outcasts"),
        new(["Ashlands"], "Skeleton Bandit", "Skeleton Bandits", "Legion", "Skeleton Legion", "skeletons against the old Legion"),
        new(["Deadlands", "The Black Desert", "Venge", "The Eye", "Obedience", "Black Desert"],
            "Skeleton Bandit", "Skeleton Bandits", "Tech Hunter", "Tech Hunters", "skeleton raiders against relic hunters"),
        new(["Cannibal Plains"], "Cannibal", "Cannibals", "Cannibal Hunter", "Cannibal Hunters", "cannibals and their hunters"),
        new(["The Swamp", "South Wetlands", "Shark"], "Swamper Non-Gang", "Swampers", "Bounty Hunter", "Bounty Hunters", "Swampers against hunters"),
        new(["The Great Desert", "Darkfinger", "The Crags", "Spine Canyon", "Border Zone", "Heft", "Squin", "Admag"],
            "Shek Warrior", "Shek Kingdom", "Hungry bandit", "Starving Bandits", "Shek lands"),
        new(["Bonefields", "High Bonefields", "Skinner's Roam"], "Skin bandit", "Skin Bandits", "Tech Hunter", "Tech Hunters", "Skin Bandits"),
        new(["Vain"], "Soldier Drone", "Western Hive", "Hungry bandit", "Starving Bandits", "the Western Hive"),
        new(["The Shrieking Forest"], "Shrieking Bandit", "Shrieking Bandits", "Drifter", "Drifters", "Shrieking Bandits"),
        new(["Berserker Country"], "Berserker", "Berserkers", "Drifter", "Drifters", "Berserkers"),
        new(["Heng", "Shun", "Royal Valley", "Grey Desert", "Stormgap Coast", "Empire"],
            "Samurai", "United Cities", "Dust Bandit", "Dust Bandits", "United Cities lands"),
        new(["*"], "Hungry bandit", "Starving Bandits", "Drifter", "Drifters", "everywhere else: starving bandits rob a drifter"),
    ];

    static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DefaultJson() => JsonSerializer.Serialize(new FighterTable { Version = TableVersion, About = AboutText, Rules = Defaults() }, s_json);

    /// <summary>The table in <paramref name="path"/>; written with the defaults when absent; the defaults (said once) when unreadable.</summary>
    public static List<FighterRule> Load(string path, Action<string> log)
    {
        try
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, DefaultJson());
                log($"Regional fighters: wrote the default table to {FileName}");
                return Defaults();
            }

            var table = JsonSerializer.Deserialize<FighterTable>(File.ReadAllText(path), s_json);
            if (table is not null && table.Version < TableVersion)
            {
                string aside = path + ".bak-" + table.Version;
                for (int n = 2; File.Exists(aside); n++) aside = path + ".bak-" + table.Version + "-" + n;
                File.Move(path, aside);
                File.WriteAllText(path, DefaultJson());
                log($"Regional fighters: {FileName} was version {table.Version}; moved aside as {Path.GetFileName(aside)} and the version {TableVersion} defaults written");
                return Defaults();
            }
            var rules = table?.Rules?.Where(r => r is { Match.Length: > 0 }).ToList() ?? [];
            if (rules.Count == 0) { log($"Regional fighters: {FileName} has no rules; the defaults are used"); return Defaults(); }
            return rules;
        }
        catch (Exception ex)
        {
            log($"Regional fighters: {FileName} unreadable ({ex.Message}); the defaults are used");
            return Defaults();
        }
    }

    /// <summary>
    /// The row for a scene: the first whose match names its biome (name or id, exact, any case); else the first with a word of its spot name
    /// (the spot label can lag the biome, so the biome wins); else the "*" row; else null.
    /// </summary>
    public static FighterRule? Choose(IReadOnlyList<FighterRule> rules, string biomeId, string biomeName, string spotName)
    {
        static bool Same(string a, string b) => a.Length > 0 && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        foreach (var r in rules)
            if (r.Match.Any(m => m != "*" && (Same(m, biomeName) || Same(m, biomeId)))) return r;
        if (spotName.Length > 0)
            foreach (var r in rules)
                if (r.Match.Any(m => m != "*" && m.Trim().Length > 0 && spotName.Contains(m.Trim(), StringComparison.OrdinalIgnoreCase))) return r;
        return rules.FirstOrDefault(r => r.Match.Any(m => m.Trim() == "*"));
    }
}
