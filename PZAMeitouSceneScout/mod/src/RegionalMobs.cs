// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Pure core of the ambient creatures in picked title scenes: the table (regional-mobs.json in the mod folder, written with the defaults when
// absent so the player can edit it) and the choice of a row for a captured scene. The defaults come from the game's own data: each region's
// BIOME_GROUP "homeless spawns" (squad templates) and "nests" (NEST_ITEM), followed to the CHARACTER / ANIMAL_CHARACTER records they bring
// (gamedata.base, Newwworld.mod, Dialogue.mod, rebirth.mod).
// Clip names are the animal skeleton's own animations (whale2: sleep, gotosleep, idle1, idle2; flesh_insect: eat, attack1, idle1...) or, for
// people, a humanoid ANIMATION record name or a clip of the human skeletons (male_skeleton / female_skeleton share the names).
// 0.6.0 (user 2026-12-11: "each region's scene should feel alive"): movers ("move": wander / cross / comego, paths from the title clock), a
// lying "corpse" with "feeding" creatures round it, "chat" pairs, a "brawl" of two sides at the scene's meeting point (a bar's door where the
// row says "anchor": "bar"), rows that match a spot name first ("spot"), clip sequences ("a|b": in turn) and layers ("walk lower+walk upper"),
// and a table "version": an older file is moved aside (regional-mobs.json.bak-<version>) and the new defaults written.
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PZA.SceneScout.Meitou;

/// <summary>One kind of creature in a scene: how many, what they do, which clip, how far off at least (world units, 10 per metre).</summary>
public sealed class MobGroup
{
    /// <summary>A CHARACTER or ANIMAL_CHARACTER record's English name; "A|B" picks one per member (by the scene).</summary>
    [JsonPropertyName("creature")] public string Creature { get; set; } = "";
    [JsonPropertyName("count")] public int Count { get; set; } = 1;
    [JsonPropertyName("doing")] public string Doing { get; set; } = "";
    /// <summary>The clip while standing: "a|b" plays a, then b, in turn; "a+b" plays a and b together (a human's lower and upper body).</summary>
    [JsonPropertyName("clip")] public string Clip { get; set; } = "idle1";
    [JsonPropertyName("fallbackClip")] public string FallbackClip { get; set; } = "";
    [JsonPropertyName("minDistance")] public float MinDistance { get; set; } = 150;
    [JsonPropertyName("scale")] public float Scale { get; set; } = 1;
    /// <summary>"still" (default), "wander" (a small loop), "cross" (across the frame and round again), "comego" (between the meeting point and
    /// off-screen, both ways, with pauses).</summary>
    [JsonPropertyName("move")] public string Move { get; set; } = "";
    /// <summary>The clip while moving (same form as <see cref="Clip"/>); empty: the standing clip.</summary>
    [JsonPropertyName("moveClip")] public string MoveClip { get; set; } = "";
    /// <summary>World units per second (10 per metre); 0: walk 16, run ("run" in the clip) 48.</summary>
    [JsonPropertyName("speed")] public float Speed { get; set; }
    /// <summary>"" (standing about), "corpse" (lying), "feeding" (round the row's corpse, facing it), "chat" (in pairs, facing each other),
    /// "brawl" (at the meeting point, side "a" facing side "b").</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    /// <summary>"" (spread over the frame), "anchor" (round the meeting point), "buildings" (0.7.0: by the buildings in the frame, each member at
    /// the street side of one), "gates" (0.7.0: two by each gate in the frame, facing out of the town; the buildings when no gate shows).</summary>
    [JsonPropertyName("around")] public string Around { get; set; } = "";
    /// <summary>The brawl's side: "a" or "b".</summary>
    [JsonPropertyName("side")] public string Side { get; set; } = "";
    /// <summary>Feeding ring / wander loop / gathering radius (world units); 0: the kind's own.</summary>
    [JsonPropertyName("radius")] public float Radius { get; set; }
    /// <summary>"" (on the ground), "wanderer": on the level the wanderer stands on (a walkway, a plateau the ground rays pass under).</summary>
    [JsonPropertyName("level")] public string Level { get; set; } = "";
    /// <summary>This group's own part of the frame (left, top, right, bottom; 16:9, 0..1); null: its row's.</summary>
    [JsonPropertyName("area")] public float[]? Area { get; set; }
    /// <summary>Seconds a "comego" walker waits at each end; 0: 5.</summary>
    [JsonPropertyName("pause")] public float Pause { get; set; }
    /// <summary>0.7.0: limbs cut off the drawn look (0 left arm, 1 right arm, 2 left leg, 3 right leg); a "corpse" lays the cut limb on the
    /// ground beside the first creature feeding on it (else beside itself).</summary>
    [JsonPropertyName("sever")] public int[]? Sever { get; set; }

