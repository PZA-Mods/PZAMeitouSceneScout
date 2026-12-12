// PZA's Scene Scouter for Meitou (author PZA, GPLv3 or later). Private dev tool.
// Title easter egg "Gigachad Beep" (setting Off / 1 in 100 / Always; rolled once each time the title scene is built). Beep, the unique Hiver,
// joins the title's road fight with every stat at 1000, raised the way Meitou's own "Set stats to 1000" cheat raises them
// (CharacterStats.Boost(1000), DebugCommands.StatsTick), and drawn with the body those stats give (CharacterShape.BuildFromStats, as the world
// publishes it and as the title builds its wanderer): strength 1000 is muscle ~12.4 where 100 is ~1, and the shape does not clamp it, so he is
// drawn hugely broad. In a rag shirt and ragged halfpants, no weapon, so he fights with his fists and martial arts; each fighter his blows land on goes down for a while (the fight runs with damage off, so the knock-out is done as Meitou's
// own Beak Thing ambush does it) and he moves on to the next one standing. With no fight (a picked scene with "Roadside fight" off) he stands
// beside the wanderer instead, at the wanderer's size.
// How: a system of the fight's own world (as TitleAmbush is one), appended to TitleBattle.Systems (postfix) while the fight is made; it spawns
// Beep in the world's serial Inputs phase, sets his stats, kit and look, gives his orders, and takes his blows (ICombatHitObserver) to knock the
// victims out on the next tick. TitleBattle draws its characters in pairs (DrawnPosition keeps each pair round its centre), so a prefix on
// DrawnPosition draws Beep round the pair nearest him; a postfix on Fill gives his draw instance his stat-driven body (TitleBattle.Instance
// passes no Build, so its fighters keep their looks' own) and, when he poses, the wanderer's size. The Beak Thing's ambush is left out of
// a title Beep is in (their stagings don't mix).
// Fog Islands: Beep goes only for the Fogmen, and his blows kill them: the fight's world keeps its damage off (one BodyOptions for all), so each
// Fogman he lands a blow on is killed outright and thrown (as the Beak Thing throws its victims), and a ragdoll system is added to that world
// (Meitou adds one only for its ambush) so they fall as ragdolls. A killing blow that lands on the Head (an original head whose record allows
// severance) takes the head off as Meitou's decapitation does (MedicalState.Decapitate, the body drawn headless through Loadout.Decapitated),
// only when the player's "Decapitation" setting is on; for this egg every such head blow cuts (the rule's chance raised, settings untouched).
// The falling head and the neck's blood are drawn by the gameplay host's Decapitation effect, which the title's own fight world never feeds. When no Fogman is left standing, the title scene is staged anew after a pause,
// Beep kept, so the scene goes on.
// 0.7.0 (user 2026-12-11: "Gigachad Beep kills everything so quickly ... and I don't see any limb severs or decapitations!"): a fighter goes
// down only after BlowsToDown of his blows (a Fogman after BlowsToKill), so a fight lasts; each one he puts down rolls: DecapShare loses the
// head (killed; the body drawn headless, the head lying beside it: CharacterAppearance.SeveredHead in a lying pose), SeverShare a limb (the one
// struck, else any; down for good, the body drawn without it, the cut limb lying beside it with the game's severed-limb look, TitleDraws), the
// rest are knocked out and get up again a while later. These cuts are the egg's own and ignore the "Decapitation" setting (settings untouched).
// With nobody standing and nobody to get up, the scene is staged anew after a pause, Beep kept.
using System.Collections;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Ragdolls;

namespace PZA.SceneScout.Meitou;

static class TitleBeep
{
    internal const string BeepName = "Beep";
    internal static readonly string[] Shirts = ["Rag Shirt", "Black Rag Shirt", "Dyed Rag Shirt"];
    internal static readonly string[] Pants = ["Halfpants (ragged)", "Worn-out Shorts"];
    internal const int Odds = 100;
    /// <summary>Meitou's "Set stats to 1000" value (DebugCommands Stat1000).</summary>
    internal const float Stats1000 = 1000;
    const float DisplayScale = 2.5f;   // TitleBattle.DisplayScale (read from the game when it is there)

