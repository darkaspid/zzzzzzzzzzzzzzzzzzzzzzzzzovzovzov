using System.Numerics;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Выстрел, нацеленный на проём (дыра / разбитое стекло / перила), роняет физический снаряд на нижний этаж:
/// он стартует под стрелком и летит к спроецированной цели с тем же импульсом и небольшим разбросом.
/// Курсор над нижним видом совпадает с экранной позицией проёма, поэтому цель выбирается «как видишь».
/// (Хитскан-оружие не затрагивается.)
/// </summary>
public sealed partial class ZRangedSystem : EntitySystem
{
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] IRobustRandom _random = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<GunComponent, GunShotEvent>(OnShot);
    }

    private void OnShot(EntityUid gun, GunComponent comp, ref GunShotEvent args)
    {
        if (comp.ShootCoordinates is not { } aim) return;
        var user = args.User;
        if (Transform(user).GridUid is not { } g || _z.Below(g) is not { } below) return;

        var aimWorld = _xform.ToMapCoordinates(aim).Position;
        if (!_z.TryOpening(g, _z.TileOf(g, aimWorld), out var op) || !op.Comp.Enabled) return;
        if (op.Comp.Kind == ZOpeningKind.Glass && !op.Comp.Broken) return; // целое стекло — пуля бьёт его, а не пролетает

        var userWorld = _xform.GetWorldPosition(user);
        if ((aimWorld - userWorld).Length() > ZConfig.ShootDownReach) return;

        var from = _z.Project(g, below, userWorld);
        var dir = _z.Project(g, below, aimWorld) - from;
        if (dir.LengthSquared() < 0.01f) return;
        dir = Vector2.Normalize(dir);

        foreach (var (ammo, _) in args.Ammo)
        {
            if (ammo is not { } proj || !HasComp<ProjectileComponent>(proj) || !TryComp(proj, out PhysicsComponent? body)) continue;
            var speed = Math.Max(body.LinearVelocity.Length(), 15f);
            var d = new Angle(Angle.FromDegrees(_random.NextFloat(-ZConfig.ShootDownSpreadDeg, ZConfig.ShootDownSpreadDeg))).RotateVec(dir);

            _xform.SetCoordinates(proj, _z.Mirror(g, below, userWorld));
            _xform.SetWorldRotation(proj, d.ToWorldAngle());
            _physics.SetLinearVelocity(proj, d * speed, body: body);
        }
    }
}
