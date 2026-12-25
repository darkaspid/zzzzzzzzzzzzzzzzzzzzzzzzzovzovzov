using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client._Goob.RailPlatform;

/// <summary>
/// Платформа — отдельный грид над рельсовым: Clyde рисует тайлы всех сеток одним проходом
/// раньше всех сущностей, поэтому рельсы и прочие объекты под палубой видны сквозь пол.
/// Разнести это порядком отрисовки нельзя — скрываем спрайты сущностей, чья позиция
/// попадает на занятый тайл платформы. Сущности самого платформенного грида не трогаем.
/// </summary>
public sealed partial class GoobRailOcclusionSystem : EntitySystem
{
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SpriteSystem _sprite = default!;
    [Dependency] IGameTiming _timing = default!;

    // локальные границы платформы: тайлы занимают [0,27]x[0,9]
    private static readonly Vector2[] LocalCorners =
    {
        new(0f, 0f), new(27f, 0f), new(0f, 9f), new(27f, 9f),
    };

    private readonly HashSet<EntityUid> _hidden = new();
    private readonly HashSet<EntityUid> _covered = new();
    private TimeSpan _next;

    public override void FrameUpdate(float frameTime)
    {
        if (_timing.CurTime < _next)
            return;

        _next = _timing.CurTime + TimeSpan.FromMilliseconds(100);
        UpdateOcclusion();
    }

    private void UpdateOcclusion()
    {
        _covered.Clear();

        var query = EntityQueryEnumerator<GoobRailPlatformComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapID == MapId.Nullspace || !TryComp<MapGridComponent>(uid, out var grid))
                continue;

            var world = _xform.GetWorldMatrix(uid);
            var inv = _xform.GetInvWorldMatrix(uid);
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var c in LocalCorners)
            {
                var w = Vector2.Transform(c, world);
                min = Vector2.Min(min, w);
                max = Vector2.Max(max, w);
            }

            var candidates = _lookup.GetEntitiesIntersecting(xform.MapID, new Box2(min, max));
            foreach (var e in candidates)
            {
                if (e == uid)
                    continue;

                var et = Transform(e);
                if (et.GridUid == uid)
                    continue;

                if (!TryComp<SpriteComponent>(e, out var sprite) || !sprite.Visible)
                    continue;

                var local = Vector2.Transform(_xform.GetWorldPosition(e), inv);
                var tile = new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));
                if (_map.TryGetTile(grid, tile, out var t) && !t.IsEmpty)
                    _covered.Add(e);
            }
        }

        foreach (var e in _covered)
        {
            if (TryComp<SpriteComponent>(e, out var sprite) && sprite.Visible)
            {
                _sprite.SetVisible((e, sprite), false);
                _hidden.Add(e);
            }
        }

        _hidden.RemoveWhere(e =>
        {
            if (_covered.Contains(e) && Exists(e))
                return false;

            if (Exists(e) && TryComp<SpriteComponent>(e, out var sprite))
                _sprite.SetVisible((e, sprite), true);

            return true;
        });
    }
}