    public MobGroup() { }

    public MobGroup(string creature, int count, string doing, string clip, float minDistance, string fallbackClip = "", float scale = 1) =>
        (Creature, Count, Doing, Clip, MinDistance, FallbackClip, Scale) = (creature, count, doing, clip, minDistance, fallbackClip, scale);

    [JsonIgnore] public string MoveKind => Move.Trim().ToLowerInvariant() is "wander" or "cross" or "comego" ? Move.Trim().ToLowerInvariant() : "still";
    [JsonIgnore] public string KindName => Kind.Trim().ToLowerInvariant();

    /// <summary>The creature names this group can draw (<see cref="Creature"/> split at '|').</summary>
    [JsonIgnore] public string[] Creatures => [.. Creature.Split('|').Select(s => s.Trim()).Where(s => s.Length > 0)];

    /// <summary>The speed used: <see cref="Speed"/>, else a run's or a walk's.</summary>
    [JsonIgnore] public float SpeedUsed => Speed > 0 ? Speed : MoveClip.Contains("run", StringComparison.OrdinalIgnoreCase) ? 48 : 16;

    /// <summary>Whether its members are spread over the frame's screen columns (else placed round the meeting point or the corpse).</summary>
    [JsonIgnore] public bool UsesColumns => KindName is not ("feeding" or "brawl") && MoveKind != "comego" && AroundName is not ("anchor" or "buildings" or "gates");

    /// <summary>Where it is placed: "", "anchor", "buildings" or "gates".</summary>
    [JsonIgnore] public string AroundName => Around.Trim().ToLowerInvariant();

    /// <summary>The limb slots cut off its look (0-3), none when unset.</summary>
    [JsonIgnore] public int[] Severed => [.. (Sever ?? []).Where(k => k is >= 0 and < 4).Distinct()];

    /// <summary>Whether it is placed round the scene's meeting point.</summary>
    [JsonIgnore] public bool UsesAnchor => KindName == "brawl" || MoveKind == "comego" || AroundName == "anchor";

    public override string ToString() => $"{Count} {Creature} {Doing} ({Clip})";
}

public sealed class MobRule
{
    [JsonPropertyName("match")] public string[] Match { get; set; } = [];
    /// <summary>Words of a scene's spot name ("Shark", "The Hub"): rows with one are tried first, before any biome row.</summary>
    [JsonPropertyName("spot")] public string[]? Spot { get; set; }
    /// <summary>0.7.1: town names: a row with one is tried first, for a scene whose nearest town (within 400 m of its view's target, from the
    /// world's town list) is that town, whatever its spot is called (Tengu's Vault shows in a "Great Desert (Heft)" capture).</summary>
    [JsonPropertyName("town")] public string[]? Town { get; set; }
    /// <summary>The meeting point: "bar" (the door side of the nearest building whose interior is a bar), else the ground under the frame's
    /// middle right; a "Meeting point" placed in the Scene Scouter wins.</summary>
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = "";
    /// <summary>The frame's part (16:9, 0..1: left, top, right, bottom) the spread-out members stand in; null: 0.46-0.92 across, rows
    /// from 0.80 up to 0.50 (clear of the menu, the wanderer and the roadside fight).</summary>
    [JsonPropertyName("area")] public float[]? Area { get; set; }
    [JsonPropertyName("mobs")] public List<MobGroup> Mobs { get; set; } = [];
    [JsonPropertyName("note")] public string Note { get; set; } = "";

    public MobRule() { }

    public MobRule(string[] match, string note, params MobGroup[] mobs) => (Match, Note, Mobs) = (match, note, [.. mobs]);

