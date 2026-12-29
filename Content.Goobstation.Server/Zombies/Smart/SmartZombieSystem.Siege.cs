// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage.Components;
using Content.Shared.Doors.Components;
using Robust.Shared.Map;

namespace Content.Goobstation.Server.Zombies.Smart;

/// <summary>
/// Осада: добыча где-то там, но по прямой не достать. Ищем слабое место в укрытии,
/// а когда след обрывается, караулим у ближайшей двери.
/// </summary>
public sealed partial class SmartZombieSystem
{
    private const float SiegeRadius = 6f;
    private static readonly TimeSpan BreachPatience = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Лучший вход к точке: окно, решётка или дверь, из-за которой эту точку "видно",
    /// то есть она граничит с тем же помещением.
    /// </summary>
    private bool TrySiege(Entity<SmartZombieComponent> ent, MapCoordinates goal, TimeSpan now)
    {
        var comp = ent.Comp;
        if (comp.NextSiege > now)
            return false;

        comp.NextSiege = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 2.5f));

        var self = _transform.GetMapCoordinates(ent);
        if (self.MapId != goal.MapId || Distance(self, goal) > _visionRange * 1.5f)
            return false;

        // В открытой комнате без преград между нами ломать нечего.
        if (_examine.InRangeUnOccluded(self, goal, _visionRange * 1.5f, null) && Raycast(comp, ent, goal) == null)
            return false;

        // Нечётные ищут вход подальше от давки: получается заход с разных сторон.
        var flanker = ent.Owner.Id % 2 == 1;

        EntityUid? best = null;
        var bestScore = float.MaxValue;

        foreach (var uid in _lookup.GetEntitiesInRange(goal, SiegeRadius))
        {
            if (!IsBreakable(comp, uid))
                continue;

            var point = _transform.GetMapCoordinates(uid);
            if (!_examine.InRangeUnOccluded(point, goal, SiegeRadius + 1f, null))
                continue;

            var score = Distance(self, point) + Distance(point, goal) * 1.5f;

            // Начатое добиваем: трещины видно.
            if (TryComp<DamageableComponent>(uid, out var damageable))
                score -= Math.Min(damageable.TotalDamage.Float() * 0.08f, 6f);

            // Двери крепче стекла.
            if (HasComp<DoorComponent>(uid))
                score += 3f;

            var claims = _barrierClaims.GetValueOrDefault(uid);
            if (claims >= BarrierCrowd)
                score += flanker ? 10f : 4f;
            else
                score -= claims * 1.5f;

            if (score >= bestScore)
                continue;

            best = uid;
            bestScore = score;
        }

        if (best is not { } entry)
            return false;

        Breach(ent, entry);
        return true;
    }

    /// <summary>Держимся выбранной преграды, пока она цела и удары до неё доходят.</summary>
    private bool KeepBreaching(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        if (comp.State != ZombieState.Breach
            || comp.Barrier is not { } barrier
            || TerminatingOrDeleted(barrier)
            || !IsBreakable(comp, barrier))
            return false;

        if (now > comp.BreachUntil)
        {
            // Не дотянуться: временно забываем про неё и пробуем другое.
            comp.Avoid[barrier] = now + TimeSpan.FromSeconds(20);
            comp.Barrier = null;
            return false;
        }

        Breach(ent, barrier);
        return true;
    }

    /// <summary>След потерян: часть орды встаёт в засаду у двери рядом с последним местом.</summary>
    private void PlanAmbush(Entity<SmartZombieComponent> ent, MapCoordinates lost, TimeSpan now)
    {
        if (ent.Owner.Id % 3 != 0)
            return;

        var bestDistance = float.MaxValue;
        foreach (var uid in _lookup.GetEntitiesInRange(lost, SiegeRadius))
        {
            if (!HasComp<DoorComponent>(uid))
                continue;

            var point = _transform.GetMapCoordinates(uid);
            var distance = Distance(lost, point);
            if (distance >= bestDistance)
                continue;

            bestDistance = distance;
            ent.Comp.AmbushPoint = point;
        }

        if (ent.Comp.AmbushPoint != null)
            ent.Comp.AmbushUntil = now + TimeSpan.FromSeconds(_random.NextFloat(25f, 45f));
    }

    private bool Ambush(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        if (ent.Comp.AmbushPoint is not { } point || ent.Comp.AmbushUntil < now)
        {
            ent.Comp.AmbushPoint = null;
            return false;
        }

        ent.Comp.State = ZombieState.Search;

        if (Distance(_transform.GetMapCoordinates(ent), point) > 1.4f)
            MoveTo(ent, point, 1.2f);
        else
            Stop(ent); // Молчим и ждём, пока откроют.

        return true;
    }
}
