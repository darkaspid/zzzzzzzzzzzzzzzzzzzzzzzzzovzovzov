// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Shared.Gravity;
using Content.Shared.Interaction;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Закручивание: любой толчок не в центр масс раскручивает тело. Камера/WASD привязаны к углу тела.
/// Выше порога — G-LOC. Остановить может только напарник (гиростабилизатора в билде нет).
/// </summary>
public sealed partial class SpaceSpinSystem : EntitySystem
{
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    private EntityQuery<InputMoverComponent> _moverQ;
    private EntityQuery<PhysicsComponent> _physQ;

    public const float MaxOmega = 14f;
    /// <summary>Порог G-LOC, рад/с (~0.4 об/с).</summary>
    public const float GLocOmega = 2.5f;
    public const float GLocSeconds = 15f;

    public override void Initialize()
    {
        _moverQ = GetEntityQuery<InputMoverComponent>();
        _physQ = GetEntityQuery<PhysicsComponent>();
        SubscribeLocalEvent<TransformComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<TransformComponent, MeleeHitEvent>(OnMelee);
        SubscribeLocalEvent<SpaceStatusComponent, BeforeThrowEvent>(OnBeforeThrow);
        SubscribeLocalEvent<SpaceStatusComponent, InteractHandEvent>(OnInteractHand);
        SubscribeLocalEvent<SpaceStatusComponent, EntParentChangedMessage>(OnParentChanged);
    }

    public void AddSpin(EntityUid uid, float delta)
    {
        if (!TryComp<SpaceStatusComponent>(uid, out var s) || !_gravity.IsWeightless(uid))
            return;
        s.Omega = Math.Clamp(s.Omega + delta, -MaxOmega, MaxOmega);
        Dirty(uid, s);
    }

    private float RandSigned(float min, float max) => _random.NextFloat(min, max) * (_random.Prob(0.5f) ? 1f : -1f);

    private void OnShot(Entity<TransformComponent> ent, ref GunShotEvent args)
        => AddSpin(args.User, RandSigned(0.5f, 1.6f));

    private void OnMelee(Entity<TransformComponent> ent, ref MeleeHitEvent args)
    {
        AddSpin(args.User, RandSigned(0.3f, 1.0f));
        foreach (var hit in args.HitEntities)
            AddSpin(hit, RandSigned(1.0f, 3.0f));
    }

    private void OnBeforeThrow(Entity<SpaceStatusComponent> ent, ref BeforeThrowEvent args)
        => AddSpin(ent, RandSigned(0.4f, 1.8f));

    private void OnParentChanged(Entity<SpaceStatusComponent> ent, ref EntParentChangedMessage args)
    {
        // вылетел с грида в космос: скорость -> закрутка
        if (args.OldParent == null || args.Transform.GridUid != null || !_physQ.TryComp(ent, out var body))
            return;
        var speed = body.LinearVelocity.Length();
        if (speed < 2f)
            return;
        ent.Comp.Omega = Math.Clamp(RandSigned(0.2f, 0.5f) * speed, -MaxOmega, MaxOmega);
        Dirty(ent);
    }

    private void OnInteractHand(Entity<SpaceStatusComponent> ent, ref InteractHandEvent args)
    {
        if (args.Handled || MathF.Abs(ent.Comp.Omega) < 0.2f)
            return;
        if (!TryComp<SpaceStatusComponent>(args.User, out var helper) || MathF.Abs(helper.Omega) > 1.2f)
            return;

        ent.Comp.Omega *= 0.15f;
        Dirty(ent);
        AddSpin(args.User, RandSigned(0.2f, 0.5f));
        _popup.PopupEntity("Напарник ловит вас и гасит вращение.", ent, ent);
        _popup.PopupEntity("Вы ловите напарника и гасите его вращение.", ent, args.User);
        args.Handled = true;
    }

    public override void Update(float frameTime)
    {
        var query = EntityQueryEnumerator<SpaceStatusComponent>();
        while (query.MoveNext(out var uid, out var s))
        {
            var weightless = _gravity.IsWeightless(uid);
            var changed = false;

            if (!weightless)
            {
                // под гравитацией "верх" всегда сверху: быстро гасим
                if (s.Omega != 0f || s.Angle != 0f)
                {
                    s.Omega = 0f;
                    s.Angle = 0f;
                    changed = true;
                    ApplyMover(uid, 0f);
                }
                if (s.GLoc > 0f)
                {
                    s.GLoc = MathF.Max(0f, s.GLoc - frameTime / 5f);
                    changed = true;
                }
            }
            else
            {
                // паника: любые попытки двигаться при сильной закрутке только раскручивают
                if (MathF.Abs(s.Omega) > 1.0f && _moverQ.TryComp(uid, out var mover) && mover.HeldMoveButtons != MoveButtons.None)
                {
                    s.Omega = Math.Clamp(s.Omega + (MathF.Sign(s.Omega) * 0.6f + RandSigned(0f, 0.8f)) * frameTime, -MaxOmega, MaxOmega);
                    changed = true;
                }

                if (s.Omega != 0f)
                {
                    s.Angle = (float) new Angle(s.Angle + s.Omega * frameTime).Reduced().Theta;
                    ApplyMover(uid, s.Angle);
                    changed = true;
                }

                if (MathF.Abs(s.Omega) >= GLocOmega)
                {
                    s.GLoc = MathF.Min(1f, s.GLoc + frameTime / GLocSeconds);
                    changed = true;
                    if (s.GLoc >= 1f)
                    {
                        _zone.Knockout(uid, 20f);
                        _popup.PopupEntity("Перегрузка! Всё меркнет...", uid, uid, PopupType.LargeCaution);
                        s.GLoc = 0.6f;
                    }
                }
                else if (s.GLoc > 0f)
                {
                    s.GLoc = MathF.Max(0f, s.GLoc - frameTime / 10f);
                    changed = true;
                }
            }

            if (changed)
                Dirty(uid, s);
        }
    }

    /// <summary>Поворачиваем систему координат ввода и камеру вместе с телом.</summary>
    private void ApplyMover(EntityUid uid, float angle)
    {
        if (!_moverQ.TryComp(uid, out var mover))
            return;
        mover.RelativeRotation = angle;
        mover.TargetRelativeRotation = angle;
        Dirty(uid, mover);
    }
}
