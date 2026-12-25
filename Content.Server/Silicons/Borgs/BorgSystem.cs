// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Managers;
using Content.Server.DeviceNetwork.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Emag.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.Roles;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Trigger.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server.Silicons.Borgs;

/// <inheritdoc/>
public sealed partial class BorgSystem : SharedBorgSystem
{
    [Dependency] IBanManager _banManager = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] DeviceNetworkSystem _deviceNetwork = default!;
    [Dependency] TriggerSystem _trigger = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] SharedBatterySystem _battery = default!;
    [Dependency] EmagSystem _emag = default!;
    [Dependency] MobThresholdSystem _mobThresholdSystem = default!;
    [Dependency] ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] PowerCellSystem _powerCell = default!;

    public static readonly ProtoId<JobPrototype> BorgJobId = "Borg";

    /// <inheritdoc/>
    public override void Initialize()
    {
        base.Initialize();

        InitializeTransponder();
    }

    public override bool CanPlayerBeBorged(ICommonSession session)
    {
        if (_banManager.GetJobBans(session.UserId)?.Contains(BorgJobId) == true)
            return false;

        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        UpdateTransponder(frameTime);
    }
}
