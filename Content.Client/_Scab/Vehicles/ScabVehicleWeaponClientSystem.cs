using System.Numerics;
using Content.Shared._Scab.Vehicles;
using Content.Shared.CombatMode;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Scab.Vehicles;

/// <summary>Пока игрок сидит в машине, находится в боевом режиме и держит ЛКМ - шлёт серверу точку прицеливания (оружие места решает сервер).</summary>
public sealed partial class ScabVehicleWeaponClientSystem : EntitySystem
{
    [Dependency] private IInputManager _inputManager = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private InputSystem _inputSystem = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedCombatModeSystem _combat = default!;

    private TimeSpan _next;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_timing.IsFirstTimePredicted)
            return;
        if (_player.LocalEntity is not { } local)
            return;

        var vehicle = Transform(local).ParentUid;
        if (!vehicle.IsValid() || !HasComp<ScabVehicleComponent>(vehicle))
            return;
        if (_inputSystem.CmdStates.GetState(EngineKeyFunctions.Use) != BoundKeyState.Down)
            return;
        // Огонь из машины - только в боевом режиме
        if (!_combat.IsInCombatMode(local))
            return;
        if (_timing.CurTime < _next)
            return;

        _next = _timing.CurTime + TimeSpan.FromSeconds(0.04);

        var mouse = _eye.PixelToMap(_inputManager.MouseScreenPosition);
        if (mouse.MapId == MapId.Nullspace)
            return;

        RaiseNetworkEvent(new ScabVehicleFireEvent(GetNetEntity(vehicle), mouse.Position));
    }
}