// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.SpaceZone;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Орбитальный мусор с памятью: всё, что вылетело с грида (обломки, баллоны, трупы),
/// остаётся на траекториях вокруг станции, а не пропадает за краем карты.
/// Реализовано как "мягкая гравитация" к центру крупнейшего грида на карте.
/// </summary>
public sealed partial class OrbitalDebrisSystem : EntitySystem
{
    [Dependency] private SharedPhysicsSystem _physics = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>Параметр "гравитации": a = GM / r^2 (клампится).</summary>
    public const float Mu = 900f;
    public const float MinRadius = 12f;
    public const float MaxAccel = 4f;
    public const int MaxDebris = 600;

    private float _acc;

    public override void Initialize()
    {
        SubscribeLocalEvent<PhysicsComponent, EntParentChangedMessage>(OnParentChanged);
    }

    private void OnParentChanged(Entity<PhysicsComponent> ent, ref EntParentChangedMessage args)
    {
        if (args.OldParent == null || !HasComp<MapGridComponent>(args.OldParent))
            return;
        if (args.Transform.GridUid != null || args.Transform.MapUid == null)
            return;
        if (ent.Comp.BodyType != Robust.Shared.Physics.BodyType.Dynamic)
            return;
        // интересны предметы, трупы и моб-тела; живые игроки живут по обычным правилам тоже
        if (!HasComp<ItemComponent>(ent) && !HasComp<MobStateComponent>(ent) && ent.Comp.Mass < 1f)
            return;

        var debris = EnsureComp<OrbitalDebrisComponent>(ent);
        debris.Born = _timing.CurTime;
    }

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 0.25f)
            return;
        var dt = _acc;
        _acc = 0f;

        // центр притяжения: самый большой грид каждой карты (станция)
        var centers = new Dictionary<EntityUid, Vector2>();
        var grids = EntityQueryEnumerator<MapGridComponent, PhysicsComponent, TransformComponent>();
        var best = new Dictionary<EntityUid, float>();
        while (grids.MoveNext(out var gUid, out _, out var gBody, out var gXform))
        {
            if (gXform.MapUid is not { } map)
                continue;
            if (best.TryGetValue(map, out var m) && m >= gBody.Mass)
                continue;
            best[map] = gBody.Mass;
            centers[map] = Vector2.Transform(gBody.LocalCenter, _transform.GetWorldMatrix(gUid));
        }

        var count = 0;
        EntityUid oldest = default;
        var oldestTime = TimeSpan.MaxValue;
        var query = EntityQueryEnumerator<OrbitalDebrisComponent, PhysicsComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var debris, out var body, out var xform))
        {
            if (xform.GridUid != null || xform.MapUid is not { } map)
            {
                // зацепился за грид (приземлился) — перестаёт быть орбитальным
                if (xform.GridUid != null)
                    RemCompDeferred<OrbitalDebrisComponent>(uid);
                continue;
            }

            count++;
            if (debris.Born < oldestTime)
            {
                oldestTime = debris.Born;
                oldest = uid;
            }

            if (!centers.TryGetValue(map, out var center) || body.BodyType != Robust.Shared.Physics.BodyType.Dynamic)
                continue;

            var delta = center - _transform.GetWorldPosition(xform);
            var r = MathF.Max(delta.Length(), MinRadius);
            var accel = MathF.Min(Mu / (r * r), MaxAccel);
            var dv = delta.Normalized() * accel * dt;
            _physics.ApplyLinearImpulse(uid, dv * body.Mass, body: body);
        }

        // защита от перегрузки физики: самый старый мусор исчезает только при переполнении
        if (count > MaxDebris && oldest != default)
            QueueDel(oldest);
    }
}
