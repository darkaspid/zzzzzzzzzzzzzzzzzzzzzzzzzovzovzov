// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>Абсолютная тишина в вакууме + API туман/глухота.</summary>
public sealed partial class SpaceStatusSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    private float _acc;

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 1f)
            return;
        _acc = 0f;

        var query = EntityQueryEnumerator<SpaceStatusComponent>();
        while (query.MoveNext(out var uid, out var status))
        {
            var vacuum = _zone.IsInVacuum(uid);
            if (vacuum == status.Silenced)
                continue;
            status.Silenced = vacuum;
            Dirty(uid, status);
        }
    }

    public void ApplyFog(EntityUid uid, float seconds)
    {
        if (!TryComp<SpaceStatusComponent>(uid, out var status))
            return;
        var until = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        if (until <= status.FogUntil)
            return;
        status.FogUntil = until;
        Dirty(uid, status);
    }

    public void ApplyDeafness(EntityUid uid, float seconds)
    {
        if (!TryComp<SpaceStatusComponent>(uid, out var status))
            return;
        var until = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        if (until <= status.DeafUntil)
            return;
        if (status.DeafUntil < _timing.CurTime)
            _popup.PopupEntity("Хлопок рвёт барабанные перепонки. В ушах стоит звон.", uid, uid, PopupType.LargeCaution);
        status.DeafUntil = until;
        Dirty(uid, status);
    }
}
