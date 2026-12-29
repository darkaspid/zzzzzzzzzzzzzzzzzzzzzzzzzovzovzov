// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Mobs.Components;
using Content.Shared.Storage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem
{
    private static readonly TimeSpan MemoryLifetime = TimeSpan.FromSeconds(45);

    private readonly HashSet<EntityUid> _visible = new();
    private readonly List<EntityUid> _forget = new();

    private bool IsPrey(EntityUid uid)
    {
        return !TerminatingOrDeleted(uid)
               && HasComp<MobStateComponent>(uid)
               && !HasComp<ZombieComponent>(uid)
               && !_mobState.IsDead(uid);
    }

    private void Remember(SmartZombieComponent comp, EntityUid prey, TimeSpan now)
    {
        var velocity = TryComp<PhysicsComponent>(prey, out var body) ? body.LinearVelocity : Vector2.Zero;

        comp.Memory[prey] = new PreyMemory
        {
            Position = _transform.GetMapCoordinates(prey),
            Velocity = velocity,
            SeenAt = now,
            Firsthand = true,
        };
    }

    private void Perceive(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        _visible.Clear();

        foreach (var other in _faction.GetNearbyHostiles(ent.Owner, _visionRange))
        {
            if (!IsPrey(other) || !CanSee(ent, other))
                continue;

            _visible.Add(other);
            Remember(ent.Comp, other, now);
        }

        _forget.Clear();
        foreach (var (prey, memory) in ent.Comp.Memory)
        {
            if (!IsPrey(prey) || now - memory.SeenAt > MemoryLifetime)
                _forget.Add(prey);
        }

        foreach (var prey in _forget)
            ent.Comp.Memory.Remove(prey);

        CheckHiding(ent, now);
    }

    /// <summary>Жертва юркнула в шкаф на глазах: запоминаем, в какой.</summary>
    private void CheckHiding(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        _forget.Clear();
        _forget.AddRange(ent.Comp.Memory.Keys);

        foreach (var prey in _forget)
        {
            var memory = ent.Comp.Memory[prey];
            if (memory.HidingIn != null
                || !memory.Firsthand
                || !_container.TryGetContainingContainer((prey, null, null), out var container)
                || !HasComp<EntityStorageComponent>(container.Owner))
                continue;

            // Свежее воспоминание: видел, как залез. Вплотную: учуял дыхание.
            var witnessed = now - memory.SeenAt < TimeSpan.FromSeconds(1.5);
            var sniffed = Distance(_transform.GetMapCoordinates(ent), _transform.GetMapCoordinates(container.Owner)) < 1.8f
                          && _random.Prob(0.35f);

            if (!(witnessed || sniffed) || !_examine.InRangeUnOccluded(ent.Owner, container.Owner, _visionRange))
                continue;

            memory.HidingIn = container.Owner;
            memory.Position = _transform.GetMapCoordinates(container.Owner);
            memory.Velocity = Vector2.Zero;
            memory.SeenAt = now;
            ent.Comp.Memory[prey] = memory;
        }
    }

    /// <summary>Оценка полезности: выбираем не ближайшего, а самого выгодного.</summary>
    private EntityUid? PickTarget(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var origin = _transform.GetMapCoordinates(ent);

        var standingNearby = false;
        foreach (var prey in _visible)
        {
            if (!_mobState.IsIncapacitated(prey) && Distance(origin, _transform.GetMapCoordinates(prey)) < 6f)
                standingNearby = true;
        }

        EntityUid? best = null;
        var bestScore = float.MinValue;

        foreach (var (prey, memory) in ent.Comp.Memory)
        {
            var distance = Distance(origin, memory.Position);
            if (distance == float.MaxValue)
                continue;

            var visible = _visible.Contains(prey);
            var score = 100f - distance * 4f - (float) (now - memory.SeenAt).TotalSeconds * 2f;

            if (visible)
                score += 40f;

            // Гистерезис, чтобы не метаться между двумя целями.
            if (ent.Comp.Target == prey)
                score += 20f;

            if (_mobState.IsIncapacitated(prey))
                score += standingNearby ? -60f : 15f; // Сначала угрозы, потом догрызть лежачих.
            else if (IsArmed(prey))
                score -= 6f;

            // Если жертву уже облепили, выгоднее взять другую.
            score -= Math.Max(0, _targetClaims.GetValueOrDefault(prey) - 4) * 8f;

            if (score <= bestScore)
                continue;

            best = prey;
            bestScore = score;
        }

        return best;
    }

    private bool IsArmed(EntityUid prey)
    {
        foreach (var held in _hands.EnumerateHeld(prey))
        {
            if (HasComp<GunComponent>(held))
                return true;
        }

        return false;
    }

    /// <summary>Где жертва скорее всего сейчас, по последней позиции и скорости.</summary>
    private MapCoordinates Predict(PreyMemory memory, TimeSpan now)
    {
        var elapsed = Math.Min((float) (now - memory.SeenAt).TotalSeconds, 1.5f);
        return new MapCoordinates(memory.Position.Position + memory.Velocity * elapsed, memory.Position.MapId);
    }
}
