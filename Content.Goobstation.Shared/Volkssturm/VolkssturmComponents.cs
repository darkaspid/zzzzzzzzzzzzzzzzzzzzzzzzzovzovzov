// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;
using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.Volkssturm;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class VolkssturmCarriageComponent : Component
{
    // Armour: multiplier for incoming damage by hit direction.
    [DataField] public float FrontArmor = 0.4f;
    [DataField] public float SideArmor = 0.8f;
    [DataField] public float RearArmor = 1.2f;
    [DataField] public float FrontHalfAngle = 60f;
    [DataField] public float RearHalfAngle = 50f;
    /// <summary>Share of a frontal hit on the driver that the gun shield soaks.</summary>
    [DataField] public float DriverCover = 0.5f;

    // Autocannon.
    [DataField] public float CannonHalfAngle = 65f;
    [DataField] public float HeatPerShot = 9f;
    [DataField] public float CoolingRate = 8f;
    [DataField] public float MaxHeat = 100f;
    [DataField] public float RecoverHeat = 35f;
    [DataField, AutoNetworkedField] public float Heat;
    [DataField, AutoNetworkedField] public TimeSpan HeatUpdated;
    [DataField, AutoNetworkedField] public bool Overheated;
    [DataField] public TimeSpan BraceTime = TimeSpan.FromSeconds(0.6);
    [DataField, AutoNetworkedField] public TimeSpan BracedUntil;
    [DataField, AutoNetworkedField] public bool Braced;
    [DataField] public float BraceSpeed = 0.4f;

    // Motor.
    [DataField] public float MaxFuel = 300f;
    [DataField, AutoNetworkedField] public float Fuel = 300f;
    [DataField] public float IdleBurn = 0.1f;
    /// <summary>Speed multiplier when the driver has to crank the wheels by hand.</summary>
    [DataField] public float DrySpeed = 0.3f;
    [DataField] public SoundSpecifier RefuelSound = new SoundPathSpecifier("/Audio/Effects/refill.ogg");

    // Panzerfaust.
    [DataField] public string FaustSlot = "faust_tube";
    [DataField] public EntProtoId FaustAction = "ActionVolkssturmFaust";
    [DataField] public EntityUid? FaustActionEntity;
    [DataField] public EntProtoId FaustProjectile = "ProjectileVolkssturmFaust";
    [DataField] public EntProtoId SpentTube = "VolkssturmFaustSpent";
    [DataField] public EntProtoId BackblastEffect = "EffectVolkssturmBackblast";
    [DataField] public float FaustSpeed = 18f;
    [DataField] public float FaustHalfAngle = 45f;
    [DataField] public float BackblastRange = 2.5f;
    [DataField] public float BackblastHalfAngle = 35f;
    [DataField] public DamageSpecifier BackblastDamage = new();
    [DataField] public SoundSpecifier FaustSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/rpgfire.ogg");
}

/// <summary>Added to whoever sits in the carriage.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class VolkssturmGunnerComponent : Component
{
    [DataField, AutoNetworkedField] public EntityUid Carriage;
}

[RegisterComponent]
public sealed partial class VolkssturmFuelCanComponent : Component
{
    [DataField] public float Fuel = 300f;
}

public sealed partial class VolkssturmFaustActionEvent : WorldTargetActionEvent;

[Serializable, NetSerializable]
public enum VolkssturmVisuals : byte
{
    Faust,
    Hot,
}