    static Action<string> s_log = _ => { };
    internal static Func<string> Mode = () => "1 in 100";
    static bool s_rolled;
    static Pending? s_pending;
    static BeepSystem? s_live;
    static FieldInfo? s_worldField, s_centresField;
    static float s_displayScale = DisplayScale;
    static int s_rolls, s_fails;

    /// <summary>What the next fight's world gets: the anchor Beep spawns at, and whether he poses (no fight) or fights.</summary>
    sealed record Pending(PopulationData Data, Vector2 At, float Yaw, bool Posing, float StandY, int Prey, CharacterRigs? Rigs);

    /// <summary>Stages the title scene anew (set by TitleSwitcher); Beep is kept for the next build.</summary>
    internal static Action Restage = () => { };
    static bool s_keep;

    internal static string? Init(Harmony h, Action<string> log)
    {
        s_log = log;
        var battle = typeof(global::Meitou.Game.Host.WorldSession).Assembly.GetType("Meitou.Game.Title.TitleBattle");
        if (battle is null) return "type TitleBattle";
        var systems = AccessTools.Method(battle, "Systems");
        var drawn = AccessTools.Method(battle, "DrawnPosition");
        var fill = AccessTools.Method(battle, "Fill");
        s_worldField = AccessTools.Field(battle, "_world");
        s_centresField = AccessTools.Field(battle, "_centres");
        if (AccessTools.Field(battle, "DisplayScale") is { IsLiteral: true } k && k.GetRawConstantValue() is float scale) s_displayScale = scale;
        if (systems is null || drawn is null || fill is null || s_worldField is null || s_centresField is null)
            return "TitleBattle.Systems / DrawnPosition / Fill / _world / _centres";
        h.Patch(systems, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleBeep), nameof(SystemsPostfix))));
        h.Patch(drawn, prefix: new HarmonyMethod(AccessTools.Method(typeof(TitleBeep), nameof(DrawnPositionPrefix))));
        h.Patch(fill, postfix: new HarmonyMethod(AccessTools.Method(typeof(TitleBeep), nameof(FillPostfix))));
        return null;
    }

    /// <summary>Rolls for this title scene (once per build); true: Beep is in it.</summary>
    internal static bool Roll()
    {
        string mode = Mode();
        if (s_keep) { s_keep = false; s_rolled = true; return true; }
        bool on = mode switch
        {
            "Always" => true,
            "Off" => false,
            _ => Random.Shared.Next(Odds) == 0,
        };
        s_rolled = on;
        if (on && s_rolls++ < 20) s_log($"Title easter egg: Gigachad Beep rolled ({mode})");
        return on;
    }

    internal static bool Rolled => s_rolled;

    /// <summary>
    /// Readies Beep for the fight about to be made (called from the TitleBattle.Create prefix): beside the first fight centre, or posing by the
    /// wanderer when <paramref name="wanderer"/> is given (no fight). False when the game has no Beep.
    /// </summary>
    /// <param name="prey">The faction (a position in the factions) Beep fights to the death, -1: knock-outs only.</param>
    internal static bool Prepare(PopulationData data, IReadOnlyList<Vector3>? centres, (Vector3 At, float Yaw)? wanderer, int prey = -1,
        CharacterRigs? rigs = null)
    {
        s_pending = null;
        if (!s_rolled) return false;
        if (data.Db.OfType(FcsRecordType.Character).All(r => r.BaseName != BeepName))
        {
            if (s_fails++ < 3) s_log("Title easter egg: the game has no character 'Beep'; left out");
            return false;
        }

        if (TitleSwitcher.PickedActor(ActorKeys.Beep) is { } placed)
        {
            // Where the player placed him in the Scene Scouter: posing there, or (in a fight) setting off from there.
            s_pending = new Pending(data, new Vector2(placed.X, placed.Z), placed.Yaw, wanderer is not null, placed.Y, wanderer is null ? prey : -1,
                wanderer is null ? rigs : null);
        }
        else if (wanderer is { } w)
        {
            // 0.6.0: a step right of him and behind on screen, clear of him, facing the camera (0.3.0-0.5.2 stood him 0.14 m off: in the
            // wanderer's own spot, user 2026-12-11).
            var (at3, yaw) = TitleSwitcher.BesideWanderer(w.At, RegionalMobs.BeepBeside);
            s_pending = new Pending(data, new Vector2(at3.X, at3.Z), yaw, true, at3.Y, -1, null);
            s_log($"Title easter egg: Beep poses {Vector2.Distance(new(at3.X, at3.Z), new(w.At.X, w.At.Z)) / 10:0.0} m from the wanderer");
        }
        else if (centres is { Count: > 0 })
        {
            var c = new Vector2(centres[0].X, centres[0].Z);
            var at = c + new Vector2(22, 0);
            var toward = c - at;
            s_pending = new Pending(data, at, MathF.Atan2(toward.X, toward.Y), false, 0, prey, rigs);
        }
        return s_pending is not null;
    }

    internal static void Forget() => s_pending = null;

    static void SystemsPostfix(ref IEnumerable<ITickSystem> __result, AnimationSystem animation, object? ambush, BodyOptions options)
    {
        if (Interlocked.Exchange(ref s_pending, null) is not { } p) return;
        lock (s_trophies) s_trophies.Clear();
        TitleDraws.SetLimbs("beep", null);
        var system = new BeepSystem(p.Data, p.At, p.Yaw, p.Posing, p.StandY, p.Prey, options.Decapitation, s_log);
        s_live = system;
        // Fallen Fogmen fall as ragdolls: the ragdoll system Meitou gives only its ambush's fight (its rigs from Create).
        if (p.Rigs is { } rigs && ambush is null && animation.Ragdolls is null)
        {
            var ragdolls = new RagdollSystem(rigs, null, options);
            animation.Ragdolls = ragdolls;
            __result = __result.Append(ragdolls);
        }
        __result = __result.Append(system);
    }

    /// <summary>Beep drawn round the pair nearest him (TitleBattle keeps each pair round its centre, scaled up), or where he poses.</summary>
    static bool DrawnPositionPrefix(object __instance, int i, IReadOnlyList<CharacterSnapshot> current, IReadOnlyList<CharacterSnapshot> previous,
        float alpha, ref Vector3 __result)
    {
        if (s_live is not { } beep || i >= current.Count || current[i].Id != beep.Id) return true;
        if (s_worldField!.GetValue(__instance) is not World world || !ReferenceEquals(world, beep.World)) return true;
        try
        {
            var now = current[i];
            var before = previous.Count > i && previous[i].Id == now.Id ? previous[i] : now;
            var at = Vector3.Lerp(before.Position, now.Position, alpha);
            if (beep.Posing)
            {
                __result = new Vector3(at.X, beep.StandY, at.Z);
                return false;
            }

            var centres = s_centresField!.GetValue(__instance) as IReadOnlyList<Vector3> ?? [];
            int best = -1;
            float bestGap = float.MaxValue;
            for (int p = 0; p < centres.Count && 2 * p + 1 < current.Count && 2 * p + 1 < previous.Count; p++)
            {
                var mid = (current[2 * p].Position + current[2 * p + 1].Position) / 2;
                float gap = Vector3.DistanceSquared(mid, at);
                if (gap < bestGap) (best, bestGap) = (p, gap);
            }

            if (best < 0)
            {
                __result = at with { Y = world.Walkability.GroundHeight(at.X, at.Z) };
                return false;
            }

            var middle = (current[2 * best].Position + current[2 * best + 1].Position) / 2;
            var oldMiddle = (previous[2 * best].Position + previous[2 * best + 1].Position) / 2;
            var position = centres[best] + (at - Vector3.Lerp(oldMiddle, middle, alpha)) * s_displayScale;
            position.Y = world.Walkability.GroundHeight(position.X, position.Z);
            __result = position;
            return false;
        }
        catch (Exception ex)
        {
            if (s_fails++ < 3) s_log("Title easter egg: drawing Beep failed: " + ex.Message);
            return true;
        }
    }

    static PropertyInfo? s_items;

    /// <summary>
    /// Beep's draw instance gets his stat-driven body (CharacterInstance.Build, which the renderer reshapes the rig and blends the normal maps
    /// with); a posing Beep also stands by the wanderer at the wanderer's size, not the fight's (2.5x, made to read far off).
    /// </summary>
    static void FillPostfix(object __instance, object list)
    {
        if (s_live is not { Look: not null } beep || s_worldField!.GetValue(__instance) is not World world || !ReferenceEquals(world, beep.World)) return;
        if (list is global::Meitou.Game.Rendering.Frame.CharacterDrawList draws) DrawTrophies(beep, draws);
        try
        {
            s_items ??= AccessTools.Property(list.GetType(), "Items");
            if (s_items?.GetValue(list) is not IList items) return;
            for (int k = 0; k < items.Count; k++)
            {
                object? item = items[k];
                if (item is null || !ReferenceEquals(item.GetType().GetProperty("Appearance")?.GetValue(item), beep.Look)) continue;
                if (beep.Build is { } build) item.GetType().GetProperty("Build")?.SetValue(item, (BodyBuild?)build);
                var scale = item.GetType().GetProperty("Scale");
                if (beep.Posing && scale?.GetValue(item) is float s) scale.SetValue(item, s / s_displayScale);
                items[k] = item;
            }
        }
        catch (Exception ex) { if (s_fails++ < 3) s_log("Title easter egg: sizing Beep failed: " + ex.Message); }
    }

    /// <summary>A head or limb Beep took off: the body's cut look (found again among the fight's draws), what lies beside it, and where it came to rest.</summary>
    sealed class Trophy
    {
        public required CharacterAppearance Body;
        public CharacterAppearance? Head;
        public int Limb = -1;
        public global::Meitou.Data.GameRecord? Race;
        public required double CutAt;
        public Vector3? Rest;
        public float Scale = 1, Yaw;
        public global::Meitou.Game.Rendering.Objects.DebrisPiece? Piece;
        public int Said;
    }

    static readonly List<Trophy> s_trophies = [];
    static readonly System.Diagnostics.Stopwatch s_real = System.Diagnostics.Stopwatch.StartNew();
    /// <summary>Seconds after the cut its body is taken to have come to rest (thrown, fallen); what lies beside it is laid there then.</summary>
    const double SettleSeconds = 2.5;

    internal static double RealSeconds => s_real.Elapsed.TotalSeconds;

    static void AddTrophy(Trophy t) { lock (s_trophies) s_trophies.Add(t); }

    /// <summary>The heads lying by their bodies (a draw instance each) and the cut limbs (the debris renderer's pieces, TitleDraws).</summary>
    static void DrawTrophies(BeepSystem beep, global::Meitou.Game.Rendering.Frame.CharacterDrawList list)
    {
        Trophy[] all;
        lock (s_trophies) all = [.. s_trophies];
        if (all.Length == 0) return;
        var pieces = new List<global::Meitou.Game.Rendering.Objects.DebrisPiece>();
        double now = RealSeconds;
        for (int n = 0; n < all.Length; n++)
        {
            var t = all[n];
            if (t.Rest is null)
            {
                var body = list.Items.FirstOrDefault(i => ReferenceEquals(i.Appearance, t.Body));
                if (body.Appearance is null) continue;
                (t.Scale, t.Yaw) = (body.Scale, body.Yaw);
                if (now - t.CutAt < SettleSeconds) continue;
                t.Rest = body.Position;
            }
            var rest = t.Rest.Value;
            var side = new Vector2(MathF.Cos(t.Yaw), -MathF.Sin(t.Yaw));
            if (t.Head is { } head)
            {
                var at = rest + new Vector3(side.X, 0, side.Y) * (6 * t.Scale);
                at.Y = TitleSwitcher.GroundAt(at.X, at.Z) ?? rest.Y;
                list.Add(new global::Meitou.Game.Rendering.Frame.CharacterInstance(long.MinValue + 400 + n, head, at, t.Yaw + 1.3f,
                    [new global::Meitou.Game.Rendering.Frame.CharacterPose("sleeponfloor", 0, 1)])
                { Scale = t.Scale, FullRateAnimation = true, DrawDistanceScale = 8 });
                if (t.Said++ == 0) s_log($"Title easter egg: a head lies on the ground by its body at ({at.X:0}, {at.Z:0})");
            }
            if (t.Limb >= 0)
            {
                if (t.Piece is null && TitleDraws.Host is { } host && t.Race is not null && beep.Data is { } data)
                {
                    var at = rest - new Vector3(side.X, 0, side.Y) * (7 * t.Scale);
                    at.Y = TitleSwitcher.GroundAt(at.X, at.Z) ?? rest.Y;
                    t.Piece = TitleDraws.LimbPiece(host, data.Db, t.Race, t.Limb, at, side, t.Scale);
                    s_log(t.Piece is null ? $"Title easter egg: no cut {TitleLooks.LimbNames[t.Limb]} to lay for that race"
                        : $"Title easter egg: a cut {TitleLooks.LimbNames[t.Limb]} lies on the ground by its body at ({at.X:0}, {at.Z:0})");
                    if (t.Piece is null) t.Limb = -1;
                }
                if (t.Piece is { } piece) pieces.Add(piece);
            }
        }
        TitleDraws.SetLimbs("beep", pieces);
    }

    /// <summary>Beep in the fight's own world (see the file's head).</summary>
    sealed class BeepSystem(PopulationData data, Vector2 at, float yaw, bool posing, float standY, int prey, bool decapitation, Action<string> log) : ICombatHitObserver
    {
        /// <summary>Blows that put a fighter down, a Fogman dead (0.7.0: one blow did it, "kills everything so quickly").</summary>
        internal const int BlowsToDown = 6, BlowsToKill = 3;
        /// <summary>Of those he puts down: the share that lose the head, the share that lose a limb (the rest are knocked out and get up again).</summary>
        internal const double DecapShare = 0.35, SeverShare = 0.35;
        const float WakeMin = 10, WakeMax = 15;
        const int RetargetTicks = 10;
        const float Throw = 40, Lift = 25, RestageSeconds = 12;
        float _clearSeconds;
        int _kills, _limbs, _downs;
        bool _restaged;
        readonly Dictionary<CharacterId, int> _blows = [];
        readonly Dictionary<CharacterId, double> _wake = [];
        readonly HashSet<CharacterId> _maimed = [];
        readonly Random _rng = new(97);
        public PopulationData Data => data;
        bool Cuts => true || decapitation;   // the egg's own cuts, whatever the Decapitation setting

        public World? World { get; private set; }
        public CharacterId Id { get; private set; } = CharacterId.None;
        public bool Posing => posing;
        public float StandY => standY;
        public CharacterAppearance? Look { get; private set; }
        public BodyBuild? Build { get; private set; }
        bool _failed;
        CharacterId _target = CharacterId.None;
        readonly List<(CharacterId Victim, int Part)> _struck = [];
        int _heads;

        public void Inputs(World world, IReadOnlyList<SimCommand> commands)
        {
            if (_failed) return;
            try
            {
                if (Id.IsNone) { Spawn(world); return; }

                // His blows of the last tick: a fighter goes down after BlowsToDown of them (a Fogman dies after BlowsToKill), as the Beak
                // Thing's ambush puts its fighters down; each one down rolls a head off, a limb off or a knock-out.
                double now = world.Tick * (double)world.TickSeconds;
                foreach (var (victim, part) in _struck)
                {
                    if (_maimed.Contains(victim) || _wake.ContainsKey(victim) || !Standing(world, victim) || prey >= 0 && !Prey(world, victim)) continue;
                    int n = _blows[victim] = _blows.GetValueOrDefault(victim) + 1;
                    if (n < (prey >= 0 ? BlowsToKill : BlowsToDown)) continue;
                    _blows[victim] = 0;
                    double roll = _rng.NextDouble();
                    if (Cuts && roll < DecapShare) Kill(world, victim, part, head: true);
                    else if (Cuts && roll < DecapShare + SeverShare) Maim(world, victim, part, kill: prey >= 0);
                    else if (prey >= 0) Kill(world, victim, part, head: false);
                    else
                    {
                        KnockOut(world, victim);
                        _wake[victim] = now + WakeMin + _rng.NextDouble() * (WakeMax - WakeMin);
                    }
                    _downs++;
                }
                _struck.Clear();
                foreach (var (who, when) in _wake.Where(w => w.Value <= now).ToList())
                {
                    _wake.Remove(who);
                    if (world.Characters.Cold(who.Slot)?.Medical is { } medical && medical.WakeUp()) world.Characters.Next[who.Slot].Velocity = Vector3.Zero;
                }

                if (posing) return;
                if (!_restaged)
                {
                    // Nobody he goes for standing, nobody to get up: after a pause, the scene is staged anew (Beep kept) so the title goes on.
                    bool left = world.Snapshot.Characters.Any(c => c.Id != Id && (prey < 0 || Prey(world, c.Id)) && Standing(world, c.Id)) || _wake.Count > 0;
                    _clearSeconds = left ? 0 : _clearSeconds + world.TickSeconds;
                    if (_downs > 0 && _clearSeconds >= RestageSeconds)
                    {
                        _restaged = true;
                        s_keep = true;
                        lock (s_trophies) s_trophies.Clear();
                        TitleDraws.SetLimbs("beep", null);
                        log($"Title easter egg: Beep put {_downs} down ({_kills} killed, {_heads} heads off, {_limbs} limbs off); the scene is staged anew");
                        Restage();
                        return;
                    }
                }
                if (world.Tick % RetargetTicks != 0) return;
                if (!_target.IsNone && Standing(world, _target)) return;
                _target = world.Snapshot.Characters
                    .Where(c => c.Id != Id && (prey < 0 || Prey(world, c.Id)) && Standing(world, c.Id))
                    .OrderBy(c => Vector3.DistanceSquared(c.Position, world.Characters.Next[Id.Slot].Position))
                    .Select(c => c.Id).DefaultIfEmpty(CharacterId.None).First();
                if (!_target.IsNone)
                    world.Commands.Enqueue(new AttackOrder([Id], _target) { Row = TaskType.FocusedMeleeAttack, Source = TaskSource.Order, Tick = world.Tick + 1 });
            }
            catch (Exception ex)
            {
                _failed = true;
                log("Title easter egg: Beep stopped: " + ex.Message);
            }
        }

        public void HitResolved(World world, in CombatHit hit)
        {
            var victim = hit.Victim;
            if (hit.Attacker == Id && hit.Source == CombatHitSource.Melee && !_struck.Exists(s => s.Victim == victim)) _struck.Add((victim, hit.Part));
        }

        bool Prey(World world, CharacterId id) => world.Characters.Cold(id.Slot)?.Faction == prey;

        /// <summary>A fighter he puts down for good: killed (and, asked, the head cut off: the body drawn headless, the head laid beside it), and
        /// thrown from him into his ragdoll (as the Beak Thing's victims are).</summary>
        void Kill(World world, CharacterId victim, int part, bool head)
        {
            if (world.Characters.Cold(victim.Slot) is not { Medical: { Dead: false } medical } cold) return;
            var events = new List<MedicalEvent>();
            medical.Kill(events);
            if (events.Count == 0) return;
            _kills++;
            _maimed.Add(victim);
            if (head && cold.Appearance is { Loadout: not null } before)
            {
                medical.Decapitate(events);
                var headless = TitleLooks.Cut(data, before, [], head: true);
                cold.Appearance = headless;
                AddTrophy(new Trophy { Body = headless, Head = before.SeveredHead(), CutAt = RealSeconds });
                _heads++;
                log($"Title easter egg: Beep takes a head off (blow on part {part}); {_heads} so far");
            }
            var table = world.Characters;
            TaskStart.Stand(table, victim.Slot);
            table.Next[victim.Slot].Velocity = Vector3.Zero;
            var from = table.Next[Id.Slot].Position;
            var away = new Vector2(table.Next[victim.Slot].Position.X - from.X, table.Next[victim.Slot].Position.Z - from.Z);
            away = away.LengthSquared() > 1e-6f ? Vector2.Normalize(away) : Vector2.UnitX;
            cold.Launch = new Vector3(away.X * Throw, Lift, away.Y * Throw);
        }

        /// <summary>A fighter he puts down losing a limb: the one his blow struck when it is a limb, else any; down for good (killed for his prey),
        /// the body drawn without it and the limb laid beside it.</summary>
        void Maim(World world, CharacterId victim, int part, bool kill)
        {
            if (world.Characters.Cold(victim.Slot) is not { Medical: { Dead: false } medical } cold || cold.Appearance is not { Loadout: not null } before) return;
            int slot = (uint)part < (uint)medical.Parts.Count && medical.Parts[part].Template.LimbSlot is >= 0 and < 4 and var struck ? struck : _rng.Next(4);
            foreach (var p in medical.Parts)
                if (p.Template.LimbSlot == slot && p.Limb == LimbState.Original) p.Limb = LimbState.Stump;
            if (kill) Kill(world, victim, part, head: false);
            else
            {
                KnockOut(world, victim);
                _maimed.Add(victim);
            }
            var cut = TitleLooks.Cut(data, before, [slot]);
            cold.Appearance = cut;
            AddTrophy(new Trophy { Body = cut, Limb = slot, Race = before.Loadout!.Race, CutAt = RealSeconds });
            _limbs++;
            log($"Title easter egg: Beep takes a {TitleLooks.LimbNames[slot]} off; {_limbs} limb(s) so far");
        }

        static bool Standing(World world, CharacterId id) =>
            world.Characters.Cold(id.Slot)?.Medical is not { Incapacitated: true };

        static void KnockOut(World world, CharacterId victim)
        {
            if (world.Characters.Cold(victim.Slot)?.Medical is not { Incapacitated: false } medical) return;
            var events = new List<MedicalEvent>();
            medical.KnockOut(600, events);   // its timer does not run in the title's fight (medical ticks off); woken by hand
            if (events.Count == 0) return;
            TaskStart.Stand(world.Characters, victim.Slot);
            world.Characters.Next[victim.Slot].Velocity = Vector3.Zero;
        }

        void Spawn(World world)
        {
            World = world;
            var record = data.Db.OfType(FcsRecordType.Character).First(r => r.BaseName == BeepName);
            using (var population = new PopulationSystem(data, new PopulationSettings { Background = false }))
                Id = population.SpawnSandbox(world, record.StringId, at, false, yaw, 97);
            if (world.Characters.Cold(Id.Slot) is not { } cold) { _failed = true; log("Title easter egg: Beep did not spawn"); return; }

            // Every stat at 1000, as Meitou's "Set stats to 1000" cheat sets a character's (strength, toughness, unarmed and martial arts among them).
            cold.Stats?.Boost(Stats1000);
            if (cold.Medical is { } fed) fed.Hunger = MedicalState.MaxHunger;

            // No weapon in his kit, so he fights with his fists (martial arts at 1000).
            if (cold.Inventory is { } inventory)
                foreach (var item in inventory.All().Where(x => x.Type is FcsRecordType.Weapon or FcsRecordType.Crossbow).ToList())
                    inventory.Remove(item);

            // Drawn in a rag shirt and ragged halfpants only.
            var kit = new List<string>();
            if (cold.Appearance?.Loadout is { } loadout)
            {
                var dressed = TitleLooks.Copy(loadout);
                foreach (var names in new[] { Shirts, Pants })
                    if (names.Select(n => data.Db.Records.Values.FirstOrDefault(r => r.Type == FcsRecordType.Armour && r.BaseName == n)).FirstOrDefault(r => r is not null) is { } worn)
                    {
                        dressed.Clothing.Add(new LoadoutItem(worn) { Quality = 1 });
                        kit.Add(worn.BaseName);
                    }
                if (data.Appearances?.Create(record.StringId, dressed) is { } look) cold.Appearance = look;
            }
            Look = cold.Appearance;
            if (cold.Stats is { } boosted && Look is not null)
                Build = CharacterShape.BuildFromStats(Look.Female, boosted, static (st, e) => st.Stored(e), MedicalState.MaxHunger);
            log($"Title easter egg: Beep {(posing ? "poses by the wanderer" : prey >= 0 ? "fights the Fogmen to the death" : "joins the road fight")}: stats 1000, " +
                $"{(kit.Count > 0 ? string.Join(" + ", kit) : "his own clothes")}, fists; body muscle {Build?.ShapeMuscle:0.0} (1 at stats 100), definition {Build?.Definition:0.00}");
        }
    }
}
