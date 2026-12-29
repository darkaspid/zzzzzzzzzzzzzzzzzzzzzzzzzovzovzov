// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Chat;
using Content.Shared.Damage.Systems;
using Content.Shared.Electrocution;
using Content.Shared.Stealth.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Goobstation.Server.Zombies.Smart;

public sealed partial class SmartZombieSystem
{
    private const float GunshotRadius = 24f;
    private const float SpeechRadius = 9f;
    private const float WhisperRadius = 2.5f;
    private const float BangRadius = 12f;
    private const float CallRadius = 18f;
    private const int MaxCallHops = 2;

    /// <summary>Защита от спама событиями: автоматы и болтуны.</summary>
    private readonly Dictionary<EntityUid, TimeSpan> _noiseCooldown = new();

    private readonly List<(TimeSpan At, EntityUid Zombie, Stimulus Sound)> _pendingCalls = new();

    private void InitializeSenses()
    {
        SubscribeLocalEvent<GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
        SubscribeLocalEvent<SmartZombieComponent, DamageChangedEvent>(OnDamaged);
        SubscribeLocalEvent<SmartZombieComponent, ElectrocutedEvent>(OnElectrocuted);
    }

    #region Слух

    private void OnGunShot(ref GunShotEvent args)
    {
        if (_enabled && !HasComp<ZombieComponent>(args.User))
            EmitNoise(args.User, GunshotRadius);
    }

    private void OnSpoke(EntitySpokeEvent args)
    {
        if (_enabled && !HasComp<ZombieComponent>(args.Source))
            EmitNoise(args.Source, args.IsWhisper ? WhisperRadius : SpeechRadius);
    }

    private void EmitNoise(EntityUid source, float radius)
    {
        var now = _timing.CurTime;
        if (_noiseCooldown.TryGetValue(source, out var until) && until > now)
            return;

        _noiseCooldown[source] = now + TimeSpan.FromSeconds(0.6);
        var origin = _transform.GetMapCoordinates(source);
        radius *= _hearing;

        var query = EntityQueryEnumerator<SmartZombieComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var pos = _transform.GetMapCoordinates(uid);
            var distance = Distance(pos, origin);
            if (distance > radius)
                continue;

            // Стены глушат звук вдвое.
            var effective = radius;
            if (!_examine.InRangeUnOccluded(pos, origin, radius, null))
                effective *= 0.5f;

            if (distance > effective)
                continue;

            // Чем дальше, тем менее точно понятно, откуда звук.
            var error = distance * 0.12f;
            var guess = new MapCoordinates(origin.Position + _random.NextVector2(error), origin.MapId);

            Hear(comp, new Stimulus
            {
                Position = guess,
                Strength = 1f - distance / effective,
                HeardAt = now,
            });
        }
    }

    private void Hear(SmartZombieComponent comp, Stimulus sound)
    {
        // Старый громкий звук со временем уступает новому тихому.
        if (comp.Heard is { } old)
        {
            var fade = (float) (sound.HeardAt - old.HeardAt).TotalSeconds * 0.1f;
            if (old.Strength - fade > sound.Strength)
                return;
        }

        comp.Heard = sound;
    }

    /// <summary>Зомби орёт, соседи слышат с задержкой и могут передать дальше.</summary>
    private void Call(Entity<SmartZombieComponent> ent, MapCoordinates prey, int hops, TimeSpan now)
    {
        if (ent.Comp.NextCall > now || hops > MaxCallHops)
            return;

        ent.Comp.NextCall = now + TimeSpan.FromSeconds(_random.NextFloat(7f, 12f));
        _chat.TryEmoteWithoutChat(ent, "Scream");

        var origin = _transform.GetMapCoordinates(ent);
        var radius = CallRadius * _hearing;

        var query = EntityQueryEnumerator<SmartZombieComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (uid == ent.Owner)
                continue;

            var distance = Distance(_transform.GetMapCoordinates(uid), origin);
            if (distance > radius)
                continue;

            var delay = TimeSpan.FromSeconds(0.3f + distance * 0.05f + _random.NextFloat(0f, 0.5f));
            _pendingCalls.Add((now + delay, uid, new Stimulus
            {
                Position = prey,
                Strength = 0.9f - hops * 0.2f,
                HeardAt = now + delay,
                Hops = hops + 1,
            }));
        }
    }

    private void DeliverCalls(TimeSpan now)
    {
        for (var i = _pendingCalls.Count - 1; i >= 0; i--)
        {
            var (at, uid, sound) = _pendingCalls[i];
            if (at > now)
                continue;

            _pendingCalls.RemoveAt(i);

            if (!TryComp<SmartZombieComponent>(uid, out var comp) || comp.Target != null)
                continue;

            Hear(comp, sound);
            Call((uid, comp), sound.Position, sound.Hops, now);
        }
    }

    #endregion

    #region Боль

    private void OnDamaged(Entity<SmartZombieComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == ent.Owner
            || HasComp<ZombieComponent>(attacker) || TerminatingOrDeleted(attacker)
            || !IsPrey(attacker))
            return;

        var now = _timing.CurTime;
        ent.Comp.FrenzyUntil = now + TimeSpan.FromSeconds(8);

        // Зомби поворачивается на обидчика, даже если тот стрелял со спины.
        Remember(ent.Comp, attacker, now);
        ent.Comp.NextThink = now;
    }

    private void OnElectrocuted(Entity<SmartZombieComponent> ent, ref ElectrocutedEvent args)
    {
        // Мёртвые, но не тупые: об одну и ту же решётку дважды не жарятся.
        if (args.SourceUid is not { } source)
            return;

        ent.Comp.Avoid[source] = _timing.CurTime + TimeSpan.FromSeconds(90);

        if (ent.Comp.Barrier == source)
            ent.Comp.Barrier = null;
    }

    #endregion

    #region Зрение

    private bool CanSee(Entity<SmartZombieComponent> ent, EntityUid other)
    {
        if (_container.IsEntityInContainer(other))
            return false;

        var origin = _transform.GetMapCoordinates(ent);
        var target = _transform.GetMapCoordinates(other);
        var distance = Distance(origin, target);
        if (distance > _visionRange)
            return false;

        if (distance < 1.6f)
            return true;

        if (TryComp<StealthComponent>(other, out var stealth) && stealth.Enabled
            && _stealth.GetVisibility(other, stealth) < 0.4f)
            return false;

        // Спокойный зомби смотрит перед собой. Встревоженный крутит головой,
        // а бегущий человек заметен и боковым зрением.
        var moving = TryComp<PhysicsComponent>(other, out var body) && body.LinearVelocity.LengthSquared() > 4f;
        if (distance > 5f && !moving && ent.Comp.State == ZombieState.Idle)
        {
            var forward = _transform.GetWorldRotation(ent).ToWorldVec();
            if (Vector2.Dot(forward, Vector2.Normalize(target.Position - origin.Position)) < -0.2f)
                return false;
        }

        // Окклюзия, а не коллизия: сквозь стекло видно, сквозь стену нет.
        return _examine.InRangeUnOccluded(ent.Owner, other, _visionRange);
    }

    #endregion
}
