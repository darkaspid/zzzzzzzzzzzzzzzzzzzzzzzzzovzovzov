using System.Linq;
using System.Numerics;
using Content.Shared._Goobstation.PhaseBlade;
using Content.Shared.Hands.Components;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Goobstation.PhaseBlade;

public readonly record struct TrailPoint(Vector2 Pos, float Time);

/// <summary>Лента следа. Каждый клинок (и каждый его конец) ведёт свою ленту.</summary>
public sealed class TrailBuffer
{
    public readonly List<TrailPoint> Points = new();
    public MapId Map;
    public float Life = 0.5f;
    public float Width = 0.3f;
}

public sealed class GhostImage
{
    public EntityUid User;
    public Vector2 Pos;
    public Angle Rot;
    public float Born;
    public float Life;
}

/// <summary>
/// Трейлы идут от самих клинков: от острия в руке и от обоих концов летящего клинка.
/// Плюс послеобразы и полоса рывка.
/// </summary>
public sealed class PhaseBladeTrailSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    private readonly Dictionary<(EntityUid, int), TrailBuffer> _buffers = new();
    private readonly List<TrailBuffer> _oneShots = new();
    private readonly List<(EntityUid, int)> _dead = new();
    private readonly Dictionary<EntityUid, SquashState> _squash = new();

    public readonly List<GhostImage> Ghosts = new();

    public IEnumerable<TrailBuffer> Buffers => _buffers.Values.Concat(_oneShots);
    public float Now => (float) _timing.RealTime.TotalSeconds;

    private sealed class SquashState
    {
        public float Born;
        public Vector2 Scale;
        public Color Color;
    }

    public override void Initialize()
    {
        base.Initialize();
        _overlay.AddOverlay(new PhaseBladeOverlay(this, EntityManager, _proto));
        SubscribeNetworkEvent<PhaseBladeBlinkVisualEvent>(OnBlinkVisual);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlay.RemoveOverlay<PhaseBladeOverlay>();
    }

    private void OnBlinkVisual(PhaseBladeBlinkVisualEvent ev)
    {
        var user = GetEntity(ev.User);
        var now = Now;
        var delta = ev.To - ev.From;
        var map = Exists(user) ? Transform(user).MapID : MapId.Nullspace;
        var rot = delta.LengthSquared() > 0.01f ? delta.ToWorldAngle() : Angle.Zero;

        // Послеобразы вдоль пути: ближайшие к старту исчезают быстрее.
        for (var i = 0; i < 6; i++)
        {
            var t = i / 6f;
            Ghosts.Add(new GhostImage
            {
                User = user, Pos = ev.From + delta * t, Rot = rot, Born = now, Life = 0.22f + 0.3f * t
            });
        }

        // Полоса-разрез между точками.
        var streak = new TrailBuffer { Map = map, Life = 0.35f, Width = 0.55f };
        for (var i = 0; i <= 10; i++)
            streak.Points.Add(new TrailPoint(ev.From + delta * (i / 10f), now - (1f - i / 10f) * 0.1f));
        _oneShots.Add(streak);

        // Сплющивание игрока при прилёте.
        if (TryComp<SpriteComponent>(user, out var sprite) && !_squash.ContainsKey(user))
            _squash[user] = new SquashState { Born = now, Scale = sprite.Scale, Color = sprite.Color };
        else if (_squash.TryGetValue(user, out var state))
            state.Born = now;
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = Now;
        var eyeRot = _eye.CurrentEye.Rotation;

        TrackHeld(now, eyeRot);
        TrackFlying(now);
        Prune(now);
        UpdateSquash(now);
    }

    private void TrackHeld(float now, Angle eyeRot)
    {
        var query = EntityQueryEnumerator<PhaseBladeComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var xform, out var meta))
        {
            if (!TryComp<ItemToggleComponent>(uid, out var toggle) || !toggle.Activated
                || !_container.TryGetContainingContainer((uid, xform, meta), out var container)
                || !HasComp<HandsComponent>(container.Owner))
                continue;

            var holder = container.Owner;
            var cid = container.ID;
            var left = cid.Contains("left", StringComparison.OrdinalIgnoreCase);
            var dir = (_transform.GetWorldRotation(holder) + eyeRot).GetCardinalDir();

            // Индекс в таблице (S,N,E,W). Левая рука зеркальна, а E/W меняются местами.
            var index = dir switch
            {
                Direction.South => 0,
                Direction.North => 1,
                Direction.East => left ? 3 : 2,
                _ => left ? 2 : 3,
            };
            var offset = PhaseBladeTips.Right[index];
            if (left)
                offset.X = -offset.X;

            var world = _transform.GetWorldPosition(holder) + eyeRot.RotateVec(offset);
            Append((uid, 0), world, _transform.GetMapCoordinates(holder).MapId, now, 0.45f, 0.26f);
        }
    }

    private void TrackFlying(float now)
    {
        var query = EntityQueryEnumerator<PhaseBladeFlyingComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var flying, out var sprite, out var xform))
        {
            var center = _transform.GetWorldPosition(xform);
            // Ось клинка в спрайте идёт от рукояти (низ-лево) к острию (верх-право).
            var axis = new Angle(sprite.Rotation).RotateVec(new Vector2(0.7071f, 0.7071f));
            Append((uid, 0), center + axis * 0.62f, xform.MapID, now, flying.TrailLifetime, 0.42f);
            Append((uid, 1), center - axis * 0.3f, xform.MapID, now, flying.TrailLifetime * 0.8f, 0.24f);
        }
    }

    private void Append((EntityUid, int) key, Vector2 pos, MapId map, float now, float life, float width)
    {
        if (!_buffers.TryGetValue(key, out var buffer))
            _buffers[key] = buffer = new TrailBuffer();

        buffer.Map = map;
        buffer.Life = life;
        buffer.Width = width;

        if (buffer.Points.Count > 0)
        {
            var last = buffer.Points[^1].Pos;
            var distance = Vector2.Distance(last, pos);
            if (distance < 0.025f)
                return;

            if (distance > 3f) // телепорт: не тянем ленту через всю комнату
                buffer.Points.Clear();
        }

        buffer.Points.Add(new TrailPoint(pos, now));
    }

    private void Prune(float now)
    {
        _dead.Clear();
        foreach (var (key, buffer) in _buffers)
        {
            buffer.Points.RemoveAll(p => now - p.Time > buffer.Life);
            if (buffer.Points.Count == 0 && !Exists(key.Item1))
                _dead.Add(key);
        }

        foreach (var key in _dead)
            _buffers.Remove(key);

        _oneShots.RemoveAll(b => b.Points.Count == 0 || now - b.Points[^1].Time > b.Life);
        Ghosts.RemoveAll(g => now - g.Born > g.Life);
    }

    private void UpdateSquash(float now)
    {
        if (_squash.Count == 0)
            return;

        _dead.Clear();
        foreach (var (user, state) in _squash)
        {
            if (!TryComp<SpriteComponent>(user, out var sprite))
            {
                _dead.Add((user, 0));
                continue;
            }

            var t = (now - state.Born) / 0.34f;
            if (t >= 1f)
            {
                _sprite.SetScale((user, sprite), state.Scale);
                _sprite.SetColor((user, sprite), state.Color);
                _dead.Add((user, 0));
                continue;
            }

            // Приземление: вытягивание по вертикали, перелёт в обратную сторону, возврат.
            var squash = MathF.Sin(t * MathF.PI * 2.2f) * (1f - t) * 0.45f;
            _sprite.SetScale((user, sprite), new Vector2(state.Scale.X * (1f - squash * 0.8f), state.Scale.Y * (1f + squash)));
            var flash = (1f - t) * (1f - t);
            _sprite.SetColor((user, sprite), Color.InterpolateBetween(state.Color, new Color(0.7f, 0.5f, 1f, state.Color.A), flash));
        }

        foreach (var (user, _) in _dead)
            _squash.Remove(user);
    }
}
