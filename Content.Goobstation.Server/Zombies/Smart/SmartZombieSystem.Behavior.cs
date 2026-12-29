// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Buckle.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Map;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem
{
    private const float IdleSpeed = 0.7f;
    private const float InvestigateSpeed = 0.85f;

    private void Think(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;

        if (BreakFree(ent))
            return;

        Perceive(ent, now);

        var previous = comp.Target;
        comp.Target = PickTarget(ent, now);

        // Свежий громкий звук важнее протухшего следа: не гоняемся за тенью.
        if (comp.Target is { } stale
            && !_visible.Contains(stale)
            && comp.Heard is { } fresh
            && fresh.Strength > 0.25f
            && comp.Memory.TryGetValue(stale, out var old)
            && fresh.HeardAt - old.SeenAt > TimeSpan.FromSeconds(4))
        {
            comp.Target = null;
        }

        if (comp.Target != null)
            comp.AmbushPoint = null;

        if (comp.Target is { } target && comp.Memory.TryGetValue(target, out var memory))
        {
            // Первый контакт: короткое замирание и вой, зовущий остальных.
            if (previous == null && _visible.Contains(target))
            {
                comp.ReactUntil = now + TimeSpan.FromSeconds(_random.NextFloat(0.15f, 0.4f));
                Call(ent, memory.Position, 0, now);
            }

            if (comp.ReactUntil > now)
            {
                Stop(ent);
                return;
            }

            Hunt(ent, target, memory, now);
        }
        else
        {
            var freshSound = comp.Heard is { } heard && now - heard.HeardAt < TimeSpan.FromSeconds(2);

            // Начатый пролом не бросаем из-за того, что на секунду стало тихо.
            if (freshSound || !KeepBreaching(ent, now))
            {
                comp.Barrier = null;

                if (comp.Heard is { } sound && now - sound.HeardAt < MemoryLifetime)
                    Investigate(ent, sound, now);
                else if (comp.SearchPoints.Count > 0)
                    Search(ent, now);
                else if (!Ambush(ent, now))
                    Wander(ent, now);
            }
        }

        var frenzy = comp.FrenzyUntil > now || comp.HordeSize >= 6 && comp.Target != null;
        SetSpeed(ent, comp.State switch
        {
            ZombieState.Idle => IdleSpeed,
            ZombieState.Investigate or ZombieState.Search => InvestigateSpeed,
            _ => frenzy ? _frenzySpeed : 1f,
        });
    }

    /// <summary>Заперли, пристегнули или тащат: сначала вырываемся.</summary>
    private bool BreakFree(Entity<SmartZombieComponent> ent)
    {
        if (_container.TryGetContainingContainer((ent.Owner, null, null), out var container))
        {
            Stop(ent);
            ent.Comp.State = ZombieState.Breach;
            ent.Comp.Barrier = container.Owner; // Долбим шкаф изнутри.
            return true;
        }

        if (TryComp<BuckleComponent>(ent, out var buckle) && buckle.Buckled)
            _buckle.TryUnbuckle(ent.Owner, ent.Owner, false);

        if (TryComp<PullableComponent>(ent, out var pullable) && pullable.BeingPulled)
            _pulling.TryStopPull(ent.Owner, pullable, ent.Owner);

        return false;
    }

    private void Hunt(Entity<SmartZombieComponent> ent, EntityUid target, PreyMemory memory, TimeSpan now)
    {
        var comp = ent.Comp;
        var self = _transform.GetMapCoordinates(ent);
        var visible = _visible.Contains(target);
        comp.Heard = null;
        comp.SearchPoints.Clear();

        // Жертва в шкафу: вскрываем шкаф.
        if (memory.HidingIn is { } locker && !visible)
        {
            if (!TerminatingOrDeleted(locker)
                && _container.TryGetContainingContainer((target, null, null), out var container)
                && container.Owner == locker)
            {
                Breach(ent, locker);
                return;
            }

            memory.HidingIn = null;
            comp.Memory[target] = memory;
        }

        var goal = visible ? _transform.GetMapCoordinates(target) : Predict(memory, now);
        var distance = Distance(self, goal);

        if (visible && _interaction.InRangeUnobstructed(ent.Owner, target, 1.3f))
        {
            comp.State = ZombieState.Attack;
            comp.Barrier = null;
            MoveTo(ent, goal, 0.8f);
            return;
        }

        // Между нами стекло или решётка (или путь не нашёлся): ломаем, если нет обхода.
        var stuck = IsStuck(ent, self, now);
        var noPath = TryComp<NPCSteeringComponent>(ent, out var steering) && steering.Status == SteeringStatus.NoPath;

        if (visible || stuck || noPath)
        {
            if (Raycast(comp, ent, goal) is { } hit
                && (noPath || stuck || !OpenRouteExists(ent, target, now)))
            {
                Breach(ent, Spread(ent, hit.Uid, goal));
                return;
            }
        }

        // Начатое доламываем, даже если жертву из-за преграды не видно.
        if (!visible && KeepBreaching(ent, now))
            return;

        // Прямого пути нет или след ведёт за дверь: ищем другой вход.
        if (!visible && (noPath || stuck || distance < 2.5f) && TrySiege(ent, goal, now))
            return;

        comp.Barrier = null;

        if (!visible && distance < 1.2f)
        {
            // Пришли, а тут никого: начинаем прочёсывать.
            comp.Memory.Remove(target);
            comp.Cleared[target] = memory.SeenAt;
            comp.Target = null;
            PlanSearch(ent, memory);
            PlanAmbush(ent, memory.Position, now);
            Search(ent, now);
            return;
        }

        comp.State = ZombieState.Chase;

        var point = visible
            ? ApproachPoint(ent, target, self.Position, goal.Position, memory.Velocity)
            : goal.Position;

        // Против стрелка идём рваным зигзагом.
        if (visible && distance is > 3f and < 10f && IsArmed(target))
        {
            var direction = Vector2.Normalize(goal.Position - self.Position);
            var phase = ((long) (now.TotalSeconds / 0.7) + ent.Owner.Id) % 2 == 0 ? 1f : -1f;
            point = self.Position + direction * 2.5f + new Vector2(-direction.Y, direction.X) * phase * 1.2f;
        }

        if (stuck)
            point += _random.NextVector2(1.5f);

        MoveTo(ent, new MapCoordinates(point, self.MapId), 0.8f);
    }

    private void Breach(Entity<SmartZombieComponent> ent, EntityUid barrier)
    {
        if (ent.Comp.Barrier != barrier)
            ent.Comp.BreachUntil = _timing.CurTime + BreachPatience;

        ent.Comp.State = ZombieState.Breach;
        ent.Comp.Barrier = barrier;
        MoveTo(ent, _transform.GetMapCoordinates(barrier), 1f);
    }

    private void Investigate(Entity<SmartZombieComponent> ent, Stimulus sound, TimeSpan now)
    {
        var self = _transform.GetMapCoordinates(ent);
        ent.Comp.State = ZombieState.Investigate;

        var noPath = TryComp<NPCSteeringComponent>(ent, out var steering) && steering.Status == SteeringStatus.NoPath;

        if (Distance(self, sound.Position) > 1.5f && !noPath && !IsStuck(ent, self, now))
        {
            MoveTo(ent, sound.Position, 1f);
            return;
        }

        // Звук из-за стены или стекла: там кто-то есть, ищем, где войти.
        if (!_examine.InRangeUnOccluded(self, sound.Position, _visionRange * 1.5f, null)
            || noPath)
        {
            if (TrySiege(ent, sound.Position, now))
            {
                ent.Comp.Heard = null;
                return;
            }
        }

        ent.Comp.Heard = null;
        Stop(ent);
        PlanSearch(ent, new PreyMemory { Position = sound.Position, SeenAt = now });
    }

    /// <summary>Расширяющийся поиск: сперва туда, куда бежала жертва, потом по кругу.</summary>
    private void PlanSearch(Entity<SmartZombieComponent> ent, PreyMemory memory)
    {
        var center = memory.Position.Position + memory.Velocity * 1.5f;
        ent.Comp.SearchPoints.Clear();
        ent.Comp.SearchPointUntil = TimeSpan.Zero;

        // Каждый член орды начинает со своего сектора.
        var start = ent.Owner.Id * 2.39996f;
        for (var i = 0; i < 5; i++)
        {
            var angle = new Angle(start + i * 2.2f);
            var point = center + angle.ToVec() * (2f + i);
            var coords = new MapCoordinates(point, memory.Position.MapId);

            if (_examine.InRangeUnOccluded(memory.Position, coords, 12f, null))
                ent.Comp.SearchPoints.Enqueue(coords);
        }
    }

    private void Search(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        if (!comp.SearchPoints.TryPeek(out var point))
            return;

        comp.State = ZombieState.Search;

        if (comp.SearchPointUntil == TimeSpan.Zero)
            comp.SearchPointUntil = now + TimeSpan.FromSeconds(5);

        if (Distance(_transform.GetMapCoordinates(ent), point) < 1f || now > comp.SearchPointUntil)
        {
            comp.SearchPoints.Dequeue();
            comp.SearchPointUntil = TimeSpan.Zero;
            return;
        }

        MoveTo(ent, point, 0.8f);
    }

    /// <summary>Без добычи зомби бродят и сбиваются в кучи.</summary>
    private void Wander(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        comp.State = ZombieState.Idle;

        if (comp.NextWander > now)
            return;

        comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(3f, 8f));
        var self = _transform.GetMapCoordinates(ent);
        var offset = _random.NextVector2(3.5f);

        // Тянемся к более крупной орде поблизости, а внутри своей держимся центра.
        var bestSize = comp.HordeSize;
        Vector2? bigger = null;
        foreach (var (_, other) in _awake)
        {
            if (other.HordeId == comp.HordeId || other.HordeSize <= bestSize)
                continue;

            var center = new MapCoordinates(other.HordeCenter, self.MapId);
            if (Distance(self, center) > 16f || !_examine.InRangeUnOccluded(self, center, 16f, null))
                continue;

            bigger = other.HordeCenter;
            bestSize = other.HordeSize;
        }

        if (bigger is { } pull)
            offset += (pull - self.Position) * 0.6f;
        else if (comp.HordeSize > 1 && (comp.HordeCenter - self.Position).Length() > 2.5f)
            offset += (comp.HordeCenter - self.Position) * 0.5f;

        var destination = new MapCoordinates(self.Position + offset, self.MapId);

        // Без цели не ломимся в стены и окна.
        if (_interaction.InRangeUnobstructed(ent.Owner, destination, offset.Length() + 0.5f))
            MoveTo(ent, destination, 0.6f);
        else
            Stop(ent);
    }

    private void MoveTo(Entity<SmartZombieComponent> ent, MapCoordinates destination, float range)
    {
        var parent = Transform(ent).GridUid ?? Transform(ent).MapUid;
        if (parent == null || destination.MapId != Transform(ent).MapID)
            return;

        var coords = _transform.ToCoordinates(parent.Value, destination);

        if (TryComp<NPCSteeringComponent>(ent, out var steering))
        {
            // NoPath у steering не сбрасывается сам, регистрируемся заново.
            if (steering.Status == SteeringStatus.NoPath)
            {
                _steering.Unregister(ent, steering);
            }
            else if (steering.Coordinates.EntityId == coords.EntityId
                     && (steering.Coordinates.Position - coords.Position).LengthSquared() < 0.5f)
            {
                return; // Почти та же точка: не пересчитываем путь каждый раз.
            }
        }

        var registered = _steering.Register(ent, coords);
        registered.Range = range;
    }

    private void Stop(Entity<SmartZombieComponent> ent)
    {
        _steering.Unregister(ent);
    }

    private bool IsStuck(Entity<SmartZombieComponent> ent, MapCoordinates self, TimeSpan now)
    {
        var comp = ent.Comp;

        if ((self.Position - comp.ProgressPosition).LengthSquared() > 0.5f
            || comp.State is not (ZombieState.Chase or ZombieState.Investigate)
            || now - comp.ProgressTime > TimeSpan.FromSeconds(6))
        {
            comp.ProgressPosition = self.Position;
            comp.ProgressTime = now;
            return false;
        }

        return now - comp.ProgressTime > TimeSpan.FromSeconds(2);
    }

    /// <summary>Наносит удар, как только готов замах и цель в досягаемости.</summary>
    private void Strike(Entity<SmartZombieComponent> ent, TimeSpan now)
    {
        var comp = ent.Comp;
        var victim = comp.State switch
        {
            ZombieState.Attack => comp.Target,
            ZombieState.Breach => comp.Barrier,
            _ => null,
        };

        if (victim is not { } uid || TerminatingOrDeleted(uid))
        {
            _combat.SetInCombatMode(ent, false);
            return;
        }

        _combat.SetInCombatMode(ent, true);

        if (!_melee.TryGetWeapon(ent, out var weaponUid, out var weapon) || weapon.NextAttack > now)
            return;

        var reach = comp.State == ZombieState.Breach ? weapon.Range + 0.25f : weapon.Range;
        if (Distance(_transform.GetMapCoordinates(ent), _transform.GetMapCoordinates(uid)) > reach)
            return;

        // Никаких укусов сквозь стекло.
        if (comp.State == ZombieState.Attack && !_interaction.InRangeUnobstructed(ent.Owner, uid, reach + 0.1f))
            return;

        if (!_melee.AttemptLightAttack(ent, weaponUid, weapon, uid))
            return;

        if (comp.State != ZombieState.Breach)
            return;

        comp.BreachUntil = now + BreachPatience;
        ApplyPressure(ent, uid);
        EmitNoise(uid, BangRadius); // Грохот по стеклу зовёт остальных.
    }
}