    [JsonIgnore] public bool UsesAnchor => Anchor.Trim().Length > 0 || Mobs.Any(m => m.UsesAnchor);
}

public sealed class MobTable
{
    /// <summary>The table's version (0: a file written before 0.6.0).</summary>
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("about")] public string About { get; set; } = "";
    [JsonPropertyName("rules")] public List<MobRule> Rules { get; set; } = [];
}

/// <summary>Where a mover is at a moment: its ground point (x, z), its heading (x, z) and whether it is walking.</summary>
public readonly record struct MoverState(Vector2 At, Vector2 Heading, bool Moving);

public static class RegionalMobs
{
    public const string FileName = "regional-mobs.json";

    /// <summary>The built-in table's version; a file with an older one is moved aside and the defaults written (0.6.0: 2; 0.7.0: 3; 0.7.1: 4, town rows).</summary>
    public const int TableVersion = 4;

    /// <summary>At most this many extra characters in one scene.</summary>
    public const int MaxExtras = 14;

    const string AboutText =
        "PZA's Scene Scouter: the creatures and people about in a picked title scene (Settings > Mods > 'Ambient creatures in picked scenes'). " +
        "A scene takes the first row whose 'town' names the town nearest its view (within 400 m); else the first whose 'spot' has a word of its spot name; else the first whose 'match' names its BIOME_GROUP (name or id, " +
        "exact); else the first with a 'match' word in its spot name. 'creature' is a CHARACTER or ANIMAL_CHARACTER record's English name ('A|B': " +
        "one or the other); 'clip' an animation of its skeleton (animals: sleep, idle1, eat... as the skeleton has them; people: an ANIMATION " +
        "record or a human skeleton clip); 'a|b' plays in turn, 'a+b' together (people: 'walk lower+walk upper'). 'move': still, wander, cross " +
        "(across the frame) or comego (between the meeting point and off-screen), with 'moveClip' and 'speed' (world units a second, 10 per " +
        "metre). 'kind': corpse (lying), feeding (round the corpse), chat (pairs), brawl (side a against side b at the meeting point). 'around': " +
        "'buildings' (by the buildings in the frame) or 'gates' (two by each gate, facing out). 'sever': limbs cut off (0 left arm, 1 right " +
        "arm, 2 left leg, 3 right leg); a corpse's cut limb lies by the first creature feeding on it. 'anchor': " +
        "'bar' puts the meeting point at the nearest bar's door. 'minDistance' (world units) keeps big ones away from the camera. A creature or " +
        "clip the game lacks is left out (the log says why). Delete this file to get the defaults back. Re-pick the scene to see a change.";

    const string Idle = "idle_stand_confident";
    const string Walk = "walk lower+walk upper", Run = "run lower+run upper";

