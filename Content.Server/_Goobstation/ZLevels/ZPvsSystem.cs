using System.Linq;
using Content.Shared._Goobstation.ZLevels;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// PVS нижнего этажа БЕЗ AddSessionOverride: игроку на этаже со стеком создаётся невидимый «якорь»
/// на нижнем этаже под ним и подписывается как дополнительная точка обзора (ViewSubscriber).
/// Движок сам отсекает/отдаёт чанки и сущности нижнего этажа. Ни одного пространственного запроса на тик.
/// Якорь ставится ВСЕГДА, когда под игроком есть нижний этаж — без привязки к проёмам,
/// чтобы PVS не затирал сущности/проёмы нижнего этажа вне радиуса обзора.
/// </summary>
public sealed partial class ZPvsSystem : EntitySystem
{
    [Dependency] ISharedPlayerManager _players = default!;
    [Dependency] ViewSubscriberSystem _view = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] ZLevelSystem _z = default!;

    private readonly Dictionary<ICommonSession, (EntityUid Anchor, TimeSpan? IdleSince)> _anchors = new();
    private TimeSpan _next;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(0.2);

        foreach (var session in _players.Sessions)
        {
            if (session.AttachedEntity is { } ent && TryNeed(ent, out var coords)) Ensure(session, coords);
            else Idle(session, now);
        }

        foreach (var s in _anchors.Keys.ToArray())
            if (s.Status == SessionStatus.Disconnected) Drop(s);
    }

    private bool TryNeed(EntityUid ent, out EntityCoordinates coords)
    {
        coords = default;
        var xf = Transform(ent);
        if (xf.GridUid is not { } grid || _z.Below(grid) is not { } below) return false;
        coords = _z.Mirror(grid, below, _xform.GetWorldPosition(xf));
        return true;
    }

    private void Ensure(ICommonSession s, EntityCoordinates coords)
    {
        if (_anchors.TryGetValue(s, out var a) && !Deleted(a.Anchor))
        {
            var target = _xform.ToMapCoordinates(coords).Position;
            if ((_xform.GetWorldPosition(a.Anchor) - target).LengthSquared() > 0.25f
                || Transform(a.Anchor).GridUid != coords.EntityId)
                _xform.SetCoordinates(a.Anchor, coords);
            _anchors[s] = (a.Anchor, null);
            return;
        }

        var anchor = Spawn("ZPvsAnchor", coords);
        _view.AddViewSubscriber(anchor, s);
        _anchors[s] = (anchor, null);
    }

    private void Idle(ICommonSession s, TimeSpan now)
    {
        if (!_anchors.TryGetValue(s, out var a)) return;
        var since = a.IdleSince ?? now;
        _anchors[s] = (a.Anchor, since);
        if ((now - since).TotalSeconds > ZConfig.PvsAnchorGrace) Drop(s);
    }

    private void Drop(ICommonSession s)
    {
        if (!_anchors.Remove(s, out var a) || Deleted(a.Anchor)) return;
        _view.RemoveViewSubscriber(a.Anchor, s);
        QueueDel(a.Anchor);
    }
}
