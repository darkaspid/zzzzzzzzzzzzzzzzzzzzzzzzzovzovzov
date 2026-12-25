// SPDX-License-Identifier: MIT

using Content.Server.Administration.Logs;
using Content.Server.Chat.Managers;
using Content.Server.Projectiles;
using Content.Server.Machines.EntitySystems;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;

namespace Content.Server.ParticleAccelerator.EntitySystems;

public sealed partial class ParticleAcceleratorSystem : EntitySystem
{
    [Dependency] IAdminLogManager _adminLogger = default!;
    [Dependency] IGameTiming _gameTiming = default!;
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IChatManager _chat = default!;
    [Dependency] ProjectileSystem _projectileSystem = default!;
    [Dependency] SharedAppearanceSystem _appearanceSystem = default!;
    [Dependency] SharedPhysicsSystem _physicsSystem = default!;
    [Dependency] SharedTransformSystem _transformSystem = default!;
    [Dependency] UserInterfaceSystem _uiSystem = default!;
    [Dependency] MultipartMachineSystem _multipartMachine = default!;

    public override void Initialize()
    {
        base.Initialize();
        InitializeControlBoxSystem();
        InitializePowerBoxSystem();
    }
}