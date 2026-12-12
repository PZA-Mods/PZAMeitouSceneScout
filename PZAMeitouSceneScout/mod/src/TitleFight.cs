// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// The roadside fight's people in a picked scene. Meitou's TitleBattle.Create looks up its pair by name (Character records by BaseName "Paladin"
// and "Dust Bandit", factions "The Holy Nation" and "Dust Bandits") and hands them to TitleBattle's private constructor. A prefix on Create does
// the same lookup for the pair regional-fighters.json gives the picked scene's region and calls that constructor itself; the Beak Thing's
// ambush cast is built as Create builds it. Anything missing or failing: Meitou's own Create runs (its own pair), said once per scene.
// Meitou's own title view never comes here (no picked scene), so it keeps its fight.
// 0.7.0 (user 2026-12-11): a row may be staged "always" (Bast's Samurai against the Holy Nation, Rebirth's Paladins), even with the setting off;
// a row with "knockout" adds a system to the fight's world (appended to TitleBattle.Systems) that counts the blows landed on that side: after
// "blows" of them the fighter goes down knocked out (as Meitou's Beak Thing ambush puts its fighters down: the fight runs with damage off),
// lies there a while and gets up again (MedicalState.WakeUp), and the pair takes up the fight once more.
using System.Reflection;
using System.Numerics;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;

namespace PZA.SceneScout.Meitou;

static class TitleFight
{
    static Action<string> s_log = _ => { };
    static string s_tablePath = "";
    static ConstructorInfo? s_ctor;
    static ConstructorInfo? s_castCtor;
    static MethodInfo? s_beak;
    static readonly HashSet<string> s_said = [];

    /// <summary>The picked scene (null: Meitou's own view) and whether the fight is staged there; set by TitleSwitcher.</summary>
    internal static Func<TitleScene?> Scene = () => null;

    /// <summary>The wanderer's place and facing when Beep rolled for a picked scene whose fight is left out: he poses there alone.</summary>
    internal static (Vector3 At, float Yaw)? BeepAlone;

    /// <summary>The faction Beep fights to the death where the regional pair has it (the Fog Islands' Fogmen).</summary>
    internal const string BeepPrey = "Fogmen";

