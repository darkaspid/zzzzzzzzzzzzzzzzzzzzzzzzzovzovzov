using Content.Shared._Goobstation.ZLevels;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ZLevels;

/// <summary>Лестница = триггер-фикстура. Скорость сохраняется, тащимый предмет/тело идёт следом.</summary>
public sealed partial class ZStairsSystem : EntitySystem
{
    [Dependency] ZLevelSystem _z = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] IGameTiming _timing = default!;

    private static readonly SoundSpecifier Step = new SoundPathSpecifier("/Audio/Effects/Footsteps/catwalk1.ogg");
    private readonly Dictionary<EntityUid, TimeSpan> _cd = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<ZStairsComponent, StartCollideEvent>(OnCollide);
    }

    private void OnCollide(EntityUid uid, ZStairsComponent stairs, ref StartCollideEvent args)
    {
        var who = args.OtherEntity;
        var now = _timing.CurTime;
        if (!HasComp<MobStateComponent>(who) || (_cd.TryGetValue(who, out var until) && until > now)) return;

        var xf = Transform(uid);
        if (xf.GridUid is not { } g) return;
        var to = stairs.Direction == ZDirection.Up ? _z.Above(g) : _z.Below(g);
        if (to == null) return;

        var exit = _xform.GetWorldRotation(xf).RotateVec(stairs.ExitOffset);
        var dest = _z.Mirror(g, to.Value, _xform.GetWorldPosition(xf) + exit);

        if (_cd.Count > 128) _cd.Clear();
        _cd[who] = now + TimeSpan.FromSeconds(1);

        _audio.PlayPvs(Step, Transform(who).Coordinates);
        _xform.SetCoordinates(who, dest);
        if (TryComp(who, out PullerComponent? puller) && puller.Pulling is { } pulled)
        {
            _xform.SetCoordinates(pulled, dest);
            _cd[pulled] = now + TimeSpan.FromSeconds(1);
        }
        _audio.PlayPvs(Step, dest);
    }
}