    /// <summary>The defaults (from the game data's regional spawns and nests; see the file's head).</summary>
    public static List<MobRule> Defaults() =>
    [
        // Spot rows first (user 2026-12-11).
        new(["Tower of Abuse"], "Venge, the Tower of Abuse: Weak Thralls running in the background (user 2026-12-11)",
            new MobGroup("Weak Thrall", 5, "running across", Run, 260, Idle) { Move = "cross", MoveClip = Run, Speed = 48 })
        { Spot = ["Tower of Abuse"] },
        new(["Shark"], "Shark: Swampers all around, chatting, sitting, walking about (user 2026-12-11)",
            // On the walkway the view looks out from, right of the wanderer, on his level (the ground rays pass under the walkway).
            new MobGroup("Swamper Non-Gang", 2, "chatting on the walkway", "idle_stand_relax|idle_turnhead|idle_stand_normal", 60, Idle)
                { Kind = "chat", Level = "wanderer", Area = [0.47f, 0.80f, 0.56f, 0.86f] },
            new MobGroup("Swamper Non-Gang", 2, "chatting", "idle_turnhead|idle_stand_relax", 140, Idle) { Kind = "chat" },
            new MobGroup("Swamper Non-Gang weaker", 2, "sitting about", "sitting idle", 140, Idle),
            new MobGroup("Swamper Non-Gang|Swamper Bar Thug", 3, "walking about", Walk, 140, Idle) { Move = "wander", MoveClip = Walk, Radius = 30 })
        // The walkway's rail and turret hide the nearer ground: the others stand on the open dirt beyond it, right of the turret (headless
        // check 2026-12-11); points under the water are skipped (Shark stands on stilts).
        { Spot = ["Shark"], Area = [0.64f, 0.54f, 0.95f, 0.635f] },
        new(["The Hub"], "The Hub: Holy Nation Outlaws and drifters coming and going at the bar, a bar fight spilling onto the street (user 2026-12-11)",
            new MobGroup("Outlaw", 3, "coming and going", Idle, 150, "idle_stand_normal") { Move = "comego", MoveClip = Walk, Pause = 5 },
            new MobGroup("Drifter", 2, "coming and going", Idle, 150, "idle_stand_normal") { Move = "comego", MoveClip = Walk, Pause = 7 },
            new MobGroup("Bar Thug|Drunken Bar Thug|Ugly Bar Thug", 2, "brawling", "ma idle1|badpunch|stepback|headbutt|ma idle1|kicklow", 150, Idle)
                { Kind = "brawl", Side = "a" },
            new MobGroup("Drifter|Outlaw", 2, "brawling", "stepback|ma idle1|kicklow|ma idle1|badpunch|dodgeback", 150, Idle) { Kind = "brawl", Side = "b" })
        { Spot = ["The Hub"], Anchor = "bar" },

        // 0.7.0 (user 2026-12-11): Catun and Tengu's Vault: Samurai on guard at the town gates, facing out.
        new(["Catun", "Tengu's Vault"], "Catun / Tengu's Vault: Samurai on guard at the gates (user 2026-12-11)",
            new MobGroup("Samurai Gate Guard", 4, "guarding the gates", Idle, 120, "idle_stand_normal") { Around = "gates" },
            new MobGroup("Beak Thing", 1, "prowling", "idle2", 400, "idle1"))
        { Spot = ["Catun", "Tengu's Vault"], Town = ["Catun", "Tengu's Vault"] },
        // 0.7.0 (user 2026-12-11): Rebirth: slaves at work in the mine town (the Holy Nation's Paladins beat slaves in the roadside fight).
        new(["Rebirth"], "Rebirth: slaves mining and hauling round the buildings, Paladins watching (user 2026-12-11)",
            new MobGroup("Rebirth Slave", 4, "mining", "stonemine", 120, "kneeling hostage idle") { Around = "buildings" },
            new MobGroup("Rebirth Slave", 2, "hauling", "stand carrying right", 120, Idle) { Around = "buildings", Move = "wander", MoveClip = "walk lower+walk carrying right", Radius = 25 },
            new MobGroup("Paladin", 2, "watching the slaves", Idle, 120, "idle_stand_normal") { Around = "buildings" }),

        // 0.7.0 (user 2026-12-11: "I didn't want to see Garru"): the sleeping Leviathans only.
        new(["Leviathan Coast"], "Leviathan Loner / Leviathan Family spawns (Garru taken out, user 2026-12-11)",
            new MobGroup("Leviathan", 2, "sleeping", "sleep", 900, "idle1")),
        new(["Bonefields", "High Bonefields"], "Beak Thing nests and squads, Bonedog packs, a Leviathan loner",
            new MobGroup("Beak Thing", 2, "prowling", "idle2", 300, "idle1"),
            new MobGroup("Bonedog", 2, "sleeping", "sleep", 150, "idle2"),
            new MobGroup("Leviathan", 1, "sleeping", "sleep", 1200, "idle1")),
        new(["Arach"], "spider squads and swarms", new MobGroup("Skin Spider", 3, "prowling", "idle1", 200)),
        new(["The Swamp", "South Wetlands"], "Blood Spiders feeding on a dead Red Sabre or Swamp Ninja (user 2026-12-11); swamp turtles",
            // 0.7.0 (user 2026-12-11): his left leg cut off, lying by a Blood Spider.
            new MobGroup("Red Sabre|Swamp Ninja Genin", 1, "lying dead, a leg off", "sleeponfloor", 140, "crawl idle down") { Kind = "corpse", Sever = [2] },
            new MobGroup("Blood Spider", 3, "feeding", "eat|eat|attack1", 140, "idle1") { Kind = "feeding", Radius = 17 },
            new MobGroup("Swamp Turtle", 1, "grazing", "idle1", 300, "idle2"))
        // The plain swamp capture's wanderer stands on a mound that hides the frame's lower middle: the feast lies right of it, on the bank
        // (headless check 2026-12-11).
        { Area = [0.72f, 0.55f, 0.95f, 0.86f] },
        new(["Burning Forest"], "swamp turtles, blood spider swarms",
            new MobGroup("Swamp Turtle", 1, "sleeping", "sleep", 300, "idle1"),
            new MobGroup("Blood Spider", 3, "prowling", "idle1", 150)),
        new(["Fog Islands", "Mongrel"], "Fog hive roaming squads, Fog Deathyard nest",
            new MobGroup("Fogman", 3, "standing watch", Idle, 200)),
        new(["Cannibal Plains", "Purple Sands"], "Cannibal raids and scrawny cannibals; Beak Thing nests",
            new MobGroup("Cannibal", 3, "loitering", Idle, 220),
            new MobGroup("Beak Thing", 1, "sleeping", "sleep", 400, "idle1")),
        new(["Shem"], "Goat Herder's Camp, Beak squads, pack beast families",
            new MobGroup("Goat", 3, "grazing", "idle2", 150, "idle1"),
            new MobGroup("Beak Thing", 1, "sleeping", "sleep", 400, "idle1")),
        new(["The Crater"], "Beak Thing nest and squads", new MobGroup("Beak Thing", 2, "sleeping", "sleep", 350, "idle1")),
        // 0.7.0 (user 2026-12-11: "Show Hivers hanging around their buildings in the Vain scene"): the Western Hive's people, no animals.
        new(["Vain"], "Vain (Hive Village): Western Hive workers, soldiers and a prince about their buildings (user 2026-12-11)",
            new MobGroup("Worker Drone", 4, "hanging about the huts", "idle_stand_relax|idle_turnhead|idle_stand_normal", 120, Idle) { Around = "buildings" },
            new MobGroup("Worker Drone", 2, "walking between the huts", Idle, 120, "idle_stand_normal") { Around = "buildings", Move = "wander", MoveClip = Walk, Radius = 30 },
            new MobGroup("Soldier Drone", 3, "on guard", Idle, 120, "idle_stand_normal") { Around = "buildings" },
            new MobGroup("Hive Prince", 1, "looking on", "idle_stand_relax|idle_turnhead", 120, Idle) { Around = "buildings" }),
        new(["The Great Desert", "Skimsands", "The Eye", "Heft"], "skimmer patrols and nests, Bonedog packs",
            new MobGroup("Skimmer", 2, "resting", "sleep", 250, "idle01"),
            new MobGroup("Bonedog", 2, "prowling", "idle2", 150, "idle3")),
        new(["Spine Canyon"], "Blood Bandit camp, night wolf packs",
            new MobGroup("Blood Raider", 2, "on watch", Idle, 200),
            new MobGroup("Bonedog", 1, "sleeping", "sleep", 150, "idle2")),
        new(["Ashlands", "Deadlands", "Obedience", "Floodlands", "The Black Desert"], "robot spider groups (Iron Spiders)",
            new MobGroup("Iron Spider", 2, "standing idle", "idle1", 220)),
        new(["Venge"], "Beak squads, robot spiders, venge thralls",
            new MobGroup("Beak Thing", 1, "prowling", "idle2", 400, "idle1"),
            new MobGroup("Iron Spider", 1, "standing idle", "idle1", 220)),
        new(["Stobe's Garden", "Stobe's Gamble", "The Crags"], "Land Bat squads, crab raiders, blue gorillos",
            new MobGroup("Landbat", 3, "prowling", "idle2", 180, "idle1"),
            new MobGroup("Crab", 1, "standing idle", "idle1", 200)),
        new(["Flats Lagoon"], "pack beast families, wolves, nomad animal traders",
            new MobGroup("Garru", 2, "grazing", "idle2", 220, "idle1"),
            new MobGroup("Bonedog", 1, "sleeping", "sleep", 150, "idle2")),
        new(["Border Zone"], "wild goats, wolf dens, pack beasts",
            new MobGroup("Goat", 3, "grazing", "idle2", 150, "idle1"),
            new MobGroup("Bonedog", 1, "prowling", "idle2", 150)),
        new(["Bast"], "Wolf Den", new MobGroup("Bonedog", 3, "prowling", "idle2", 150, "idle3")),
        new(["Skinner's Roam"], "Bulls herds, Wolf Den", new MobGroup("Wild Bull", 3, "grazing", "idle1", 220),
            new MobGroup("Bonedog", 1, "sleeping", "sleep", 150, "idle2")),
        new(["Stenn Desert"], "wolf dens and packs, small spider squads",
            new MobGroup("Bonedog", 2, "prowling", "idle2", 150),
            new MobGroup("Skin Spider", 1, "prowling", "idle1", 200)),
        new(["Royal Valley"], "wild goats", new MobGroup("Goat", 3, "grazing", "idle2", 150, "idle1")),
        new(["The Shrieking Forest"], "shrieking squads", new MobGroup("Shrieking Bandit", 2, "lurking", Idle, 200)),
        new(["The Outlands"], "wolves with the reaver patrols", new MobGroup("Bonedog", 2, "prowling", "idle2", 150)),
    ];

