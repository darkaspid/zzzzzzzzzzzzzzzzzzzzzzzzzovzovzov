// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Server.Power.Components;
using Content.Shared.Power.Components;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>Без воздуха нет конвекции: работающие машины в вакууме перегреваются и горят через 2–3 минуты.</summary>
public sealed partial class VacuumOverheatSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private IRobustRandom _random = default!;

    /// <summary>Минимальная нагрузка (Вт), чтобы считаться "машиной" (лампы и прочее не греются).</summary>
    public const float MinLoadWatts = 150f;

    private float _acc;

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 3f)
            return;
        var dt = _acc;
        _acc = 0f;

        var query = EntityQueryEnumerator<ApcPowerReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var power, out var xform))
        {
            var hot = power.Powered && power.Load >= MinLoadWatts && xform.Anchored && _zone.IsInVacuum(uid);

            if (!hot)
            {
                if (TryComp<VacuumHeatComponent>(uid, out var cooling))
                {
                    cooling.Heat -= 2f * dt;
                    if (cooling.Heat <= 0f)
                        RemCompDeferred<VacuumHeatComponent>(uid);
                }
                continue;
            }

            var heat = EnsureComp<VacuumHeatComponent>(uid);
            if (heat.BurnAt <= 0f)
                heat.BurnAt = _random.NextFloat(120f, 180f);
            heat.Heat += dt;
            if (heat.Heat < heat.BurnAt)
                continue;

            power.PowerDisabled = true;
            _zone.Hurt(uid, "Heat", 300f);
            RemCompDeferred<VacuumHeatComponent>(uid);
        }
    }
}
