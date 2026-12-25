using Content.Server.NodeContainer;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Atmos;
using Content.Shared.NodeContainer;
using Content.Shared.Power.Components;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Вертикальные трубы выравнивают давление реальных PipeNode (сохраняя моли/тепло).
/// Кабельные связки: пара SMES-буферов. Каждая сторона — настоящая нагрузка/источник в своей сети,
/// энергия между буферами переливается по разнице заряда (КПД из компонента).
/// </summary>
public sealed partial class ZLinkSystem : EntitySystem
{
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] AtmosphereSystem _atmos = default!;
    [Dependency] BatterySystem _battery = default!;
    [Dependency] IGameTiming _timing = default!;

    private TimeSpan _next;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(0.5);

        var pq = EntityQueryEnumerator<ZVerticalPipeComponent, TransformComponent>();
        while (pq.MoveNext(out var uid, out var pipe, out var xf))
        {
            if (pipe.Direction != ZDirection.Up || !Partner<ZVerticalPipeComponent>(uid, xf, ZDirection.Up, out var other)) continue;
            Equalize(uid, other.Owner, pipe.Conductance);
        }

        var cq = EntityQueryEnumerator<ZCableLinkComponent, TransformComponent>();
        while (cq.MoveNext(out var uid, out var link, out var xf))
        {
            if (link.Direction != ZDirection.Up || !Partner<ZCableLinkComponent>(uid, xf, ZDirection.Up, out var other)) continue;
            Balance(uid, other.Owner, link);
        }
    }

    private bool Partner<T>(EntityUid uid, TransformComponent xf, ZDirection dir, out Entity<T> partner) where T : IComponent
    {
        partner = default;
        if (xf.GridUid is not { } g) return false;
        var to = dir == ZDirection.Up ? _z.Above(g) : _z.Below(g);
        if (to == null) return false;
        var p = _z.Project(g, to.Value, _xform.GetWorldPosition(xf));
        foreach (var e in _lookup.GetEntitiesInRange<T>(new MapCoordinates(p, xf.MapID), 0.35f))
        {
            if (e.Owner == uid) continue;
            partner = e;
            return true;
        }
        return false;
    }

    private GasMixture? PipeAir(EntityUid uid)
    {
        if (!TryComp(uid, out NodeContainerComponent? nc)) return null;
        foreach (var n in nc.Nodes.Values)
            if (n is PipeNode pn) return pn.Air;
        return null;
    }

    private void Equalize(EntityUid x, EntityUid y, float conductance)
    {
        if (PipeAir(x) is not { } a || PipeAir(y) is not { } b) return;
        var (hi, lo) = a.Pressure > b.Pressure ? (a, b) : (b, a);
        if (hi.Pressure - lo.Pressure < 0.5f || hi.Pressure <= 0f) return;
        var r = (hi.Pressure - lo.Pressure) / hi.Pressure * (lo.Volume / (hi.Volume + lo.Volume)) * conductance;
        _atmos.Merge(lo, hi.RemoveRatio(Math.Clamp(r, 0f, 0.5f)));
    }

    private void Balance(EntityUid x, EntityUid y, ZCableLinkComponent link)
    {
        if (!TryComp(x, out BatteryComponent? bx) || !TryComp(y, out BatteryComponent? by) || bx.MaxCharge <= 0f || by.MaxCharge <= 0f) return;
        var fx = _battery.GetCharge(x) / bx.MaxCharge;
        var fy = _battery.GetCharge(y) / by.MaxCharge;
        var diff = fx - fy;
        if (Math.Abs(diff) < 0.01f) return;

        var (src, dst, bs, bd) = diff > 0 ? (x, y, bx, by) : (y, x, by, bx);
        var want = Math.Abs(diff) * bs.MaxCharge * bd.MaxCharge / (bs.MaxCharge + bd.MaxCharge);
        var amount = Math.Min(want, link.MaxTransfer * 0.5f);
        amount = Math.Min(amount, _battery.GetCharge(src));
        _battery.SetCharge(src, _battery.GetCharge(src) - amount);
        _battery.SetCharge(dst, _battery.GetCharge(dst) + amount * link.Efficiency);
    }
}