    static readonly JsonSerializerOptions s_json = new()
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string DefaultJson() => JsonSerializer.Serialize(new MobTable { Version = TableVersion, About = AboutText, Rules = Defaults() }, s_json);

    /// <summary>
    /// The table in <paramref name="path"/>; written with the defaults when absent; when its version is older than <see cref="TableVersion"/>,
    /// moved aside as <c>regional-mobs.json.bak-&lt;version&gt;</c> and the defaults written; the defaults (said) when unreadable.
    /// </summary>
    public static List<MobRule> Load(string path, Action<string> log)
    {
        try
        {
            if (!File.Exists(path))
            {
                File.WriteAllText(path, DefaultJson());
                log($"Ambient creatures: wrote the default table (version {TableVersion}) to {FileName}");
                return Defaults();
            }
            var table = JsonSerializer.Deserialize<MobTable>(File.ReadAllText(path), s_json);
            if (table is not null && table.Version < TableVersion)
            {
                string aside = path + ".bak-" + table.Version;
                for (int n = 2; File.Exists(aside); n++) aside = path + ".bak-" + table.Version + "-" + n;
                File.Move(path, aside);
                File.WriteAllText(path, DefaultJson());
                log($"Ambient creatures: {FileName} was version {table.Version}; moved aside as {Path.GetFileName(aside)} and the version {TableVersion} defaults written");
                return Defaults();
            }
            var rules = table?.Rules?.Where(r => r is { Match.Length: > 0 } || r.Spot is { Length: > 0 }).ToList() ?? [];
            if (rules.Count == 0) { log($"Ambient creatures: {FileName} has no rules; the defaults are used"); return Defaults(); }
            foreach (var r in rules)
                foreach (var m in r.Mobs)
                    (m.Count, m.MinDistance, m.Scale, m.Speed, m.Radius, m.Pause) = (Math.Clamp(m.Count, 0, 8), Math.Clamp(m.MinDistance, 20, 20000),
                        Math.Clamp(m.Scale, 0.1f, 5), Math.Clamp(m.Speed, 0, 200), Math.Clamp(m.Radius, 0, 300), Math.Clamp(m.Pause, 0, 60));
            return rules;
        }
        catch (Exception ex)
        {
            log($"Ambient creatures: {FileName} unreadable ({ex.Message}); the defaults are used");
            return Defaults();
        }
    }

