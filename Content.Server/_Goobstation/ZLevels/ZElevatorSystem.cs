using Content.Server.Power.EntitySystems;
using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Camera;
using Content.Shared.Doors;
using Content.Shared.Doors.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>
/// Лифт. Состояние хранится ПО ШАХТЕ (корень стопки + shaftId) — две шахты не мешают друг другу.
/// Кабина «находится» на одном этаже (Current): там пол закрыт, на остальных тайл шахты — дыра.
/// Питание на движении: нет тока → таймер стоит; больше 12 с без тока → кабина возвращается на исходный этаж.
/// Двери шахты не откроются, пока кабины нет / она едет. Пассажиры переносятся в ЛОКАЛЬНЫХ координатах грида
/// (поворот учитывается), вместе со всем содержимым (родитель = грид, вложенное едет само).
/// </summary>
public sealed partial class ZElevatorSystem : EntitySystem
{
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] SharedDoorSystem _door = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedCameraRecoilSystem _recoil = default!;
    [Dependency] IRobustRandom _random = default!;

    private sealed partial class Shaft
    {
        public EntityUid Root;
        public string Id = "";
        public EntityUid Current, Origin, Target;
        public ZElevatorState State;
        public float Timer, Unpowered, Rumble;
        public readonly List<EntityUid> Queue = new();
    }

    private static readonly SoundSpecifier Start = new SoundPathSpecifier("/Audio/Machines/machine_switch.ogg");
    private static readonly SoundSpecifier Ding = new SoundPathSpecifier("/Audio/Machines/ping.ogg");
    private static readonly SoundSpecifier Buzz = new SoundPathSpecifier("/Audio/Machines/buzz-sigh.ogg");

    private readonly Dictionary<(EntityUid, string), Shaft> _shafts = new();
    private bool _resync = true;

    public override void Initialize()
    {
        SubscribeLocalEvent<ZElevatorShaftTileComponent, MapInitEvent>((_, _, _) => _resync = true);
        SubscribeLocalEvent<ZElevatorCarComponent, MapInitEvent>((_, _, _) => _resync = true);
        SubscribeLocalEvent<ZElevatorShaftDoorComponent, BeforeDoorOpenedEvent>(OnDoorOpen);
        SubscribeLocalEvent<ZElevatorPanelComponent, InteractHandEvent>(OnHand);
        SubscribeLocalEvent<ZElevatorPanelComponent, GetVerbsEvent<InteractionVerb>>(OnVerbs);
    }

    public override void Update(float frameTime)
    {
        if (_resync) { _resync = false; Resync(); }
        foreach (var s in _shafts.Values) Tick(s, frameTime);
    }

    private void Resync()
    {
        var best = new Dictionary<(EntityUid, string), (int Lvl, EntityUid Grid)>();
        var q = EntityQueryEnumerator<ZElevatorCarComponent, TransformComponent>();
        while (q.MoveNext(out _, out var car, out var xf))
        {
            if (xf.GridUid is not { } g) continue;
            var key = (_z.Chain(g)[0], car.ShaftId);
            var lvl = _z.Level(g);
            if (!best.TryGetValue(key, out var b) || lvl < b.Lvl) best[key] = (lvl, g);
        }
        foreach (var (key, b) in best)
            if (!_shafts.ContainsKey(key)) _shafts[key] = new Shaft { Root = key.Item1, Id = key.Item2, Current = b.Grid };
        foreach (var s in _shafts.Values) SyncTiles(s);
    }

    private void SyncTiles(Shaft s)
    {
        var q = EntityQueryEnumerator<ZElevatorShaftTileComponent, ZOpeningComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var t, out var op, out var xf))
        {
            if (t.ShaftId != s.Id || xf.GridUid is not { } g || _z.Chain(g)[0] != s.Root) continue;
            var hole = g != s.Current;
            if (op.Enabled == hole) continue;
            op.Enabled = hole;
            Dirty(uid, op);
        }
    }

    private bool TryShaft(EntityUid ent, string id, out Shaft s, out EntityUid grid)
    {
        s = default!;
        grid = default;
        if (Transform(ent).GridUid is not { } g) return false;
        grid = g;
        return _shafts.TryGetValue((_z.Chain(g)[0], id), out s!);
    }

    private EntityUid? FindCar(EntityUid grid, string id)
    {
        var q = EntityQueryEnumerator<ZElevatorCarComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var car, out var xf))
            if (car.ShaftId == id && xf.GridUid == grid) return uid;
        return null;
    }

    private bool Powered(Shaft s) => FindCar(s.Current, s.Id) is { } car && _power.IsPowered(car);

    private void SetDoors(EntityUid grid, string id, bool open)
    {
        var q = EntityQueryEnumerator<ZElevatorShaftDoorComponent, TransformComponent>();
        while (q.MoveNext(out var uid, out var d, out var xf))
        {
            if (d.ShaftId != id || xf.GridUid != grid) continue;
            if (open) _door.TryOpen(uid); else _door.TryClose(uid);
        }
    }

    private void OnDoorOpen(EntityUid uid, ZElevatorShaftDoorComponent door, BeforeDoorOpenedEvent args)
    {
        if (!TryShaft(uid, door.ShaftId, out var s, out var g)) return;
        if (s.Current != g || s.State is ZElevatorState.ClosingDoors or ZElevatorState.Moving) args.Cancel();
    }

    // ---------- панели ----------
    private void OnHand(EntityUid uid, ZElevatorPanelComponent panel, InteractHandEvent args)
    {
        if (args.Handled) return;
        args.Handled = true;
        if (!TryShaft(uid, panel.ShaftId, out var s, out var grid)) return;

        if (!panel.InsideCar) { Request(s, grid, args.User); return; }
        var chain = _z.Chain(s.Root);
        Request(s, chain[(chain.IndexOf(s.Current) + 1) % chain.Count], args.User);
    }

    private void OnVerbs(EntityUid uid, ZElevatorPanelComponent panel, GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !TryShaft(uid, panel.ShaftId, out var s, out var grid)) return;
        var user = args.User;
        if (!panel.InsideCar)
        {
            args.Verbs.Add(new InteractionVerb { Text = Loc.GetString("zlevel-elevator-call"), Act = () => Request(s, grid, user) });
            return;
        }
        foreach (var g in _z.Chain(s.Root))
        {
            var target = g;
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString("zlevel-elevator-go", ("n", _z.Level(g))),
                Priority = -_z.Level(g),
                Act = () => Request(s, target, user),
            });
        }
    }

    private void Request(Shaft s, EntityUid target, EntityUid user)
    {
        if (!Powered(s))
        {
            _popup.PopupEntity(Loc.GetString("zlevel-elevator-nopower"), user, user);
            return;
        }
        if (target == s.Current && s.State == ZElevatorState.Idle) { SetDoors(s.Current, s.Id, true); return; }
        if (target == s.Current || s.Queue.Contains(target)) return;
        s.Queue.Add(target);
        if (s.State != ZElevatorState.Idle) _popup.PopupEntity(Loc.GetString("zlevel-elevator-busy"), user, user);
    }

    // ---------- конечный автомат ----------
    private void Tick(Shaft s, float dt)
    {
        switch (s.State)
        {
            case ZElevatorState.Idle:
                if (s.Queue.Count == 0 || !Powered(s)) break;
                var t = s.Queue[0];
                s.Queue.RemoveAt(0);
                if (t == s.Current) { SetDoors(s.Current, s.Id, true); break; }
                s.Origin = s.Current;
                s.Target = t;
                s.State = ZElevatorState.ClosingDoors;
                s.Timer = CarOf(s)?.DoorDelay ?? 1f;
                SetDoors(s.Current, s.Id, false);
                break;

            case ZElevatorState.ClosingDoors:
                s.Timer -= dt;
                if (s.Timer > 0f) break;
                if (!Powered(s)) { s.Timer = 0.5f; break; }
                var dist = Math.Max(1, Math.Abs(_z.Level(s.Target) - _z.Level(s.Current)));
                s.State = ZElevatorState.Moving;
                s.Timer = (CarOf(s)?.SecondsPerLevel ?? 2.5f) * dist;
                s.Unpowered = 0f;
                if (FindCar(s.Current, s.Id) is { } c) _audio.PlayPvs(Start, c);
                break;

            case ZElevatorState.Moving:
                if (!Powered(s))
                {
                    s.Unpowered += dt;
                    if (s.Unpowered > 12f) { s.Target = s.Origin; Arrive(s); } // аварийный возврат
                    break;
                }
                s.Rumble -= dt;
                if (s.Rumble <= 0f) { s.Rumble = 0.45f; Rumble(s); }
                s.Timer -= dt;
                if (s.Timer <= 0f) Arrive(s);
                break;

            case ZElevatorState.OpeningDoors:
                s.Timer -= dt;
                if (s.Timer > 0f) break;
                SetDoors(s.Current, s.Id, true);
                s.State = ZElevatorState.Idle;
                break;
        }
    }

    private ZElevatorCarComponent? CarOf(Shaft s) => FindCar(s.Current, s.Id) is { } c ? Comp<ZElevatorCarComponent>(c) : null;

    private void Rumble(Shaft s)
    {
        if (FindCar(s.Current, s.Id) is not { } car) return;
        foreach (var m in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(car).Coordinates, CarOf(s)?.CabinRadius ?? 1.4f))
            _recoil.KickCamera(m, _random.NextAngle().ToVec() * 0.12f);
    }

    private void Arrive(Shaft s)
    {
        var from = s.Current;
        if (s.Target != from)
        {
            Transfer(s, from, s.Target);
            s.Current = s.Target;
            SyncTiles(s);
        }
        s.State = ZElevatorState.OpeningDoors;
        s.Timer = CarOf(s)?.DoorDelay ?? 1f;
        if (FindCar(s.Current, s.Id) is { } car) _audio.PlayPvs(Ding, car);
    }

    private void Transfer(Shaft s, EntityUid from, EntityUid to)
    {
        if (FindCar(from, s.Id) is not { } car) return;
        var radius = Comp<ZElevatorCarComponent>(car).CabinRadius;
        var cxf = Transform(car);
        var pos = _xform.GetWorldPosition(cxf);

        foreach (var e in _lookup.GetEntitiesInRange(cxf.MapID, pos, radius, LookupFlags.Dynamic | LookupFlags.Sundries))
        {
            var xf = Transform(e);
            // только корневые сущности грида: вложенное (карманы, шкафы) поедет вместе с родителем
            if (xf.ParentUid != from || xf.Anchored || e == car) continue;
            _xform.SetCoordinates(e, _z.Mirror(from, to, _xform.GetWorldPosition(xf)));
        }
    }
}