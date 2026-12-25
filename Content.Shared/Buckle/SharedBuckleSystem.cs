// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.ActionBlocker;
using Content.Shared.Administration.Logs;
using Content.Shared.Alert;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rotation;
using Content.Shared.Standing;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared.Buckle;

public abstract partial class SharedBuckleSystem : EntitySystem
{
    [Dependency] IGameTiming _gameTiming = default!;
    [Dependency] ISharedAdminLogManager _adminLogger = default!;
    [Dependency] ISharedPlayerManager _playerManager = default!;

    [Dependency] protected ActionBlockerSystem ActionBlocker = default!;
    [Dependency] protected SharedAppearanceSystem Appearance = default!;

    [Dependency] AlertsSystem _alerts = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] SharedInteractionSystem _interaction = default!;
    [Dependency] SharedJointSystem _joints = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] StandingStateSystem _standing = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedRotationVisualsSystem _rotationVisuals = default!;
    [Dependency] SharedDoAfterSystem _doAfter = default!;

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();

        UpdatesAfter.Add(typeof(SharedInteractionSystem));
        UpdatesAfter.Add(typeof(SharedInputSystem));

        InitializeBuckle();
        InitializeStrap();
        InitializeInteraction();
    }
}