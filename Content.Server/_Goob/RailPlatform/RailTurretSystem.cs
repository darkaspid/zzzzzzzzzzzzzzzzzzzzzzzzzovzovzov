using System.Numerics;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Examine;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Server._Goob.RailPlatform;

/// <summary>
/// Пулемётная турель: плавный поворот в секторе обстрела, огонь очередью или на удержание,
/// нагрев ствола с перегревом и блокировкой, визуальная индикация перегрева.
/// </summary>
public sealed partial class GoobRailTurretSystem : EntitySystem
{
    private const float Forward = MathF.PI / 2f; // нос платформы = +X

    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedGunSystem _gun = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] GoobRailPlatformSystem _platform = default!;
    [Dependency] IGameTiming _timing = default!;

    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] MobStateSystem _mob = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] ExamineSystemShared _examine = default!;

    private static readonly SoundPathSpecifier SndOverheat = new("/Audio/_Goob/RailPlatform/overheat.wav");
    private static readonly SoundPathSpecifier SndVent = new("/Audio/_Goob/RailPlatform/vent.wav");

    public bool TryFindTurret(EntityUid onGrid, out Entity<GoobRailTurretComponent> turret)
    {
        var grid = Transform(onGrid).GridUid;
        var q = EntityQueryEnumerator<GoobRailTurretComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var comp, out var x))
        {
            if (grid != null && x.GridUid == grid)
            {
                turret = (uid, comp);
                return true;
            }
        }

        turret = default;
        return false;
    }

    public void AimDelta(Entity<GoobRailTurretComponent> t, float deg)
        => t.Comp.Aim = Math.Clamp(t.Comp.Aim + deg, -t.Comp.MaxArc, t.Comp.MaxArc);

    public void AimCenter(Entity<GoobRailTurretComponent> t) => t.Comp.Aim = 0f;

    public void CeaseFire(Entity<GoobRailTurretComponent> t)
    {
        t.Comp.Firing = false;
        t.Comp.BurstLeft = 0;
    }

    public void ToggleSweep(Entity<GoobRailTurretComponent> t) => t.Comp.Sweep = !t.Comp.Sweep;

    public void CycleBurst(Entity<GoobRailTurretComponent> t)
        => t.Comp.BurstSize = t.Comp.BurstSize < 100 ? 150 : t.Comp.BurstSize < 300 ? 450 : 45;

    public float VentCooldownLeft(Entity<GoobRailTurretComponent> t)
        => MathF.Max(0f, (float) (t.Comp.NextVent - _timing.CurTime).TotalSeconds);

    /// <summary>Продувка стволов: сбрасывает нагрев, но прерывает огонь и перезаряжается 20 с.</summary>
    public void Vent(Entity<GoobRailTurretComponent> t)
    {
        if (_timing.CurTime < t.Comp.NextVent)
            return;

        t.Comp.NextVent = _timing.CurTime + TimeSpan.FromSeconds(20);
        t.Comp.Heat = MathF.Max(0f, t.Comp.Heat - 45f);
        t.Comp.Firing = false;
        t.Comp.BurstLeft = 0;
        _audio.PlayPvs(SndVent, t);
    }

    public void ToggleFire(Entity<GoobRailTurretComponent> t, EntityUid user)
    {
        if (t.Comp.Overheated || t.Comp.ReloadLeft > 0f)
            return;

        if (t.Comp.Ammo <= 0)
        {
            Reload(t);
            return;
        }

        t.Comp.BurstLeft = 0;
        t.Comp.Firing = !t.Comp.Firing;
        t.Comp.FireUser = user;
    }

    public void Burst(Entity<GoobRailTurretComponent> t, EntityUid user)
    {
        if (t.Comp.Overheated || t.Comp.ReloadLeft > 0f)
            return;

        if (t.Comp.Ammo <= 0)
        {
            Reload(t);
            return;
        }

        t.Comp.Firing = false;
        t.Comp.BurstLeft = t.Comp.BurstSize;
        t.Comp.FireUser = user;
    }

    public void Reload(Entity<GoobRailTurretComponent> t)
    {
        var c = t.Comp;
        if (c.ReloadLeft > 0f || c.Ammo >= c.MagazineSize || c.Reserve < 1f)
            return;

        CeaseFire(t);
        c.ReloadLeft = c.ReloadTime;
        _audio.PlayPvs(SndVent, t);
    }

    private void Supply(GoobRailTurretComponent t, EntityUid grid, float dt)
    {
        if (TryComp<GoobRailPlatformComponent>(grid, out var plat) && plat.Station != string.Empty && MathF.Abs(plat.Speed) < 0.05f)
            t.Reserve = MathF.Min(t.ReserveMax, t.Reserve + t.ResupplyRate * dt);

        if (t.ReloadLeft <= 0f)
            return;

        t.ReloadLeft -= dt;
        if (t.ReloadLeft > 0f)
            return;

        var load = Math.Min(t.MagazineSize - t.Ammo, (int) t.Reserve);
        t.Ammo += load;
        t.Reserve -= load;
    }

    private void SetVisual(EntityUid uid, GoobRailTurretComponent t, bool firing)
    {
        var state = t.Overheated ? GoobRailTurretState.Hot : firing ? GoobRailTurretState.Fire : GoobRailTurretState.Idle;
        _appearance.SetData(uid, GoobRailTurretVisuals.State, state);
    }

    /// <summary>Ближайшая живая цель вне платформы в секторе обстрела.</summary>
    private EntityUid? Acquire(EntityUid uid, GoobRailTurretComponent t, TransformComponent xf)
    {
        var origin = _xform.GetMapCoordinates(uid, xf);
        var inv = _xform.GetInvWorldMatrix(xf.ParentUid);
        EntityUid? best = null;
        var bestD = float.MaxValue;
        foreach (var m in _lookup.GetEntitiesInRange<MobStateComponent>(origin, t.Range))
        {
            if (!_mob.IsAlive(m, m.Comp))
                continue;

            var mx = Transform(m);
            if (mx.GridUid == xf.ParentUid)
                continue;

            var local = Vector2.Transform(_xform.GetWorldPosition(mx), inv) - xf.LocalPosition;
            if (MathF.Abs(MathHelper.RadiansToDegrees(MathF.Atan2(local.Y, local.X))) > t.MaxArc)
                continue;

            var d = local.LengthSquared();
            if (d < bestD && _examine.InRangeUnOccluded(uid, m.Owner, t.Range))
            {
                bestD = d;
                best = m;
            }
        }

        return best;
    }

    /// <summary>Слежение: ствол идёт за целью, упреждение растёт вместе с наводкой.</summary>
    private void Track(EntityUid uid, GoobRailTurretComponent t, TransformComponent xf)
    {
        var now = _timing.CurTime;
        if (now >= t.NextAcquire)
        {
            t.NextAcquire = now + TimeSpan.FromSeconds(0.1);
            var old = t.Target;
            t.Target = Acquire(uid, t, xf);
            if (t.Target != old)
                t.Focus = 0f;
        }

        if (t.Target is not { } tg || TerminatingOrDeleted(tg) || !_mob.IsAlive(tg))
        {
            t.Target = null;
            return;
        }

        var tw = _xform.GetWorldPosition(tg);
        var vel = TryComp<PhysicsComponent>(tg, out var ph) ? ph.LinearVelocity : Vector2.Zero;
        var k = Math.Clamp(t.Focus / t.FocusTime, 0f, 1f);
        var lead = tw + vel * ((tw - _xform.GetWorldPosition(uid)).Length() / 60f) * k;
        var local = Vector2.Transform(lead, _xform.GetInvWorldMatrix(xf.ParentUid)) - xf.LocalPosition;
        t.Aim = Math.Clamp(MathHelper.RadiansToDegrees(MathF.Atan2(local.Y, local.X)), -t.MaxArc, t.MaxArc);
    }

    public override void Update(float frameTime)
    {
        var q = EntityQueryEnumerator<GoobRailTurretComponent, GunComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var t, out var gun, out var xf))
        {
            Supply(t, xf.ParentUid, frameTime);

            // ---- слежение за целью (режим «Слежение»)
            if (t.Sweep)
                Track(uid, t, xf);

            // ---- поворот
            if (MathF.Abs(t.Current - t.Aim) > 0.01f)
            {
                var step = t.TurnSpeed * frameTime;
                var diff = t.Aim - t.Current;
                t.Current = MathF.Abs(diff) <= step ? t.Aim : t.Current + MathF.Sign(diff) * step;
                _xform.SetLocalRotation(uid, new Angle(Forward + MathHelper.DegreesToRadians(t.Current)), xf);
            }

            // ---- остывание
            if (t.Heat > 0f)
            {
                t.Heat = MathF.Max(0f, t.Heat - t.CoolRate * frameTime);
                if (t.Overheated && t.Heat <= t.ResumeHeat)
                {
                    t.Overheated = false;
                }
            }

            // ---- огонь
            if (!t.Firing && t.BurstLeft <= 0)
            {
                t.Focus = MathF.Max(0f, t.Focus - 3f * frameTime);
                t.ShotBudget = 0f;
                SetVisual(uid, t, false);
                continue;
            }

            // наводка растёт, пока идёт огонь: разброс падает до нуля, и цель уже не уворачивается
            t.Focus += frameTime;
            t.ShotBudget = MathF.Min(t.ShotBudget + frameTime / t.ShotDelay, 4f);
            var spread = t.MaxSpread * MathF.Pow(MathF.Max(0f, 1f - t.Focus / t.FocusTime), 2f);
            var fired = 0;
            while (t.ShotBudget >= 1f && t.Ammo > 0 && (t.Firing || t.BurstLeft > 0))
            {
                t.ShotBudget -= 1f;
                if (t.BurstLeft > 0)
                    t.BurstLeft--;

                var jitter = Angle.FromDegrees(_random.NextFloat(-spread, spread));
                var forward = (xf.LocalRotation + jitter).RotateVec(new Vector2(0f, -1f)); // спрайт смотрит на юг при угле 0
                var target = new EntityCoordinates(xf.ParentUid, xf.LocalPosition + forward * 20f);
                gun.NextFire = _timing.CurTime; // несколько выстрелов за тик: свой темп вместо кулдауна Gun
                // user = сама турель: гильзы и снаряды вылетают из ствола, а не из позиции оператора
                _gun.AttemptShoot(uid, (uid, gun), target);
                fired++;
                t.Ammo--;
            }

            if (fired > 0)
                _platform.Shake(xf.ParentUid, 0.02f);
            t.Heat += fired * t.HeatPerShot;
            if (t.Heat >= 100f)
            {
                t.Heat = 100f;
                t.Overheated = true;
                t.Firing = false;
                t.BurstLeft = 0;
                _audio.PlayPvs(SndOverheat, uid);
            }

            SetVisual(uid, t, t.Firing || t.BurstLeft > 0);
            if (t.Ammo <= 0)
                Reload((uid, t));
        }
    }
}