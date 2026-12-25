// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server.Wires;
using Content.Shared._Goobstation.Trigger;
using Content.Shared.Wires;

namespace Content.Server._Goobstation.Trigger;

public sealed partial class ExplosiveDisarmWireAction : ComponentWireAction<ExplosiveDeviceComponent>
{
    public override Color Color { get; set; } = Color.Green;
    public override string Name { get; set; } = "wire-name-explosive-disarm";
    public override object? StatusKey => null;

    public override StatusLightState? GetLightState(Wire wire, ExplosiveDeviceComponent comp)
        => comp.Armed ? StatusLightState.BlinkingFast : StatusLightState.Off;

    public override bool Cut(EntityUid user, Wire wire, ExplosiveDeviceComponent comp)
    {
        EntityManager.System<ExplosiveDeviceSystem>().ForceDisarm(wire.Owner, user);
        return true;
    }

    public override bool Mend(EntityUid user, Wire wire, ExplosiveDeviceComponent comp) => true;

    public override void Pulse(EntityUid user, Wire wire, ExplosiveDeviceComponent comp)
    {
        if (comp.Armed)
            EntityManager.System<ExplosiveDeviceSystem>().ForceDetonate(wire.Owner, user);
    }
}

public sealed partial class ExplosiveDetonateWireAction : ComponentWireAction<ExplosiveDeviceComponent>
{
    public override Color Color { get; set; } = Color.Red;
    public override string Name { get; set; } = "wire-name-explosive-detonate";
    public override object? StatusKey => null;

    public override StatusLightState? GetLightState(Wire wire, ExplosiveDeviceComponent comp)
        => comp.Armed ? StatusLightState.On : StatusLightState.Off;

    public override bool Cut(EntityUid user, Wire wire, ExplosiveDeviceComponent comp)
    {
        if (comp.Armed)
            EntityManager.System<ExplosiveDeviceSystem>().ForceDetonate(wire.Owner, user);
        return true;
    }

    public override bool Mend(EntityUid user, Wire wire, ExplosiveDeviceComponent comp) => true;

    public override void Pulse(EntityUid user, Wire wire, ExplosiveDeviceComponent comp)
    {
        if (comp.Armed)
            EntityManager.System<ExplosiveDeviceSystem>().ForceDetonate(wire.Owner, user);
    }
}