    /// <summary>Finds TitleBattle.Create, its private constructor and the ambush cast; patches Create. Null: ready; else what is missing.</summary>
    internal static string? Init(Harmony h, string folder, Action<string> log)
    {
        s_log = log;
        s_tablePath = Path.Combine(folder, RegionalFighters.FileName);
        RegionalFighters.Load(s_tablePath, log);   // writes the defaults for the player to edit

        var (create, missing) = Resolve();
        if (missing is not null) return missing;
        h.Patch(create!, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleFight), nameof(CreatePrefix))),
            finalizer: new HarmonyMethod(AccessTools.Method(typeof(TitleFight), nameof(CreateFinalizer))));
        if (AccessTools.Method(create!.DeclaringType!, "Systems") is { } systems)
            h.Patch(systems, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleFight), nameof(SystemsPostfix))));
        else log("Regional fighters: TitleBattle.Systems not found; nobody is knocked out");
        return null;
    }

    /// <summary>The members the hook needs in this Meitou (the offline check calls it too).</summary>
    internal static (MethodInfo? Create, string? Missing) Resolve()
    {
        var battle = typeof(global::Meitou.Game.Host.WorldSession).Assembly.GetType("Meitou.Game.Title.TitleBattle");
        if (battle is null) return (null, "type TitleBattle");
        var create = AccessTools.Method(battle, "Create");
        if (create is null || create.GetParameters().Length != 7) return (null, "TitleBattle.Create (7 parameters)");
        s_ctor = AccessTools.GetDeclaredConstructors(battle).FirstOrDefault(c =>
            c.GetParameters() is { Length: 10 } p && p[0].ParameterType == typeof(PopulationData) && p[5].ParameterType == typeof(string)
            && p[6].ParameterType == typeof(string) && p[7].ParameterType == typeof(int) && p[8].ParameterType == typeof(int));
        if (s_ctor is null) return (null, "TitleBattle's constructor (data, ground, centres, lengths, library, a, b, factionA, factionB, cast)");
        var castType = s_ctor.GetParameters()[9].ParameterType;
        s_castCtor = AccessTools.GetDeclaredConstructors(castType).FirstOrDefault(c => c.GetParameters().Length == 3);
        s_beak = AccessTools.Method(battle, "BeakRecord", [typeof(PopulationData)]);
        if (s_castCtor is null || s_beak is null) return (null, "TitleBattle.AmbushCast / BeakRecord");
        return (create, null);
    }

    static void SayOnce(string text)
    {
        lock (s_said) if (!s_said.Add(text)) return;
        s_log(text);
    }

    /// <summary>A Character record's id by its English name (as Create finds Meitou's pair), or by its string id.</summary>
    internal static string? CharacterId(global::Meitou.Data.GameDatabase db, string name) =>
        db.OfType(FcsRecordType.Character).FirstOrDefault(r => r.BaseName == name)?.StringId
        ?? db.OfType(FcsRecordType.Character).FirstOrDefault(r => r.StringId == name || r.Name == name)?.StringId;

    /// <summary>A faction's position in <paramref name="factions"/> by its English name, shown name or id; -1 when absent.</summary>
    internal static int FactionIndex(IReadOnlyList<global::Meitou.Data.Gameplay.FactionData> factions, string name)
    {
        for (int i = 0; i < factions.Count; i++) if (factions[i].BaseName == name) return i;
        for (int i = 0; i < factions.Count; i++) if (factions[i].Name == name || factions[i].Id == name) return i;
        return -1;
    }

    /// <summary>The row whose fight is staged in <paramref name="scene"/> even with the roadside fight setting off; null: none.</summary>
    internal static FighterRule? Always(TitleScene? scene)
    {
        if (scene is null) return null;
        var rule = RegionalFighters.Choose(RegionalFighters.Load(s_tablePath, s_log), scene.BiomeId, scene.BiomeName, scene.SpotName);
        return rule is { Always: true } ? rule : null;
    }

    /// <summary>The knock-outs the next fight's world gets: the side's faction and the blows.</summary>
    static (int Faction, int Blows, string Note)? s_knockout;

    static void SystemsPostfix(ref IEnumerable<ITickSystem> __result)
    {
        var pending = s_knockout;   // (a value tuple: Interlocked.Exchange refuses it at run time)
        s_knockout = null;
        if (pending is not { } ko) return;
        __result = __result.Append(new KnockoutSystem(ko.Faction, ko.Blows, ko.Note, s_log));
    }

    /// <summary>One side of a title fight goes down after so many blows and gets up again a while later (see the file's head).</summary>
    sealed class KnockoutSystem(int faction, int blows, string note, Action<string> log) : ICombatHitObserver
    {
        const float DownMin = 9, DownMax = 16;
        readonly Dictionary<global::Meitou.Simulation.CharacterId, int> _blows = [];
        readonly List<global::Meitou.Simulation.CharacterId> _struck = [];
        readonly Dictionary<global::Meitou.Simulation.CharacterId, double> _wake = [];
        readonly Random _rng = new(173);
        int _downs, _said;
        bool _failed;

        public void HitResolved(World world, in CombatHit hit)
        {
            if (hit.Source != CombatHitSource.Melee || world.Characters.Cold(hit.Victim.Slot)?.Faction != faction) return;
            if (world.Characters.Cold(hit.Attacker.Slot)?.Faction == faction) return;
            _struck.Add(hit.Victim);
        }

        public void Inputs(World world, IReadOnlyList<SimCommand> commands)
        {
            if (_failed) return;
            try
            {
                double now = world.Tick * (double)world.TickSeconds;
                foreach (var victim in _struck)
                {
                    if (_wake.ContainsKey(victim) || world.Characters.Cold(victim.Slot)?.Medical is not { Incapacitated: false } medical) continue;
                    int n = _blows[victim] = _blows.GetValueOrDefault(victim) + 1;
                    if (n < blows) continue;
                    var events = new List<MedicalEvent>();
                    medical.KnockOut(600, events);
                    TaskStart.Stand(world.Characters, victim.Slot);
                    world.Characters.Next[victim.Slot].Velocity = Vector3.Zero;
                    _blows[victim] = 0;
                    _wake[victim] = now + DownMin + _rng.NextDouble() * (DownMax - DownMin);
                    _downs++;
                    if (_said++ < 6) log($"Regional fighters: {note}: a fighter goes down after {blows} blows ({_downs} down so far); up again in a while");
                }
                _struck.Clear();
                foreach (var (who, at) in _wake.Where(w => w.Value <= now).ToList())
                {
                    _wake.Remove(who);
                    if (world.Characters.Cold(who.Slot)?.Medical is not { } medical || !medical.WakeUp()) continue;
                    world.Characters.Next[who.Slot].Velocity = Vector3.Zero;
                    // The fight again: the nearest one standing of the other side and this one at each other.
                    var me = world.Characters.Next[who.Slot].Position;
                    var foe = world.Snapshot.Characters.Where(c => c.Id != who && world.Characters.Cold(c.Id.Slot) is { } cold && cold.Faction != faction
                            && cold.Medical is { Incapacitated: false })
                        .OrderBy(c => Vector3.DistanceSquared(c.Position, me)).Select(c => c.Id).DefaultIfEmpty(global::Meitou.Simulation.CharacterId.None).First();
                    if (foe.IsNone) continue;
                    world.Commands.Enqueue(new AttackOrder([foe], who) { Tick = world.Tick + 1 });
                    world.Commands.Enqueue(new AttackOrder([who], foe) { Tick = world.Tick + 4 });
                }
            }
            catch (Exception ex)
            {
                _failed = true;
                log("Regional fighters: knock-outs stopped: " + ex.Message);
            }
        }
    }

    static Exception? CreateFinalizer(Exception? __exception)
    {
        TitleBeep.Forget();   // a Beep readied for a fight that was not made goes no further
        return __exception;
    }

    static bool CreatePrefix(object?[] __args, ref object? __result)
    {
        if (__args[0] is not PopulationData data) return true;
        var scene = Scene();
        var alone = BeepAlone;
        BeepAlone = null;
        try
        {
            // Beep alone by the wanderer (the picked scene's fight is off): a fight of no pairs, Beep its only character.
            if (alone is { } wanderer)
            {
                if (!TitleBeep.Prepare(data, null, wanderer)) { __result = null; return false; }
                string any = CharacterId(data.Db, TitleBeep.BeepName)!;
                __result = s_ctor!.Invoke([data, __args[1], new List<Vector3>(), __args[3], __args[4], any, any, 0, 0, null]);
                return false;
            }

            // The regional pair for a picked scene (null: Meitou's own pair).
            (string A, string B, int FA, int FB, FighterRule Rule)? pair = null;
            if (scene is not null)
            {
                var rules = RegionalFighters.Load(s_tablePath, s_log);
                if (RegionalFighters.Choose(rules, scene.BiomeId, scene.BiomeName, scene.SpotName) is not { } rule)
                    SayOnce($"Regional fighters: no row fits '{scene.Name}' [{scene.BiomeName}]; Meitou's own fight");
                else
                {
                    var a = CharacterId(data.Db, rule.FighterA);
                    var b = CharacterId(data.Db, rule.FighterB);
                    int fa = FactionIndex(data.Factions, rule.FactionA), fb = FactionIndex(data.Factions, rule.FactionB);
                    if (a is null || b is null || fa < 0 || fb < 0 || data.PlayerFaction < 0)
                    {
                        var gone = new List<string>();
                        if (a is null) gone.Add("character '" + rule.FighterA + "'");
                        if (b is null) gone.Add("character '" + rule.FighterB + "'");
                        if (fa < 0) gone.Add("faction '" + rule.FactionA + "'");
                        if (fb < 0) gone.Add("faction '" + rule.FactionB + "'");
                        if (data.PlayerFaction < 0) gone.Add("the player's faction");
                        SayOnce($"Regional fighters: '{scene.Name}' keeps Meitou's own fight: the game has no {string.Join(", ", gone)}");
                    }
                    else pair = (a, b, fa, fb, rule);
                }
            }

            // Beep joins the fight (the Beak Thing's ambush is left out then); where the pair has Fogmen, they are his prey.
            if (TitleBeep.Rolled)
            {
                int prey = pair is { } p && (p.Rule.FactionA == BeepPrey || p.Rule.FactionB == BeepPrey)
                    ? (p.Rule.FactionA == BeepPrey ? p.FA : p.FB) : -1;
                if (TitleBeep.Prepare(data, __args[2] as IReadOnlyList<Vector3>, null, prey, __args[6] as CharacterRigs)) __args[5] = null;
            }

            if (pair is not { } chosen) return true;

            // The ambush cast as Create makes it: the stage (a boxed TitleStage, or null), the rigs and the Beak Thing's record.
            object? cast = null;
            if (__args[5] is { } stage && __args[6] is { } rigs && s_beak!.Invoke(null, [data]) is string beak)
                cast = s_castCtor!.Invoke([stage, rigs, beak]);

            // 0.7.0: that side goes down after so many blows (the system joins the world the constructor makes).
            var koSide = chosen.Rule.Knockout.Trim().ToLowerInvariant();
            s_knockout = koSide is "a" or "b" ? (koSide == "a" ? chosen.FA : chosen.FB, chosen.Rule.BlowsUsed, chosen.Rule.Note) : null;
            try { __result = s_ctor!.Invoke([data, __args[1], __args[2], __args[3], __args[4], chosen.A, chosen.B, chosen.FA, chosen.FB, cast]); }
            finally { s_knockout = null; }
            SayOnce($"Regional fighters: '{scene!.Name}' [{scene.BiomeName}] gets {chosen.Rule}{(cast is null ? "" : " (with the Beak Thing's ambush)")}");
            return false;
        }
        catch (Exception ex)
        {
            var inner = ex is TargetInvocationException { InnerException: { } e } ? e : ex;
            SayOnce($"Regional fighters: '{scene?.Name ?? "Meitou default"}' keeps Meitou's own fight ({inner.GetType().Name}: {inner.Message})");
            return true;
        }
    }
}
