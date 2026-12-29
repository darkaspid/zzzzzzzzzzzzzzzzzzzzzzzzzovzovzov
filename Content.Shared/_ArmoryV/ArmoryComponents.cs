// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared._ArmoryV;

/// <summary>Overrides the damage (and armor penetration) of projectiles fired by this gun.</summary>
[RegisterComponent]
public sealed partial class ArmoryBallisticsComponent : Component
{
    [DataField(required: true)]
    public DamageSpecifier Damage = new();
}

/// <summary>Every shot drains the power cell in the gun's PowerCellSlot.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArmoryCapacitorComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Cost = 30f;
}

/// <summary>Switchable acceleration modes of a magnetic rifle.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArmoryModesComponent : Component
{
    [DataField(required: true)]
    public List<ArmoryMode> Modes = new();

    [DataField, AutoNetworkedField]
    public int Current = 1;
}

[DataDefinition]
public sealed partial class ArmoryMode
{
    [DataField(required: true)] public LocId Name;
    [DataField(required: true)] public DamageSpecifier Damage = new();
    [DataField(required: true)] public float FireRate;
    [DataField(required: true)] public float Cost;
    [DataField] public SoundSpecifier? Sound;
}

/// <summary>Bipod: deploys automatically while the shooter is lying down.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ArmoryBipodComponent : Component
{
    [DataField] public float SpreadMultiplier = 0.4f;
    [DataField] public float RecoilMultiplier = 0.4f;
    [DataField, AutoNetworkedField] public bool Deployed;
}

/// <summary>Projectile disables electronics where it hits.</summary>
[RegisterComponent]
public sealed partial class ArmoryEmpOnHitComponent : Component
{
    [DataField] public float Range = 0.4f;
    [DataField] public float Energy = 150f;
    [DataField] public TimeSpan Duration = TimeSpan.FromSeconds(4);
}
