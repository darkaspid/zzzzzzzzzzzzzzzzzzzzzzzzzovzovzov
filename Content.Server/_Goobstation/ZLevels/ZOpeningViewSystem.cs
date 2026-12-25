using System.Linq;
using Content.Shared._Goobstation.ZLevels;
using Robust.Server.GameStates;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Сами маркеры проёмов (ZHole/ZGlassFloor/...) — ghost-only (Visibility layer 2),
/// поэтому обычные игроки их не получают. Чтобы вид вниз работал у всех,
/// на каждый проём спавнится невидимый сетевой «слепок» ZOpeningView с теми же координатами.
/// Внимание: подписываться на ZOpeningComponent события нельзя — ZLevelSystem уже
/// подписан (Duplicate Subscriptions), поэтому дифф делаем по _z.Openings в Update.
/// </summary>
public sealed partial class ZOpeningViewSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] PvsOverrideSystem _pvs = default!;

    private readonly Dictionary<EntityUid, EntityUid> _views = new();
    private readonly List<EntityUid> _prune = new();
    private TimeSpan _nextSync;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextSync) return;
        _nextSync = now + TimeSpan.FromSeconds(0.5);

        // 1) спавним слепки для новых проёмов
        foreach (var opening in _z.Openings)
        {
            if (_views.ContainsKey(opening) || Deleted(opening))
                continue;
            if (!TryComp(opening, out ZOpeningComponent? op))
                continue;
            var view = SpawnAttachedTo("ZOpeningView", Transform(opening).Coordinates);
            // слепки не должны отсекаться PVS — вид вниз работает для всех проёмов на экране
            _pvs.AddGlobalOverride(view);
            Sync(view, op);
            _views[opening] = view;
        }

        // 2) чистим удалённые/битые и синкаем поля (стекло может разбиться, Enabled сняться)
        foreach (var (opening, view) in _views)
        {
            if (Deleted(opening) || Deleted(view) || !_z.Openings.Contains(opening))
            {
                _prune.Add(opening);
                if (!Deleted(view)) QueueDel(view);
                continue;
            }
            if (TryComp(opening, out ZOpeningComponent? op))
                Sync(view, op);
        }
        foreach (var u in _prune) _views.Remove(u);
        _prune.Clear();
    }

    private void Sync(EntityUid view, ZOpeningComponent op)
    {
        var vc = EnsureComp<ZOpeningViewComponent>(view);
        if (vc.Kind == op.Kind && vc.Enabled == op.Enabled && vc.Broken == op.Broken)
            return;
        vc.Kind = op.Kind;
        vc.Enabled = op.Enabled;
        vc.Broken = op.Broken;
        Dirty(view, vc);
    }
}
