// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Shared.Movement.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Serialization;

namespace Content.Shared._Goob.FirstPerson;

/// <summary>Sent by the client so that WASD stays relative to where the player looks.</summary>
[Serializable, NetSerializable]
public sealed partial class FirstPersonYawEvent(Angle yaw) : EntityEventArgs
{
    public Angle Yaw = yaw;
}

public sealed partial class SharedFirstPersonSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeAllEvent<FirstPersonYawEvent>(OnYaw);
    }

    private void OnYaw(FirstPersonYawEvent ev, EntitySessionEventArgs args)
    {
        if (!_cfg.GetCVar(FirstPersonCVars.Allowed)
            || args.SenderSession.AttachedEntity is not { } uid
            || !TryComp(uid, out InputMoverComponent? mover)
            || !double.IsFinite(ev.Yaw.Theta))
            return;

        var yaw = ev.Yaw.Reduced();
        mover.TargetRelativeRotation = yaw;
        mover.RelativeRotation = yaw;
        Dirty(uid, mover);
    }
}
