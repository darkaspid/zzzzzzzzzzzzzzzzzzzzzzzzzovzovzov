// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Numerics;
using Content.Shared._Goob.FirstPerson;
using Content.Shared.Movement.Components;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace Content.Client._Goob.FirstPerson;

public sealed partial class FirstPersonSystem : EntitySystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IInputManager _input = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IUserInterfaceManager _ui = default!;
    [Dependency] IGameTiming _timing = default!;

    private Angle _yaw;
    private Angle _sentYaw;
    private EntityUid? _controlled;
    private EntityUid? _relative;
    private bool _toggleHeld;
    private float? _lastMouseX;
    private float? _lastMouseY;
    private TimeSpan _nextSend;

    public float Pitch { get; private set; }
    public float ViewportWidth { get; set; }
    public bool FreeCursor => _ui.KeyboardFocused != null || _input.IsKeyDown(Keyboard.Key.Alt);
    public bool Active => _cfg.GetCVar(FirstPersonCVars.Active) && _cfg.GetCVar(FirstPersonCVars.Allowed);

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var typing = _ui.KeyboardFocused != null;
        var toggle = !typing && _input.IsKeyDown(Keyboard.Key.F12);
        if (toggle && !_toggleHeld)
            Toggle();
        _toggleHeld = toggle;

        if (!Active || _player.LocalEntity is not { } uid || !TryComp(uid, out InputMoverComponent? mover))
        {
            _controlled = null;
            _lastMouseX = null;
            _lastMouseY = null;
            return;
        }

        if (_controlled != uid || _relative != mover.RelativeEntity)
        {
            _controlled = uid;
            _relative = mover.RelativeEntity;
            _yaw = mover.RelativeRotation;
            _sentYaw = _yaw;
        }

        var turn = 0f;
        var speed = _cfg.GetCVar(FirstPersonCVars.TurnSpeed) * frameTime;

        if (!typing)
        {
            if (_input.IsKeyDown(Keyboard.Key.Left))
                turn += speed;
            if (_input.IsKeyDown(Keyboard.Key.Right))
                turn -= speed;
            if (_input.IsKeyDown(Keyboard.Key.Up))
                Pitch += frameTime;
            if (_input.IsKeyDown(Keyboard.Key.Down))
                Pitch -= frameTime;
        }

        if (!FreeCursor)
        {
            var pos = _input.MouseScreenPosition;
            var sens = _cfg.GetCVar(FirstPersonCVars.Sensitivity);
            if (_lastMouseX is { } lastX)
                turn -= (pos.X - lastX) * sens;
            if (_lastMouseY is { } lastY)
                Pitch -= (pos.Y - lastY) * sens * 0.005f;
            _lastMouseX = pos.X;
            _lastMouseY = pos.Y;
        }
        else
        {
            _lastMouseX = null;
            _lastMouseY = null;
        }

        Pitch = Math.Clamp(Pitch, -0.6f, 0.6f);
        _yaw = (_yaw + Angle.FromDegrees(turn)).Reduced();

        mover.TargetRelativeRotation = _yaw;
        mover.RelativeRotation = _yaw;

        if (_yaw.EqualsApprox(_sentYaw, 0.001) || _timing.RealTime < _nextSend)
            return;

        _nextSend = _timing.RealTime + TimeSpan.FromSeconds(0.05);
        _sentYaw = _yaw;
        RaisePredictiveEvent(new FirstPersonYawEvent(_yaw));
    }

    public Vector2 GetForward(Robust.Shared.Graphics.IEye eye)
    {
        return (-eye.Rotation).RotateVec(Vector2.UnitY);
    }

    public void Toggle()
    {
        var value = !_cfg.GetCVar(FirstPersonCVars.Active);
        _cfg.SetCVar(FirstPersonCVars.Active, value);
        _cfg.SaveToFile();
        _controlled = null;
        _lastMouseX = null;
        _lastMouseY = null;
        Pitch = 0;
    }
}

public sealed partial class FirstPersonCommand : LocalizedCommands
{
    [Dependency] IEntityManager _entities = default!;

    public override string Command => "fpv";
    public override string Description => "Toggles the experimental first person view (also F12).";
    public override string Help => "fpv";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var system = _entities.System<FirstPersonSystem>();
        system.Toggle();
        shell.WriteLine($"First person: {system.Active}");
    }
}