    /// <summary>
    /// The row for a scene: a row whose "spot" has a word of the spot name first; then biome name or id (exact, any case); then a "match" word
    /// in the spot name; null: no creatures.
    /// </summary>
    public static MobRule? Choose(IReadOnlyList<MobRule> rules, string biomeId, string biomeName, string spotName, string town = "")
    {
        if (town.Trim().Length > 0)
            foreach (var r in rules)
                if (r.Town is { } towns && towns.Any(t => string.Equals(t.Trim(), town.Trim(), StringComparison.OrdinalIgnoreCase))) return r;
        static bool Same(string a, string b) => a.Length > 0 && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        static bool In(string word, string name) => word.Trim().Length > 0 && name.Contains(word.Trim(), StringComparison.OrdinalIgnoreCase);
        if (spotName.Length > 0)
            foreach (var r in rules)
                if (r.Spot is { } spots && spots.Any(s => In(s, spotName))) return r;
        foreach (var r in rules)
            if (r.Spot is not { Length: > 0 } && r.Match.Any(m => Same(m, biomeName) || Same(m, biomeId))) return r;
        if (spotName.Length > 0)
            foreach (var r in rules)
                if (r.Spot is not { Length: > 0 } && r.Match.Any(m => In(m, spotName))) return r;
        return null;
    }

