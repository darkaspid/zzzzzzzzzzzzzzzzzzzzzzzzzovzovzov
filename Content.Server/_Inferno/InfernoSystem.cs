using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion.Components;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace Content.Server._Inferno;

/// <summary>Сгенерировано Install-Inferno.ps1. Жёсткий огонь, давление и взрывы.</summary>
public sealed partial class InfernoSystem : EntitySystem
{
    // ---- крутилки ----
    private const float FireDamageMul = 2.0f;      // доп. урон от горения
    private const float HotGasTemp = 380f;         // К, с этого газ калечит структуры
    private const float OverPressure = 350f;       // кПа, с этого давление ломает структуры
    private const float StructureDamageMul = 0.6f; // доля доп. Structural-урона по закреплённым объектам
    private const int   SweepPerSecond = 200;      // сколько сущностей проверяем за проход

    [Dependency] AtmosphereSystem _atmos = default!;
    [Dependency] FlammableSystem _flam = default!;
    [Dependency] DamageableSystem _dmg = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedMapSystem _maps = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] TileSystem _tile = default!;
    [Dependency] ITileDefinitionManager _tiles = default!;
    [Dependency] IRobustRandom _rng = default!;
    [Dependency] IGameTiming _timing = default!;

    private readonly List<EntityUid> _pool = new();
    private int _cursor;
    private readonly Dictionary<EntityUid, int> _soot = new();
    private readonly List<After> _after = new();
    private TimeSpan _next;
    private int _budget;

    private sealed partial class After
    {
        public MapCoordinates C;
        public float R;
        public TimeSpan End;
    }

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ExplosiveComponent, EntityTerminatingEvent>(OnExplosiveGone);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next)
            return;
        _next = now + TimeSpan.FromSeconds(0.75);
        _budget = 140;

        Burn();
        Sweep();
        Aftermath(now);
    }

    // ---------------- горящие сущности ----------------
    private void Burn()
    {
        var burning = new List<(EntityUid Uid, FlammableComponent Fl)>();
        var q = EntityQueryEnumerator<FlammableComponent>();
        while (q.MoveNext(out var uid, out var fl))
        {
            if (fl.OnFire && fl.FireStacks > 0.01f)
                burning.Add((uid, fl));
        }

        foreach (var (uid, fl) in burning)
        {
            if (TerminatingOrDeleted(uid) || !TryComp<TransformComponent>(uid, out var xf))
                continue;

            var mc = _xform.GetMapCoordinates(uid, xf);
            var stacks = Math.Clamp(fl.FireStacks, 0f, 15f);
            var mob = HasComp<MobStateComponent>(uid);

            // визуал
            if (_rng.Prob(0.55f)) Fx("InfernoEmber", mc, 0.45f);
            if (_rng.Prob(0.25f + stacks * 0.04f)) Fx("InfernoSmoke", mc, 0.4f);
            if (!mob && stacks > 1.5f && _rng.Prob(0.4f)) Fx("InfernoFlame", mc, 0.3f);

            // сам горящий
            if (xf.Anchored && stacks > 1f)
                AddSoot(uid);
            if (stacks > 2f)
                Damage(uid, "Heat", Math.Min(14f, stacks * (mob ? 0.4f : 1.25f) * FireDamageMul), !mob);

            // соседи: предметы, структуры, люди
            foreach (var e in _lookup.GetEntitiesInRange<DamageableComponent>(xf.Coordinates, 1.15f))
            {
                var o = e.Owner;
                if (o == uid || TerminatingOrDeleted(o) || !TryComp<TransformComponent>(o, out var oXf))
                    continue;

                var oMob = HasComp<MobStateComponent>(o);
                if (oXf.Anchored && stacks > 1.5f)
                    AddSoot(o);
                if (stacks > 1f)
                    Damage(o, "Heat", Math.Min(8f, stacks * 0.85f * FireDamageMul), !oMob);
                if (stacks > 2.5f && !TerminatingOrDeleted(o) && TryComp<FlammableComponent>(o, out var ofl) && !ofl.OnFire &&
                    _rng.Prob(0.12f + stacks * 0.025f))
                    _flam.AdjustFireStacks(o, 1f + stacks * 0.25f, ofl, ignite: true);
            }

            // пол
            if (stacks > 1f && xf.GridUid is { } grid && _rng.Prob(0.08f + stacks * 0.025f))
                BurnTile(grid, mc.Position, stacks > 9f);
        }
    }

    // ---------------- раскалённый газ и давление ----------------
    private void Sweep()
    {
        if (_cursor >= _pool.Count)
        {
            _pool.Clear();
            _cursor = 0;
            var q = EntityQueryEnumerator<DamageableComponent, TransformComponent>();
            while (q.MoveNext(out var u, out _, out var x))
            {
                if (x.GridUid != null)
                    _pool.Add(u);
            }
            foreach (var k in new List<EntityUid>(_soot.Keys))
            {
                if (TerminatingOrDeleted(k))
                    _soot.Remove(k);
            }
        }

        for (var i = 0; i < SweepPerSecond && _cursor < _pool.Count; i++)
        {
            var uid = _pool[_cursor++];
            if (TerminatingOrDeleted(uid) || HasComp<MobStateComponent>(uid))
                continue;

            var mix = _atmos.GetContainingMixture(uid, false, false);
            if (mix == null)
                continue;

            var xf = Transform(uid);
            var t = mix.Temperature;
            var p = mix.Pressure;

            if (t > HotGasTemp)
            {
                var amt = Math.Min(35f, (t - HotGasTemp) / 20f);
                Damage(uid, "Heat", amt, true);
                if (xf.Anchored) AddSoot(uid);
                var mc = _xform.GetMapCoordinates(uid, xf);
                if (t > 620f && _rng.Prob(0.35f)) Fx("InfernoEmber", mc, 0.5f);
                if (t > 560f && TryComp<FlammableComponent>(uid, out var fl) && !fl.OnFire && _rng.Prob(0.35f))
                    _flam.AdjustFireStacks(uid, 1f, fl, ignite: true);
                if (t > 620f && xf.GridUid is { } g && _rng.Prob(0.2f))
                    BurnTile(g, mc.Position, t > 1100f);
            }

            if (p > OverPressure)
            {
                var over = (p - OverPressure) / 100f;
                Damage(uid, "Blunt", Math.Min(40f, over * over * 2f), true);
                if (xf.Anchored && _rng.Prob(0.3f))
                    Fx("InfernoSmoke", _xform.GetMapCoordinates(uid, xf), 0.5f);
            }
        }
    }

    // ---------------- взрывы ----------------
    private void OnExplosiveGone(Entity<ExplosiveComponent> ent, ref EntityTerminatingEvent args)
    {
        if (!ent.Comp.Exploded)
            return;

        var mc = _xform.GetMapCoordinates(ent.Owner);
        if (mc.MapId == MapId.Nullspace)
            return;

        var gridUid = Transform(ent.Owner).GridUid;
        var power = Math.Max(ent.Comp.TotalIntensity, 10f);
        var radius = Math.Clamp(MathF.Sqrt(power) / 4.5f, 2f, 16f);
        _budget += 200;

        Fx(power > 2500f ? "InfernoShockwaveBig" : "InfernoShockwave", mc, 0f);
        Fx("InfernoFireball", mc, 0f);

        for (var i = 0; i < (int)Math.Clamp(radius * 6f, 10f, 90f); i++) Fx("InfernoEmber", mc, radius * 0.9f);
        for (var i = 0; i < (int)Math.Clamp(radius * 2.5f, 5f, 36f); i++) Fx("InfernoSmoke", mc, radius * 0.8f);
        for (var i = 0; i < (int)Math.Clamp(radius * 1.5f, 3f, 20f); i++) Fx("InfernoScorch" + _rng.Next(1, 4), mc, radius * 0.8f);

        if (gridUid is { } grid)
        {
            var n = (int)Math.Clamp(radius * radius, 4f, 160f);
            for (var i = 0; i < n; i++)
            {
                var a = _rng.NextFloat() * MathF.Tau;
                var r = MathF.Sqrt(_rng.NextFloat()) * radius;
                BurnTile(grid, mc.Position + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r, power > 1500f);
            }
        }

        // поджог и добивание огнём
        var stacks = Math.Clamp(3f + power / 700f, 3f, 14f);
        foreach (var e in _lookup.GetEntitiesInRange<FlammableComponent>(mc, radius * 1.3f))
        {
            if (e.Owner != ent.Owner && !TerminatingOrDeleted(e.Owner))
                _flam.AdjustFireStacks(e.Owner, stacks, e.Comp, ignite: true);
        }
        foreach (var e in _lookup.GetEntitiesInRange<DamageableComponent>(mc, radius * 0.8f))
        {
            if (e.Owner == ent.Owner || TerminatingOrDeleted(e.Owner))
                continue;
            var mob = HasComp<MobStateComponent>(e.Owner);
            Damage(e.Owner, "Heat", Math.Clamp(power / 45f, 5f, 160f), !mob);
        }

        _after.Add(new After { C = mc, R = radius, End = _timing.CurTime + TimeSpan.FromSeconds(5 + radius * 0.8f) });
    }

    private void Aftermath(TimeSpan now)
    {
        for (var i = _after.Count - 1; i >= 0; i--)
        {
            var a = _after[i];
            if (now > a.End || !_maps.MapExists(a.C.MapId)) { _after.RemoveAt(i); continue; }

            var n = (int)Math.Clamp(a.R, 2f, 10f);
            for (var k = 0; k < n; k++)
                Fx(_rng.Prob(0.5f) ? "InfernoSmoke" : "InfernoEmber", a.C, a.R);

            if (_rng.Prob(0.45f))
            {
                foreach (var e in _lookup.GetEntitiesInRange<FlammableComponent>(a.C, a.R))
                {
                    if (!e.Comp.OnFire && !TerminatingOrDeleted(e.Owner))
                    {
                        _flam.AdjustFireStacks(e.Owner, 3f, e.Comp, ignite: true);
                        break;
                    }
                }
            }
        }
    }

    // ---------------- хелперы ----------------
    private void Damage(EntityUid uid, string type, float amount, bool ignoreResistances)
    {
        if (amount <= 0f || TerminatingOrDeleted(uid))
            return;
        var spec = new DamageSpecifier();
        spec.DamageDict[type] = FixedPoint2.New(amount);
        if (TryComp<TransformComponent>(uid, out var xf) && xf.Anchored && type is "Heat" or "Blunt" or "Shock")
            spec.DamageDict["Structural"] = FixedPoint2.New(amount * StructureDamageMul);
        _dmg.TryChangeDamage(uid, spec, ignoreResistances: ignoreResistances);
    }

    private void Fx(string proto, MapCoordinates mc, float spread)
    {
        if (_budget <= 0 || !_maps.MapExists(mc.MapId))
            return;
        _budget--;
        var p = mc.Position;
        if (spread > 0f)
        {
            var a = _rng.NextFloat() * MathF.Tau;
            var r = MathF.Sqrt(_rng.NextFloat()) * spread;
            p += new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
        }
        Spawn(proto, new MapCoordinates(p, mc.MapId));
    }

    private void AddSoot(EntityUid uid)
    {
        _soot.TryGetValue(uid, out var level);
        if (level >= 4)
            return;

        var chance = level switch
        {
            0 => 0.9f,
            1 => 0.7f,
            2 => 0.5f,
            _ => 0.3f,
        };
        if (!_rng.Prob(chance))
            return;

        _soot[uid] = level + 1;
        var offset = new Vector2(_rng.NextFloat(-0.35f, 0.35f), _rng.NextFloat(-0.35f, 0.35f));
        SpawnAttachedTo(_rng.Prob(0.5f) ? "InfernoSoot1" : "InfernoSoot2", new EntityCoordinates(uid, offset));
    }

    /// <summary>плитка -> обгоревшая -> обугленная -> (heavy) голая обшивка</summary>
    private void BurnTile(EntityUid gridUid, Vector2 world, bool heavy)
    {
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
            return;
        var idx = _maps.WorldToTile(gridUid, grid, world);
        var tr = _maps.GetTileRef(gridUid, grid, idx);
        if (_tiles[tr.Tile.TypeId] is not ContentTileDefinition def || def.IsSubFloor)
            return;

        string? next = def.ID switch
        {
            "FloorInfernoScorched" => "FloorInfernoCharred",
            "FloorInfernoCharred" => heavy ? "Plating" : null,
            _ => "FloorInfernoScorched",
        };
        if (next == null || !_tiles.TryGetDefinition(next, out var tileDef) || tileDef is not ContentTileDefinition nd)
            return;

        _tile.ReplaceTile(tr, nd);
    }
}
