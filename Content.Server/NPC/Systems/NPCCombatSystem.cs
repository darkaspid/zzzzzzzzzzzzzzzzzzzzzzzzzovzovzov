// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Interaction;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.NPC.Systems;

/// <summary>
/// Handles combat for NPCs.
/// </summary>
public sealed partial class NPCCombatSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedMapSystem _mapSystem = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] GunSystem _gun = default!;
    [Dependency] InteractionSystem _interaction = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] NPCSteeringSystem _steering = default!;
    [Dependency] SharedMeleeWeaponSystem _melee = default!;
    [Dependency] SharedTransformSystem _transform = default!;

    /// <summary>
    /// If disabled we'll move into range but not attack.
    /// </summary>
    public bool Enabled = true;

    public override void Initialize()
    {
        base.Initialize();
        InitializeMelee();
        InitializeRanged();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateMelee(frameTime);
        UpdateRanged(frameTime);
    }
}