    /// <summary>A clip spec as steps played in turn ('|'), each step its layers played together ('+').</summary>
    public static List<string[]> Steps(string spec) =>
        [.. spec.Split('|').Select(s => s.Split('+').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray()).Where(s => s.Length > 0)];

    /// <summary>Every clip name a spec names.</summary>
    public static IEnumerable<string> ClipNames(string spec) => Steps(spec).SelectMany(s => s).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The screen points (16:9, 0..1 across, 0..1 down) to try for <paramref name="total"/> creatures: spread over the middle and right of the
    /// frame, clear of the menu (left), the wanderer (0.34, 0.93) and the roadside fight (0.70-0.81, 0.85-0.93); each is pushed further up the
    /// frame (further off) until its ground lies at least its minimum distance away.
    /// </summary>
    public static IReadOnlyList<float> ScreenColumns(int total, float left = 0.46f, float right = 0.92f)
    {
        if (total <= 0) return [];
        if (total == 1) return [left + (right - left) * 0.3f];
        var xs = new float[total];
        for (int i = 0; i < total; i++) xs[i] = left + (right - left) * i / (total - 1);
        return xs;
    }

    /// <summary>A row's area (left, top, right, bottom) made safe, or the default one.</summary>
    public static (float Left, float Top, float Right, float Bottom) AreaOf(MobRule rule) => AreaOf(rule.Area);

    /// <summary>An area (left, top, right, bottom) made safe, or the default one.</summary>
    public static (float Left, float Top, float Right, float Bottom) AreaOf(float[]? area) =>
        area is { Length: 4 } a && a.All(float.IsFinite)
            ? (Math.Clamp(Math.Min(a[0], a[2]), 0.2f, 1), Math.Clamp(Math.Min(a[1], a[3]), 0.2f, 0.97f), Math.Clamp(Math.Max(a[0], a[2]), 0.2f, 1),
                Math.Clamp(Math.Max(a[1], a[3]), 0.2f, 0.97f))
            : (0.46f, TopRow, 0.92f, FirstRow);

    /// <summary>The first screen row tried (down the frame); rows go up from here in steps of <see cref="RowStep"/> to <see cref="TopRow"/>.</summary>
    public const float FirstRow = 0.80f, RowStep = 0.015f, TopRow = 0.50f;

    /// <summary>The meeting point's default screen point (no bar, nothing placed): the ground under it.</summary>
    public static readonly Vector2 AnchorOnScreen = new(0.64f, 0.70f);

    /// <summary>Where Gigachad Beep and Cat-Lon stand by the wanderer (0.337, 0.93) on a 16:9 frame: both to his right and behind him (his body
    /// spans about 0.28-0.40 across, the menu holds the bottom left): Cat-Lon close, broad Beep (stats 1000) further right; clear of each other.</summary>
    public static readonly Vector2 BeepBeside = new(0.60f, 0.85f), CatLonBeside = new(0.48f, 0.82f);

    /// <summary>0.7.0 (user 2026-12-11, the Ashlands domes picture): the screen columns tried, in turn, for Cat-Lon's open ground in the middle
    /// distance: the right third first (the snow slope and rock shelf right of centre), then the middle ground in front of the domes.</summary>
    public static readonly float[] CompanionColumns = [0.74f, 0.80f, 0.68f, 0.86f, 0.56f, 0.62f, 0.50f];

    // ---- movers: pure paths from the title clock (the offline check tests them) ----

