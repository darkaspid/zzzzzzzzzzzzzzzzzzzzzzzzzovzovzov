using Content.Server.Atmos.EntitySystems;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Atmos;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Газ между этажами через открытые проёмы. Только Remove+Merge (моли и тепло сохраняются), поток идёт по давлению,
/// плюс «эффект тяги»: тёплый газ с нижнего этажа поднимается. Если на другой стороне вакуум — газ утекает.
/// Работа размазана по тикам (бюджет проёмов), дым/пена переносятся по компонентам Smoke/Foam.
/// </summary>
public sealed partial class ZAtmosSystem : EntitySystem
{
    [Dependency] AtmosphereSystem _atmos = default!;
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] IComponentFactory _factory = default!;
    [Dependency] IRobustRandom _random = default!;

    private readonly List<Type> _clouds = new();
    private readonly List<EntityUid> _list = new();
    private float _accum;
    private int _cursor;

    public override void Initialize()
    {
        foreach (var name in new[] { "Smoke", "Foam" })
            if (_factory.TryGetRegistration(name, out var reg)) _clouds.Add(reg.Type);
    }

    public override void Update(float frameTime)
    {
        _accum += frameTime;
        if (_accum < ZConfig.GasPeriod) return;
        var dt = _accum;
        _accum = 0f;

        _list.Clear();
        foreach (var o in _z.Openings) _list.Add(o);
        if (_list.Count == 0) return;

        var n = Math.Min(ZConfig.GasBudget, _list.Count);
        var stride = Math.Max(1f, _list.Count / (float) n); // реже обходим — сильнее шаг
        for (var i = 0; i < n; i++) Process(_list[(_cursor + i) % _list.Count], dt * stride);
        _cursor = (_cursor + n) % _list.Count;
    }

    private void Process(EntityUid o, float step)
    {
        if (!TryComp(o, out ZOpeningComponent? op) || !op.OpenAir) return;
        var xf = Transform(o);
        if (_z.OpeningGrid(o, op) is not { } up || _z.Below(up) is not { } low) return;

        var pos = _z.OpeningWorld(o, op);
        var lowPos = _z.Project(up, low, pos);
        var a = _atmos.GetTileMixture(up, null, _z.TileOf(up, pos), true);
        var b = _atmos.GetTileMixture(low, null, _z.TileOf(low, lowPos), true);
        if (a == null && b == null) return;

        var k = ZConfig.GasConductance * step;
        bool down;
        if (a != null && b != null)
        {
            var pa = a.Pressure;
            var pb = b.Pressure;
            down = pa > pb;
            var (hi, lo, ph, pl) = down ? (a, b, pa, pb) : (b, a, pb, pa);
            Move(hi, lo, Math.Clamp((ph - pl) / (ph + pl + 0.01f) * k, 0f, 0.45f));

            // эффект тяги: тёплый газ снизу уходит вверх
            if (b.Temperature > a.Temperature * 1.1f)
                Move(b, a, Math.Clamp((b.Temperature - a.Temperature) / (a.Temperature + 1f) * 0.1f * k, 0f, 0.15f));
        }
        else if (a != null) { a.RemoveRatio(Math.Clamp(k * 0.5f, 0f, 0.4f)); down = true; }   // внизу вакуум
        else { b!.RemoveRatio(Math.Clamp(k * 0.5f, 0f, 0.4f)); down = false; }                  // вакуум наверху

        if (_clouds.Count > 0 && _random.Prob(0.3f))
        {
            var (sg, sp, tg) = down ? (up, pos, low) : (low, lowPos, up);
            foreach (var e in _lookup.GetEntitiesInRange(xf.MapID, sp, 0.5f, LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Sundries))
            {
                if (Transform(e).ParentUid != sg || !IsCloud(e)) continue;
                _xform.SetCoordinates(e, _z.Mirror(sg, tg, _xform.GetWorldPosition(e)));
            }
        }
    }

    private bool IsCloud(EntityUid e)
    {
        foreach (var t in _clouds)
            if (EntityManager.HasComponent(e, t)) return true;
        return false;
    }

    private void Move(GasMixture from, GasMixture to, float ratio)
    {
        if (ratio <= 0f) return;
        _atmos.Merge(to, from.RemoveRatio(ratio));
    }
}