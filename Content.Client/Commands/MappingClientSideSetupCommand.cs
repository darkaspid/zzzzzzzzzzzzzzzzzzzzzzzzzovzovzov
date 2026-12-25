// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Actions;
using Content.Client.Markers;
using Content.Client.SubFloor;
using Robust.Client.Graphics;
using Robust.Shared.Console;

namespace Content.Client.Commands;

internal sealed partial class MappingClientSideSetupCommand : LocalizedEntityCommands
{
    [Dependency] ILightManager _lightManager = default!;
    [Dependency] ActionsSystem _actionSystem = default!;
    [Dependency] MarkerSystem _markerSystem = default!;
    [Dependency] SubFloorHideSystem _subfloorSystem = default!;

    public override string Command => "mappingclientsidesetup";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (_lightManager.LockConsoleAccess)
            return;

        _markerSystem.MarkersVisible = true;
        _lightManager.Enabled = false;
        _subfloorSystem.ShowAll = true;
        _actionSystem.LoadActionAssignments("/mapping_actions.yml", false);
    }
}