    /// <summary>
    /// A walker crossing from <paramref name="from"/> to <paramref name="to"/> at <paramref name="speed"/>, then off for <paramref name="offSeconds"/>
    /// (out of sight past the end), then round again; <paramref name="t"/> seconds into its loop (any value).
    /// </summary>
    public static MoverState Cross(Vector2 from, Vector2 to, float speed, float offSeconds, float t)
    {
        var d = to - from;
        float length = d.Length();
        var heading = length > 1e-4f ? d / length : Vector2.UnitY;
        if (length < 1e-4f || speed <= 0) return new(from, heading, false);
        float walk = length / speed, loop = walk + Math.Max(0, offSeconds);
        float u = Mod(t, loop);
        return u < walk ? new(from + heading * (u * speed), heading, true) : new(to, heading, false);
    }

    /// <summary>
    /// A walker between <paramref name="outside"/> (off-screen) and <paramref name="point"/>: in, a wait of <paramref name="pauseAt"/> at the point,
    /// out, a wait of <paramref name="pauseOut"/> outside, round again; <paramref name="t"/> seconds into its loop.
    /// </summary>
    public static MoverState ComeGo(Vector2 outside, Vector2 point, float speed, float pauseAt, float pauseOut, float t)
    {
        var d = point - outside;
        float length = d.Length();
        var heading = length > 1e-4f ? d / length : Vector2.UnitY;
        if (length < 1e-4f || speed <= 0) return new(point, heading, false);
        float walk = length / speed;
        float loop = 2 * walk + Math.Max(0, pauseAt) + Math.Max(0, pauseOut);
        float u = Mod(t, loop);
        if (u < walk) return new(outside + heading * (u * speed), heading, true);
        u -= walk;
        if (u < pauseAt) return new(point, heading, false);
        u -= pauseAt;
        if (u < walk) return new(point - heading * (u * speed), -heading, true);
        return new(outside, -heading, false);
    }

    /// <summary>A walker on a loop of <paramref name="radius"/> round <paramref name="centre"/> (an ellipse, flatter across the view), at
    /// <paramref name="speed"/>; <paramref name="t"/> seconds in.</summary>
    public static MoverState Wander(Vector2 centre, Vector2 across, float radius, float speed, float t)
    {
        if (radius <= 0 || speed <= 0) return new(centre, across, false);
        across = across.LengthSquared() > 1e-8f ? Vector2.Normalize(across) : Vector2.UnitX;
        var depth = new Vector2(-across.Y, across.X);
        float a = radius, b = radius * 0.45f;
        float perimeter = MathF.PI * (3 * (a + b) - MathF.Sqrt((3 * a + b) * (a + 3 * b)));   // Ramanujan
        float w = MathF.Tau * speed / perimeter;
        float th = w * t;
        var at = centre + across * (a * MathF.Cos(th)) + depth * (b * MathF.Sin(th));
        var v = across * (-a * MathF.Sin(th)) + depth * (b * MathF.Cos(th));
        return new(at, v.LengthSquared() > 1e-8f ? Vector2.Normalize(v) : across, true);
    }

    /// <summary>The characters' yaw for a heading (x, z): 0 faces +Z.</summary>
    public static float YawOf(Vector2 heading) => MathF.Atan2(heading.X, heading.Y);

    static float Mod(float t, float m) => m <= 0 ? 0 : ((t % m) + m) % m;

    /// <summary>
    /// The step of a sequence playing at <paramref name="t"/> seconds and the time within it; each step lasts its length, at least
    /// <paramref name="minStep"/> seconds (a still pose holds, a short clip loops).
    /// </summary>
    public static (int Step, float Time) StepAt(IReadOnlyList<float> lengths, float t, float minStep = 2.5f)
    {
        if (lengths.Count == 0) return (0, 0);
        if (lengths.Count == 1) return (0, lengths[0] > 0 ? Mod(t, lengths[0]) : 0);
        float total = 0;
        foreach (var l in lengths) total += Math.Max(l, minStep);
        float u = Mod(t, total);
        for (int i = 0; i < lengths.Count; i++)
        {
            float span = Math.Max(lengths[i], minStep);
            if (u < span) return (i, lengths[i] > 0 ? Mod(u, lengths[i]) : 0);   // a short clip loops within its step
            u -= span;
        }
        return (lengths.Count - 1, 0);
    }
}
