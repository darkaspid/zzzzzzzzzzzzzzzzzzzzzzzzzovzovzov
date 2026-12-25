// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.CombatMode;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Console;

namespace Content.Client.Weapons.Melee;

public sealed partial class MeleeSpreadCommand : LocalizedEntityCommands
{
    [Dependency] IEyeManager _eyeManager = default!;
    [Dependency] IInputManager _inputManager = default!;
    [Dependency] IOverlayManager _overlay = default!;
    [Dependency] IPlayerManager _playerManager = default!;
    [Dependency] MeleeWeaponSystem _meleeSystem = default!;
    [Dependency] SharedCombatModeSystem _combatSystem = default!;
    [Dependency] SharedTransformSystem _transformSystem = default!;

    public override string Command => "showmeleespread";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (_overlay.RemoveOverlay<MeleeArcOverlay>())
            return;

        _overlay.AddOverlay(new MeleeArcOverlay(
            EntityManager,
            _eyeManager,
            _inputManager,
            _playerManager,
            _meleeSystem,
            _combatSystem,
            _transformSystem));
    }
}