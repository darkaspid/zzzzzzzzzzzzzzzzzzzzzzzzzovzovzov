using System.Numerics;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Server.GameObjects;

namespace Content.Server._Ultrakill;

public sealed partial class UltrakillEnemySystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] MobStateSystem _mob = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] ThrowingSystem _throwing = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedGunSystem _gun = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPointLightSystem _light = default!;

    private float _dt;

    public override void Initialize()
    {
        SubscribeLocalEvent<UltrakillEnemyComponent, GetExplosionResistanceEvent>(OnExplosion);
    }

    private void OnExplosion(EntityUid uid, UltrakillEnemyComponent comp, ref GetExplosionResistanceEvent args)
    {
        if (comp.Kind != UltrakillKind.Soldier)
            return;

        // Soldier blocks the explosion damage (-100%), still gets knocked back, and the block cancels its attack.
        args.DamageCoefficient = 0f;
        comp.WindupEnd = null;
        comp.Shots.Clear();
        SetTelegraph(uid, comp, false);
    }

    public override void Update(float frameTime)
    {
        _dt = frameTime;
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<UltrakillEnemyComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var c, out var xf))
        {
            if (_mob.IsDead(uid))
            {
                c.Shots.Clear();
                c.Strikes.Clear();
                c.WindupEnd = null;
                c.LightningAt = null;
                SetTelegraph(uid, c, false);
                if (c.Pillar is { } p && Exists(p)) QueueDel(p);
                c.Pillar = null;
                continue;
            }

            var pos = _xform.GetWorldPosition(xf);
            RunQueues(uid, c, xf, pos, now);

            if (FindTarget(uid, c, xf) is not { } target)
            {
                Move(uid, xf, Vector2.Zero);
                continue;
            }

            var tPos = _xform.GetWorldPosition(target);
            var rel = tPos - pos;
            var dist = rel.Length();
            if (dist < 0.01f)
                continue;
            var dir = rel / dist;

            // always face the target (sprites have 4 directions)
            _xform.SetWorldRotation(uid, dir.ToWorldAngle());

            switch (c.Kind)
            {
                case UltrakillKind.Filth:    UpdateFilth(uid, c, xf, target, pos, dir, dist, now); break;
                case UltrakillKind.Stray:    UpdateStray(uid, c, xf, pos, dir, dist, now); break;
                case UltrakillKind.Schism:   UpdateSchism(uid, c, xf, dir, dist, now); break;
                case UltrakillKind.Soldier:  UpdateSoldier(uid, c, xf, target, pos, tPos, dir, dist, now); break;
                case UltrakillKind.Ferryman: UpdateFerryman(uid, c, xf, target, pos, tPos, dir, dist, now); break;
            }

            // glow while charging an attack (telegraph)
            SetTelegraph(uid, c, c.WindupEnd != null || c.LightningAt != null);
        }
    }

    private void SetTelegraph(EntityUid uid, UltrakillEnemyComponent c, bool on)
    {
        if (c.Telegraph == on)
            return;

        c.Telegraph = on;
        if (TryComp<PointLightComponent>(uid, out var light))
            _light.SetEnabled(uid, on, light);
    }

    // ---------------- FILTH: endless chase, lunge + 30 damage bite
    private void UpdateFilth(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        EntityUid target, Vector2 pos, Vector2 dir, float dist, TimeSpan now)
    {
        if (c.WindupEnd is { } end)
        {
            if (now >= end)
            {
                c.WindupEnd = null;
                if (dist < 1.8f)
                    Hurt(target, uid, "Piercing", c.Damage);
            }
            return;
        }

        if (dist <= 2.5f && now >= c.NextAttack)
        {
            c.WindupEnd = now + TimeSpan.FromSeconds(0.2);
            c.NextAttack = now + TimeSpan.FromSeconds(c.AttackCooldown);
            _throwing.TryThrow(uid, dir * MathF.Max(dist - 0.5f, 0.5f), 14f);
            return;
        }

        Move(uid, xf, dir);
    }

    // ---------------- STRAY: keeps mid range, retreats, stands its ground when cornered
    private void UpdateStray(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        Vector2 pos, Vector2 dir, float dist, TimeSpan now)
    {
        if (c.WindupEnd is { } end)
        {
            Move(uid, xf, Vector2.Zero);
            if (now >= end)
            {
                c.WindupEnd = null;
                Shoot(uid, c, xf, pos, dir);
            }
            return;
        }

        var speed = TryComp<PhysicsComponent>(uid, out var ph) ? ph.LinearVelocity.Length() : 0f;
        var cornered = c.Stuck > 0.4f;

        if (dist < c.MinRange && !cornered)
        {
            Move(uid, xf, -dir);
            c.Stuck = speed < 0.4f ? c.Stuck + _dt : 0f;
        }
        else
        {
            Move(uid, xf, dist > c.MaxRange ? dir : Vector2.Zero);
            c.Stuck = MathF.Max(0f, c.Stuck - _dt);
        }

        if (dist <= c.MaxRange + 2f && now >= c.NextAttack)
        {
            c.WindupEnd = now + TimeSpan.FromSeconds(c.Windup);
            c.NextAttack = now + TimeSpan.FromSeconds(c.Windup + c.AttackCooldown);
        }
    }

    // ---------------- SCHISM: mid range, never retreats, horizontal fan OR vertical stream of 5 shots
    private void UpdateSchism(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        Vector2 dir, float dist, TimeSpan now)
    {
        if (c.WindupEnd is { } end)
        {
            Move(uid, xf, Vector2.Zero);
            if (now >= end)
            {
                c.WindupEnd = null;
                if (c.Vertical)
                {
                    for (var i = 0; i < 5; i++)
                        c.Shots.Add((now + TimeSpan.FromSeconds(0.14 * i), dir));
                }
                else
                {
                    for (var i = 0; i < 5; i++)
                        c.Shots.Add((now, new Angle((i - 2) * 0.26).RotateVec(dir)));
                }
            }
            return;
        }

        Move(uid, xf, dist > c.MaxRange ? dir : Vector2.Zero);

        if (dist <= c.MaxRange + 3f && now >= c.NextAttack)
        {
            c.Vertical = _random.Prob(0.5f);
            c.WindupEnd = now + TimeSpan.FromSeconds(c.Windup);
            c.NextAttack = now + TimeSpan.FromSeconds(c.Windup + c.AttackCooldown);
        }
    }

    // ---------------- SOLDIER: rigid pentagon volley (5 vertices + centre), kick if you get close
    private const float PentagonStartRadius = 0.25f; // pentagon size at the muzzle, in tiles
    private const float PentagonSpread      = 0.22f; // how fast it widens (sideways speed / forward speed)

    private void UpdateSoldier(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        EntityUid target, Vector2 pos, Vector2 tPos, Vector2 dir, float dist, TimeSpan now)
    {
        if (c.WindupEnd is { } end)
        {
            Move(uid, xf, Vector2.Zero);
            if (now < end)
                return;

            c.WindupEnd = null;
            if (c.Kick)
            {
                if (dist < 2.2f)
                {
                    Hurt(target, uid, "Blunt", 30f);
                    _throwing.TryThrow(target, dir * 8f, 15f, uid);
                }
            }
            else
            {
                // Lead the target once, then fire the whole pentagon in a single tick.
                var tv = TryComp<PhysicsComponent>(target, out var tph) ? tph.LinearVelocity : Vector2.Zero;
                var lead = tPos + tv * MathF.Min(dist / MathF.Max(c.ProjectileSpeed, 0.1f), 1f);
                FirePentagon(uid, c, xf, pos, lead - pos);
            }
            return;
        }

        if (dist <= 1.8f && now >= c.NextAttack)
        {
            c.Kick = true;
            c.WindupEnd = now + TimeSpan.FromSeconds(0.35);
            c.NextAttack = now + TimeSpan.FromSeconds(1.5);
            return;
        }

        Move(uid, xf, dist > c.MaxRange ? dir : Vector2.Zero);

        if (dist <= 14f && dist > 1.8f && now >= c.NextAttack)
        {
            c.Kick = false;
            c.WindupEnd = now + TimeSpan.FromSeconds(c.Windup);
            c.NextAttack = now + TimeSpan.FromSeconds(c.Windup + c.AttackCooldown);
        }
    }

    /// <summary>
    /// Pentagon cone: 5 vertices + centre. Each projectile spawns on a small pentagon and its velocity
    /// is (forward + outward * spread), so the whole shape scales up uniformly while flying
    /// and stays a regular pentagon at any distance. One vertex points forward.
    /// </summary>
    private void FirePentagon(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf, Vector2 pos, Vector2 aim)
    {
        if (aim.LengthSquared() < 0.0001f)
            return;

        var fwd = Vector2.Normalize(aim);
        var side = new Vector2(fwd.Y, -fwd.X); // perpendicular to fwd
        var origin = pos + fwd * 0.8f;

        // centre flies straight
        Shoot(uid, c, xf, pos, fwd, origin);

        for (var i = 0; i < 5; i++)
        {
            var a = i * MathF.PI * 2f / 5f;
            var u = fwd * MathF.Cos(a) + side * MathF.Sin(a); // unit vector from centre to vertex i
            var vel = fwd + u * PentagonSpread;               // non-normalised: keeps the shape similar
            Shoot(uid, c, xf, pos, vel, origin + u * PentagonStartRadius, vel.Length());
        }
    }

    // ---------------- FERRYMAN: reads player movement and picks one of 8 attacks
    private void UpdateFerryman(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        EntityUid target, Vector2 pos, Vector2 tPos, Vector2 dir, float dist, TimeSpan now)
    {
        if (c.LightningAt is { } lat)
        {
            Move(uid, xf, Vector2.Zero);
            if (now < lat - TimeSpan.FromSeconds(0.25))
                c.LightningPos = Vector2.Lerp(c.LightningPos, tPos, MathF.Min(1f, 2.5f * _dt));
            if (c.Pillar is { } pil && Exists(pil))
                _xform.SetWorldPosition(pil, c.LightningPos);

            if (now >= lat)
            {
                c.LightningAt = null;
                if (c.Pillar is { } p2 && Exists(p2)) QueueDel(p2);
                c.Pillar = null;
                c.RecentlyHit.Clear();
                StrikeArea(uid, c, xf, c.LightningPos, 1.5f, 40f, "Heat", Vector2.Zero, 0f, false, now);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Lightning/lightningshock.ogg"), uid);
                c.NextAttack = now + TimeSpan.FromSeconds(1.5);
            }
            return;
        }

        if (c.WindupEnd is { } end)
        {
            Move(uid, xf, Vector2.Zero);
            if (now >= end)
            {
                c.WindupEnd = null;
                ExecuteFerryman(uid, c, xf, pos, tPos, now);
            }
            return;
        }

        var vel = TryComp<PhysicsComponent>(target, out var tp) ? tp.LinearVelocity : Vector2.Zero;
        var radial = Vector2.Dot(vel, dir);          // >0: player moves away from Ferryman, <0: toward
        var lateral = (vel - dir * radial).Length(); // sideways speed
        var airborne = HasComp<ThrownItemComponent>(target);

        if (radial < -1f && dist < 6f)
            Move(uid, xf, -dir);                     // player advances -> back off, keep distance
        else
            Move(uid, xf, dist > 2.5f ? dir : Vector2.Zero);

        if (now < c.NextAttack || dist > 12f)
            return;

        if (now - c.LastHit > TimeSpan.FromSeconds(6) && dist > 3f)
        {
            c.LastHit = now;
            c.LightningAt = now + TimeSpan.FromSeconds(2.0);
            c.LightningPos = tPos;
            c.Pillar = Spawn("UltrakillLightPillar", new MapCoordinates(tPos, xf.MapID));
            return;
        }

        FerrymanAttack a;
        if (airborne && dist < 3.5f)
            a = FerrymanAttack.UpSwing;
        else if (radial < -1f)
            a = dist <= 4f ? (_random.Prob(0.7f) ? FerrymanAttack.OarBalanceSlam : FerrymanAttack.BackDashSpin)
                           : FerrymanAttack.None;
        else if (radial > 1f)
            a = dist > 5f ? FerrymanAttack.GapCloser : FerrymanAttack.Thrust;
        else if (lateral > 1f)
            a = dist <= 4f ? _random.Pick(new[] { FerrymanAttack.OverheadCombo, FerrymanAttack.KickSlam, FerrymanAttack.BackDashSpin })
                           : FerrymanAttack.GapCloser;
        else
            a = dist <= 3.5f ? _random.Pick(new[] { FerrymanAttack.OverheadCombo, FerrymanAttack.KickSlam })
                             : FerrymanAttack.GapCloser;

        if (a == FerrymanAttack.None)
            return;

        var windup = a switch
        {
            FerrymanAttack.OverheadCombo => 0.5f,
            FerrymanAttack.KickSlam => 0.45f,
            FerrymanAttack.BackDashSpin => 0.35f,
            FerrymanAttack.OarBalanceSlam => 0.8f,
            FerrymanAttack.GapCloser => 0.3f,
            FerrymanAttack.Thrust => 0.3f,
            _ => 0.25f,
        };

        c.Pending = a;
        c.PendingPos = lateral > 1f ? tPos + vel * windup : tPos; // sideways -> predict where the player will be
        c.WindupEnd = now + TimeSpan.FromSeconds(windup);
    }

    private void ExecuteFerryman(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf,
        Vector2 pos, Vector2 tPos, TimeSpan now)
    {
        c.RecentlyHit.Clear();
        var to = c.PendingPos - pos;
        var d = to.LengthSquared() > 0.0001f ? Vector2.Normalize(to) : Vector2.UnitX;
        var distNow = (tPos - pos).Length();

        void S(float delay, float reach, float radius, float dmg, float knock, bool splash = false, string type = "Blunt")
            => c.Strikes.Add(new UltrakillStrike
            {
                At = now + TimeSpan.FromSeconds(delay), Dir = d, Reach = reach, Radius = radius,
                Damage = dmg, Knock = knock, Splash = splash, Type = type,
            });

        void Dash(float delay, float amount)
            => c.Strikes.Add(new UltrakillStrike { At = now + TimeSpan.FromSeconds(delay), Dir = d, Dash = amount, Type = "Blunt" });

        switch (c.Pending)
        {
            case FerrymanAttack.OverheadCombo:
                S(0f, 1.8f, 1.4f, 25f, 0f);
                S(0.45f, 1.8f, 1.8f, 25f, 3f);
                break;
            case FerrymanAttack.KickSlam:
                S(0f, 1.3f, 1.1f, 15f, 4f);
                S(0.5f, 1.3f, 1.3f, 25f, 0f);
                break;
            case FerrymanAttack.BackDashSpin:
                Dash(0f, -3f);
                Dash(0.45f, 3f);
                S(0.7f, 0f, 2.2f, 30f, 6f);
                break;
            case FerrymanAttack.OarBalanceSlam:
                S(0f, 1.5f, 1.0f, 25f, 3f);
                S(0.15f, 2.5f, 3.0f, 35f, 0f, splash: true);
                break;
            case FerrymanAttack.GapCloser:
                Dash(0f, Math.Clamp(distNow - 1.2f, 1f, 7f));
                S(0.3f, 1.6f, 1.4f, 25f, 3f);
                break;
            case FerrymanAttack.Thrust:
                S(0f, 2.5f, 0.9f, 25f, 3f);
                break;
            case FerrymanAttack.UpSwing:
                S(0f, 1.2f, 1.6f, 25f, 5f);
                break;
        }

        c.NextAttack = now + TimeSpan.FromSeconds(1.2);
    }

    // ---------------- COMMON
    private void RunQueues(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf, Vector2 pos, TimeSpan now)
    {
        for (var i = c.Shots.Count - 1; i >= 0; i--)
        {
            var (at, dir) = c.Shots[i];
            if (now < at) continue;
            c.Shots.RemoveAt(i);
            Shoot(uid, c, xf, pos, dir);
        }

        for (var i = c.Strikes.Count - 1; i >= 0; i--)
        {
            var s = c.Strikes[i];
            if (now < s.At) continue;
            c.Strikes.RemoveAt(i);

            if (s.Dash != 0f)
            {
                _throwing.TryThrow(uid, s.Dir * s.Dash, 16f);
                continue;
            }

            if (s.Splash)
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/explosion1.ogg"), uid);

            var center = pos + s.Dir * s.Reach;
            StrikeArea(uid, c, xf, center, s.Radius, s.Damage, s.Type, s.Dir, s.Knock, s.Splash, now);
        }
    }

    private void StrikeArea(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf, Vector2 center,
        float radius, float damage, string type, Vector2 dir, float knock, bool splash, TimeSpan now)
    {
        var coords = new MapCoordinates(center, xf.MapID);
        foreach (var e in _lookup.GetEntitiesInRange<MobStateComponent>(coords, radius))
        {
            if (e.Owner == uid || HasComp<UltrakillEnemyComponent>(e.Owner) || _mob.IsDead(e.Owner))
                continue;

            var dmg = splash && c.RecentlyHit.Contains(e.Owner) ? 23f : damage;
            Hurt(e.Owner, uid, type, dmg);
            c.RecentlyHit.Add(e.Owner);
            c.LastHit = now;

            if (knock > 0f)
                _throwing.TryThrow(e.Owner, dir * knock, 12f, uid);
        }
    }

    private void Shoot(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf, Vector2 pos, Vector2 dir,
        Vector2? spawnAt = null, float speedMul = 1f)
    {
        if (dir.LengthSquared() < 0.0001f)
            return;
        dir = Vector2.Normalize(dir);
        var proj = Spawn(c.Projectile, new MapCoordinates(spawnAt ?? pos + dir * 0.8f, xf.MapID));
        // If ShootProjectile has a different signature in your Goob revision - adjust here.
        _gun.ShootProjectile(proj, dir, Vector2.Zero, uid, uid, c.ProjectileSpeed * speedMul);
    }

    private void Hurt(EntityUid target, EntityUid origin, string type, float amount)
    {
        var spec = new DamageSpecifier();
        spec.DamageDict[type] = FixedPoint2.New(amount);
        _damage.TryChangeDamage(target, spec, origin: origin);
    }

    private EntityUid? FindTarget(EntityUid uid, UltrakillEnemyComponent c, TransformComponent xf)
    {
        EntityUid? best = null;
        var bestDist = float.MaxValue;
        var pos = _xform.GetWorldPosition(xf);

        foreach (var e in _lookup.GetEntitiesInRange<MobStateComponent>(xf.Coordinates, c.AggroRange))
        {
            if (e.Owner == uid || HasComp<UltrakillEnemyComponent>(e.Owner) || !_mob.IsAlive(e.Owner, e.Comp))
                continue;

            var d = (_xform.GetWorldPosition(e.Owner) - pos).LengthSquared();
            if (d < bestDist)
            {
                bestDist = d;
                best = e.Owner;
            }
        }

        return best;
    }

    private void Move(EntityUid uid, TransformComponent xf, Vector2 dir)
    {
        if (!TryComp<InputMoverComponent>(uid, out var mover))
            return;

        // Keep movement input relative to the current grid or map, as NPC steering does.
        var rel = xf.GridUid ?? xf.MapUid;
        if (rel != null)
            mover.RelativeEntity = rel;
        if (xf.GridUid is { } grid)
            dir = (-Transform(grid).LocalRotation).RotateVec(dir);

        mover.CurTickSprintMovement = dir;
        mover.LastInputTick = _timing.CurTick;
        mover.LastInputSubTick = ushort.MaxValue;
        Dirty(uid, mover);
    }
}
