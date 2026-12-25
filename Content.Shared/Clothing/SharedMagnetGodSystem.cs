// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Clothing.Components;
using Content.Shared.Gravity;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Containers;

namespace Content.Shared.Clothing;

/// <summary>
/// Shared side of the godforged magboots. Tracks wearers of toggled-on
/// <see cref="MagnetGodComponent"/> boots via <see cref="MagnetGodWornComponent"/>
/// and grants them true flight: permanent weightlessness with unrestricted
/// movement and massively boosted weightless speed.
/// </summary>
public sealed partial class SharedMagnetGodSystem : EntitySystem
{
    [Dependency] ItemToggleSystem _toggle = default!;
    [Dependency] SharedContainerSystem _containers = default!;
    [Dependency] SharedGravitySystem _gravity = default!;
    [Dependency] MovementSpeedModifierSystem _movementSpeed = default!;

    /// <summary>
    /// Weightless acceleration/speed multiplier granted by the boots.
    /// </summary>
    private const float FlightSpeedModifier = 6f;

    /// <summary>
    /// Weightless friction multiplier granted by the boots.
    /// </summary>
    private const float FlightFrictionModifier = 0.15f;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<MagnetGodComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<MagnetGodComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<MagnetGodComponent, ClothingGotUnequippedEvent>(OnUnequipped);

        SubscribeLocalEvent<MagnetGodWornComponent, RefreshWeightlessModifiersEvent>(OnRefreshWeightless);
        SubscribeLocalEvent<MagnetGodWornComponent, ComponentShutdown>(OnWornShutdown);
    }

    private void OnToggled(Entity<MagnetGodComponent> ent, ref ItemToggledEvent args)
    {
        RefreshWearer(ent);
    }

    private void OnEquipped(Entity<MagnetGodComponent> ent, ref ClothingGotEquippedEvent args)
    {
        RefreshWearer(ent);
    }

    private void OnUnequipped(Entity<MagnetGodComponent> ent, ref ClothingGotUnequippedEvent args)
    {
        // Only clear the marker if it belongs to these boots.
        if (TryComp<MagnetGodWornComponent>(args.Wearer, out var worn) && worn.Boots == ent.Owner)
            ClearWearer(args.Wearer);
    }

    /// <summary>
    /// Ensures the wearer's <see cref="MagnetGodWornComponent"/> matches the
    /// current equipped/toggled state of the boots.
    /// </summary>
    private void RefreshWearer(Entity<MagnetGodComponent> boots)
    {
        if (!_containers.TryGetContainingContainer((boots.Owner, null, null), out var container))
            return;

        var wearer = container.Owner;

        if (!_toggle.IsActivated(boots.Owner))
        {
            if (TryComp<MagnetGodWornComponent>(wearer, out var existing) && existing.Boots == boots.Owner)
                ClearWearer(wearer);
            return;
        }

        var hadMarker = HasComp<MagnetGodWornComponent>(wearer);
        EnsureComp<MagnetGodWornComponent>(wearer, out var worn);
        if (worn.Boots != boots.Owner)
        {
            worn.Boots = boots.Owner;
            Dirty(wearer, worn);
        }

        // Flight: unconditional weightlessness plus free movement while weightless.
        EnsureComp<MovementIgnoreGravityComponent>(wearer, out var ignoreGravity);
        if (!ignoreGravity.Weightless)
        {
            ignoreGravity.Weightless = true;
            Dirty(wearer, ignoreGravity);
        }

        EnsureComp<MovementAlwaysTouchingComponent>(wearer);

        _gravity.RefreshWeightless(wearer);
        _movementSpeed.RefreshWeightlessModifiers(wearer);
        _movementSpeed.RefreshMovementSpeedModifiers(wearer);

        // Powers up: let the server (and anything else listening) know the boots just activated.
        if (!hadMarker)
            RaiseLocalEvent(wearer, new MagnetGodActivatedEvent());
    }

    private void ClearWearer(EntityUid wearer)
    {
        RemComp<MagnetGodWornComponent>(wearer);
        RemComp<MovementIgnoreGravityComponent>(wearer);
        RemComp<MovementAlwaysTouchingComponent>(wearer);

        _gravity.RefreshWeightless(wearer);
        _movementSpeed.RefreshWeightlessModifiers(wearer);
        _movementSpeed.RefreshMovementSpeedModifiers(wearer);
    }

    private void OnWornShutdown(Entity<MagnetGodWornComponent> ent, ref ComponentShutdown args)
    {
        RemComp<MovementIgnoreGravityComponent>(ent.Owner);
        RemComp<MovementAlwaysTouchingComponent>(ent.Owner);
    }

    private void OnRefreshWeightless(Entity<MagnetGodWornComponent> ent, ref RefreshWeightlessModifiersEvent args)
    {
        args.ModifyAcceleration(FlightSpeedModifier);
        args.ModifyFriction(FlightFrictionModifier);
    }
}
