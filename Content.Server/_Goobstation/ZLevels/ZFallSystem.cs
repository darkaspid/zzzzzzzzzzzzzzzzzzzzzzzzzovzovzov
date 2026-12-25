using System.Numerics;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Buckle.Components;
using Content.Shared.Camera;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Ghost;
using Content.Shared.Gravity;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Stunnable;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ZLevels;

public sealed partial class ZFallSystem : EntitySystem
{
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] SharedGravitySystem _gravity = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] MovementModStatusSystem _moveMod = default!;

    private static readonly SoundSpecifier Thud = new SoundPathSpecifier("/Audio/Effects/bang.ogg");

    private readonly Dictionary<EntityUid, TimeSpan> _pending = new();
    private readonly List<EntityUid> _scan = new();
    private readonly List<EntityUid> _prune = new();
    private TimeSpan _next, _nextPrune;
    private int _cursor;

    public override void Initialize()
    {
        SubscribeLocalEvent<MobStateComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
    }

    // ВСЕ вызовы, зависящие от версии форка, собраны здесь — править в одном месте.
    private bool Weightless(EntityUid uid) => _gravity.IsWeightless(uid);

    private void Hurt(EntityUid uid, float amount)
        => _damage.TryChangeDamage(uid, new DamageSpecifier(_proto.Index<DamageTypePrototype>("Blunt"), FixedPoint2.New(amount)));

    private void Stagger(EntityUid uid, float seconds, float slowSeconds)
    {
        _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(seconds));
        if (slowSeconds > 0f)
            _moveMod.TryAddMovementSpeedModDuration(uid, MovementModStatusSystem.TaserSlowdown, TimeSpan.FromSeconds(slowSeconds), 0.55f, 0.55f);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        var fq = EntityQueryEnumerator<ZFallingComponent>();
        while (fq.MoveNext(out var fe, out var f))
            if (now - f.Start > ZConfig.FallFxTime + TimeSpan.FromSeconds(0.2)) RemCompDeferred<ZFallingComponent>(fe);

        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(0.1);

        // 1) мобы: O(1) по индексу проёмов
        var mq = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (mq.MoveNext(out var mob, out _, out var xf))
            Check(mob, xf, ZConfig.FallDelayMob, now);

        // 2) всё прочее динамическое: по кругу по открытым дырам, с лимитом на тик
        _scan.Clear();
        foreach (var o in _z.Openings) _scan.Add(o);
        if (_scan.Count > 0)
        {
            var n = Math.Min(12, _scan.Count);
            for (var i = 0; i < n; i++)
            {
                var o = _scan[(_cursor + i) % _scan.Count];
                if (!TryComp(o, out ZOpeningComponent? op) || !op.OpenAir) continue;
                var oxf = Transform(o);
                // Dynamic|Static|Sundries — падает всё физическое и «просто лежащее» (без сенсоров).
                // Радиус 0.8 покрывает весь тайл проёма (центр → угол ~0.71); реальный тайл проверяет Check().
                foreach (var e in _lookup.GetEntitiesInRange(oxf.MapID, _z.OpeningWorld(o, op), 0.8f, LookupFlags.Dynamic | LookupFlags.Static | LookupFlags.Sundries))
                    if (e != o && !HasComp<MobStateComponent>(e)) Check(e, Transform(e), ZConfig.FallDelayThing, now);
            }
            _cursor = (_cursor + n) % _scan.Count;
        }

        if (now > _nextPrune)
        {
            _nextPrune = now + TimeSpan.FromSeconds(2);
            _prune.Clear();
            foreach (var (e, t) in _pending)
                if (Deleted(e) || (now - t).TotalSeconds > 3) _prune.Add(e);
            foreach (var e in _prune) _pending.Remove(e);
        }
    }

    private bool Skip(EntityUid uid)
        => HasComp<ZNoFallComponent>(uid) || HasComp<GhostComponent>(uid) || HasComp<ProjectileComponent>(uid)
           || HasComp<ZOpeningComponent>(uid) || HasComp<ZOpeningViewComponent>(uid)
           || _container.IsEntityInContainer(uid) || Weightless(uid)
           || (TryComp(uid, out BuckleComponent? b) && b.Buckled);

    /// <summary>Диагностика: возвращает, почему сущность не падает (null = упадёт).</summary>
    public string? Explain(EntityUid uid)
    {
        var xf = Transform(uid);
        if (xf.GridUid is not { } grid) return "not on grid";
        if (_z.Below(grid) == null) return "no level below";
        if (Skip(uid)) return "skipped (ghost/container/weightless/buckled/nofall/projectile/opening)";
        var tile = _z.TileOf(grid, _xform.GetWorldPosition(xf));
        if (!_z.TryOpening(grid, tile, out var op)) return $"no opening at tile {tile} (openings={_z.Openings.Count})";
        if (!op.Comp.OpenAir) return "opening not open air";
        return null;
    }

    private void Check(EntityUid uid, TransformComponent xf, float delay, TimeSpan now)
    {
        // xf.Anchored намеренно НЕ проверяем — структуры тоже проваливаются.
        if (xf.GridUid is not { } grid || _z.Below(grid) == null || Skip(uid)
            || !_z.TryOpening(grid, _z.TileOf(grid, _xform.GetWorldPosition(xf)), out var op) || !op.Comp.OpenAir)
        {
            _pending.Remove(uid);
            return;
        }

        if (!_pending.TryGetValue(uid, out var since)) { _pending[uid] = now; return; }
        if ((now - since).TotalSeconds < delay) return;

        _pending.Remove(uid);
        Fall(uid, grid, xf);
    }

    private void Fall(EntityUid uid, EntityUid grid, TransformComponent xf)
    {
        var upper = xf.Coordinates;
        var world = _xform.GetWorldPosition(xf);
        var cur = grid;
        var levels = 0;

        // сквозь цепочку дыр, пока под нами снова проём
        while (levels < ZConfig.MaxFallLevels && _z.Below(cur) is { } b)
        {
            world = _z.Project(cur, b, world);
            cur = b;
            levels++;
            if (!(_z.TryOpening(cur, _z.TileOf(cur, world), out var o) && o.Comp.OpenAir)) break;
        }
        if (levels == 0) return;

        var wasAnchored = xf.Anchored;
        var lower = new EntityCoordinates(cur, _z.LocalOf(cur, world));
        _xform.SetCoordinates(uid, lower);
        if (wasAnchored) _xform.Unanchor(uid); // отцепляем — иначе повиснет anchored в воздухе
        Land(uid, levels, upper, lower);
    }

    private void Land(EntityUid uid, int levels, EntityCoordinates upper, EntityCoordinates lower)
    {
        var mob = HasComp<MobStateComponent>(uid);
        var dmg = ZConfig.FallDamagePerLevel * levels * _random.NextFloat(0.8f, 1.25f) * (mob ? 1f : 0.4f);

        var f = EnsureComp<ZFallingComponent>(uid);
        f.Start = _timing.CurTime;
        f.Levels = levels;
        Dirty(uid, f);

//         _audio.PlayPvs(Thud, upper, AudioParams.Default.WithVolume(-9f));   // глухо наверху
//         _audio.PlayPvs(Thud, lower, AudioParams.Default.WithVolume(levels > 1 ? 3f : 0f));

        if (mob)
        {
            Hurt(uid, dmg);
            Stagger(uid, 1.5f + levels, 5f * levels);
            _recoil.KickCamera(uid, _random.NextAngle().ToVec() * 0.4f * levels);
            _popup.PopupEntity(Loc.GetString("zlevel-fall-legs"), uid, uid, PopupType.MediumCaution);

            // «упал на голову» тем, кто стоял внизу
            foreach (var other in _lookup.GetEntitiesInRange<MobStateComponent>(lower, 0.8f))
            {
                if (other.Owner == uid) continue;
                Hurt(other.Owner, ZConfig.CrushDamage * levels);
                Stagger(other.Owner, 1.5f, 0f);
                _popup.PopupEntity(Loc.GetString("zlevel-fall-crush", ("name", uid)), other, other, PopupType.LargeCaution);
            }
        }
        else if (TryComp(uid, out ZFragileComponent? frag) && _random.Prob(Math.Min(1f, frag.BreakChance * levels)))
        {
            _audio.PlayPvs(frag.Sound, lower);
            if (frag.SpawnOnBreak is { } spawn) Spawn(spawn, lower);
            QueueDel(uid);
            return;
        }

        var ev = new ZLandedEvent(levels, dmg);
        RaiseLocalEvent(uid, ref ev);
    }

    // Полёт в невесомости (джетпак и т.п.) через проёмы
    private void OnVerbs(EntityUid uid, MobStateComponent comp, GetVerbsEvent<AlternativeVerb> args)
    {
        if (args.User != uid || !args.CanInteract || !Weightless(uid)) return;
        var xf = Transform(uid);
        if (xf.GridUid is not { } g) return;
        var pos = _xform.GetWorldPosition(xf);

        if (_z.Below(g) is { } b && _z.TryOpening(g, _z.TileOf(g, pos), out var down) && down.Comp.OpenAir)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("zlevel-fly-down"),
                Priority = 5,
                Act = () => _xform.SetCoordinates(uid, _z.Mirror(g, b, pos)),
            });

        if (_z.Above(g) is { } a && _z.TryOpening(a, _z.TileOf(a, _z.Project(g, a, pos)), out var up) && up.Comp.OpenAir)
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("zlevel-fly-up"),
                Priority = 4,
                Act = () => _xform.SetCoordinates(uid, _z.Mirror(g, a, pos)),
            });
    }
}
