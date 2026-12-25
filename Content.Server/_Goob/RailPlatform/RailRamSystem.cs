using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Goobstation.Maths.FixedPoint;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goob.RailPlatform;

/// <summary>
/// Таран: носовая часть движущейся платформы давит всё твёрдое и повреждаемое на пути (мобы, мебель, стены, шлюзы).
/// Урон = ушиб + структурный, растёт с её скоростью. Тяжёлые объекты притормаживают платформу и трясут камеру.
/// </summary>
public sealed partial class GoobRailRamSystem : EntitySystem
{
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] GoobRailPlatformSystem _platform = default!;
    [Dependency] IRobustRandom _random = default!;

    private static readonly SoundPathSpecifier[] SndCrashes =
    {
        new("/Audio/_Goob/RailPlatform/taran1.wav"),
        new("/Audio/_Goob/RailPlatform/taran2.wav"),
        new("/Audio/_Goob/RailPlatform/taran3.wav"),
    };
    private const float Cooldown = 0.25f;

    private readonly Dictionary<EntityUid, TimeSpan> _hit = new();
    private readonly HashSet<EntityUid> _nearby = new();
    private TimeSpan _nextFx;

    public override void Update(float frameTime)
    {
        var q = EntityQueryEnumerator<GoobRailPlatformComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var plat, out var xform))
        {
            if (MathF.Abs(plat.Speed) < plat.RamMinSpeed || plat.Heading == Vector2.Zero)
                continue;

            Ram(uid, plat, xform);
        }

        if (_hit.Count > 512)
        {
            var now = _timing.CurTime;
            var dead = new List<EntityUid>();
            foreach (var (e, t) in _hit)
            {
                if (t < now || TerminatingOrDeleted(e))
                    dead.Add(e);
            }

            foreach (var e in dead)
                _hit.Remove(e);
        }
    }

    private void Ram(EntityUid platUid, GoobRailPlatformComponent plat, TransformComponent pxform)
    {
        var speed = MathF.Abs(plat.Speed);
        var inv = _xform.GetInvWorldMatrix(platUid);
        var world = _xform.GetWorldMatrix(platUid);
        // платформа повёрнута как рельсовый грид, поэтому курс в её локальных осях совпадает с Heading
        var dir = plat.Speed >= 0f ? plat.Heading : -plat.Heading;

        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var c in new[] { new Vector2(-0.3f, -0.3f), new Vector2(27.3f, -0.3f), new Vector2(27.3f, 9.3f), new Vector2(-0.3f, 9.3f) })
        {
            var w = Vector2.Transform(c, world);
            min = Vector2.Min(min, w);
            max = Vector2.Max(max, w);
        }

        // в полёте захватываем путь за несколько тиков, чтобы не пролетать сквозь цели
        var fly = plat.Derailed;
        if (fly)
        {
            var sweep = plat.Vel * 0.06f;
            if (sweep.Length() > 150f)
                sweep = Vector2.Normalize(sweep) * 150f;
            min = Vector2.Min(min, min + sweep);
            max = Vector2.Max(max, max + sweep);
        }

        _nearby.Clear();
        _lookup.GetEntitiesIntersecting(pxform.MapID, new Box2(min, max), _nearby, LookupFlags.Dynamic | LookupFlags.Static);

        var now = _timing.CurTime;
        var struck = false;
        var hullWear = 0f;
        foreach (var e in _nearby)
        {
            if (e == platUid || !TryComp<TransformComponent>(e, out var xf) || xf.GridUid == platUid)
                continue;
            if (HasComp<MapGridComponent>(e) || HasComp<GoobRailComponent>(e) || HasComp<Content.Shared.Ghost.GhostComponent>(e))
                continue;
            // не вещи в контейнерах/руках
            if (xf.ParentUid != xf.GridUid && xf.ParentUid != xf.MapUid)
                continue;
            // только твёрдое и повреждаемое: кабели, трубы, мелкие предметы под колёсами не трогаем
            if (!TryComp<PhysicsComponent>(e, out var phys) || !phys.Hard || !phys.CanCollide)
                continue;
            if (!HasComp<DamageableComponent>(e))
                continue;

            var local = Vector2.Transform(_xform.GetWorldPosition(xf), inv);
            if (!fly && (local.X < -0.3f || local.X > 27.3f || local.Y < -0.3f || local.Y > 9.3f))
                continue;
            // бьём только по передней части платформы, то, что осталось позади, не трогаем
            if (!fly && Vector2.Dot(local - plat.Center, dir) < 2f)
                continue;

            if (_hit.TryGetValue(e, out var next) && now < next)
                continue;
            _hit[e] = now + TimeSpan.FromSeconds(Cooldown);

            var at = xf.Coordinates;
            var dmg = new DamageSpecifier();
            var ramK = speed * plat.LoadFactor;
            dmg.DamageDict["Blunt"] = FixedPoint2.New(fly ? plat.RamBlunt : plat.RamBluntPerSpeed * ramK);
            dmg.DamageDict["Structural"] = FixedPoint2.New(fly ? plat.RamStructural : plat.RamStructPerSpeed * ramK);
            _damageable.TryChangeDamage(e, dmg, true, origin: platUid);

            struck = true;
            hullWear += fly ? 2f : 0.05f * speed;

            if (now >= _nextFx)
            {
                _nextFx = now + TimeSpan.FromSeconds(0.2);
                _audio.PlayPvs(_random.Pick(SndCrashes), at);
                if (_proto.HasIndex<EntityPrototype>("EffectSparks"))
                    Spawn("EffectSparks", at);
            }
        }

        if (struck)
        {
            plat.Hull = MathF.Max(0f, plat.Hull - MathF.Min(hullWear, 5f));
            _platform.Shake(platUid, 0.1f + 0.03f * speed);
        }
    }
}