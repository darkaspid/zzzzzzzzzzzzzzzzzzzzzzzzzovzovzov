#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Input.Binding;
using Robust.Shared.IoC;
using Content.Shared._OSOU.Negotiator;
using Content.Client.Movement.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Electrocution;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tag;
using Content.Shared.Gravity;
using Content.Shared.Medical.SuitSensor;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Chat;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Throwing;
using Content.Shared.Stunnable;
using Content.Shared.Standing;
using Content.Shared.Examine;
using Content.Shared.Audio;
using Content.Shared.Paper;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.CombatMode;
using Content.Shared.Explosion.Components;
using Content.Shared.Power;
using Content.Shared.Wires;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Shared.Input;
using Content.Shared.Eye;

namespace Content.Client._OSOU.Negotiator;

public sealed partial class OsouClientSystem : EntitySystem
{
    [Dependency] IOverlayManager _overlay = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IInputManager _input = default!;
    [Dependency] IEyeManager _eyeMan = default!;
    [Dependency] SharedEyeSystem _eye = default!;
    [Dependency] SharedTransformSystem _xform = default!;

    private OsouVisorOverlay _vis = default!;
    private Vector2 _prevZoom = Vector2.One;
    private bool _zoomApplied;
    private static readonly Vector2 VisorZoom = new(0.45f, 0.45f);

    [Dependency] ContentEyeSystem _contentEye = default!;

    public override void Initialize()
    {
        base.Initialize();
        _vis = new OsouVisorOverlay();
        _overlay.AddOverlay(_vis);
#if OSOU_KEYS
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.OsouZoom, InputCmdHandler.FromDelegate(_ => ZoomPress(), _ => ZoomRelease(), handle: false))
            .Bind(ContentKeyFunctions.OsouMark, InputCmdHandler.FromDelegate(_ => PlaceMark(), handle: false))
            .Bind(ContentKeyFunctions.OsouMarkCycle, InputCmdHandler.FromDelegate(_ => CycleMark(), handle: false))
            .Register<OsouClientSystem>();
#endif
    }

    private void ZoomPress()
    {
        if (_player.LocalEntity is not { } p) return;
        if (!_vis.VisorActive(p)) return;
        if (TryComp<ContentEyeComponent>(p, out var eye))
            _prevZoom = eye.TargetZoom;
        _contentEye.RequestZoom(p, VisorZoom, ignoreLimit: false, scalePvs: true);
        _zoomApplied = true;
    }

    private void ZoomRelease()
    {
        if (!_zoomApplied) return;
        _zoomApplied = false;
        if (_player.LocalEntity is { } p)
            _contentEye.RequestZoom(p, _prevZoom, ignoreLimit: false, scalePvs: true);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay(_vis);
#if OSOU_KEYS
        CommandBinds.Unregister<OsouClientSystem>();
#endif
    }

    private void CycleMark()
    {
        _vis.MarkType = (_vis.MarkType + 1) % Enum.GetValues<OsouMarkType>().Length;
        if (_player.LocalEntity is { } p && _vis.VisorActive(p))
            _ = 0; // тип отображается в метках; при желании можно добавить попап через PopupSystem
    }

    private void PlaceMark()
    {
        if (_player.LocalEntity is not { } p || !_vis.VisorActive(p)) return;
        var map = _eyeMan.PixelToMap(_input.MouseScreenPosition);
        if (map.MapId == Robust.Shared.Map.MapId.Nullspace) return;
        var coords = _xform.ToCoordinates(map);
        RaiseNetworkEvent(new OsouMarkRequestEvent(GetNetCoordinates(coords), (OsouMarkType) _vis.MarkType));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        // если визор сняли/сдох пока зажата клавиша зума — вернуть зум
        if (_zoomApplied && (_player.LocalEntity is not { } p || !_vis.VisorActive(p)))
            ZoomRelease();
    }
}
