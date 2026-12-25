using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Goobstation.PhaseBlade;

public sealed class PhaseBladeOverlay : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    private readonly PhaseBladeTrailSystem _system;
    private readonly IEntityManager _ent;
    private readonly ShaderInstance _unshaded;
    private readonly Vector2[] _quad = new Vector2[6];

    private static readonly Color Outer = Color.FromHex("#6a2cff");
    private static readonly Color Mid = Color.FromHex("#a56bff");
    private static readonly Color Core = Color.FromHex("#f3e6ff");
    private static readonly Color Ghost = Color.FromHex("#9b5cff");

    public PhaseBladeOverlay(PhaseBladeTrailSystem system, IEntityManager ent, IPrototypeManager proto)
    {
        ZIndex = (int) DrawDepth.Effects;
        _system = system;
        _ent = ent;
        _unshaded = proto.Index<ShaderPrototype>("unshaded").Instance();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;
        var now = _system.Now;
        var eyeRot = args.Viewport.Eye?.Rotation ?? Angle.Zero;

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_unshaded);

        foreach (var buffer in _system.Buffers)
        {
            if (buffer.Map != args.MapId || buffer.Points.Count < 2)
                continue;

            // Три прохода: широкое свечение, тело и белая сердцевина.
            Ribbon(handle, buffer, now, buffer.Width * 2.2f, Outer, 0.3f);
            Ribbon(handle, buffer, now, buffer.Width, Mid, 0.8f);
            Ribbon(handle, buffer, now, buffer.Width * 0.38f, Core, 0.95f);
        }

        // Послеобразы рисуем тем же спрайтом игрока, окрашенным в фиолетовый.
        foreach (var ghost in _system.Ghosts)
        {
            if (!_ent.TryGetComponent(ghost.User, out SpriteComponent? sprite))
                continue;

            var life = (now - ghost.Born) / ghost.Life;
            if (life >= 1f)
                continue;

            var direction = (ghost.Rot + eyeRot).GetCardinalDir();
            var original = sprite.Color;
            sprite.Color = Ghost.WithAlpha(0.55f * (1f - life));
            sprite.Render(handle, eyeRot, ghost.Rot, direction, ghost.Pos);
            sprite.Color = original;
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }

    private void Ribbon(DrawingHandleWorld handle, TrailBuffer buffer, float now, float width, Color color, float alphaScale)
    {
        var pts = buffer.Points;
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var a = pts[i];
            var b = pts[i + 1];
            var fa = Math.Clamp(1f - (now - a.Time) / buffer.Life, 0f, 1f);
            var fb = Math.Clamp(1f - (now - b.Time) / buffer.Life, 0f, 1f);
            if (fa <= 0f && fb <= 0f)
                continue;

            var dir = b.Pos - a.Pos;
            var length = dir.Length();
            if (length < 0.0001f)
                continue;

            var normal = new Vector2(-dir.Y, dir.X) / length;
            var wa = width * fa * 0.5f;
            var wb = width * fb * 0.5f;

            _quad[0] = a.Pos + normal * wa;
            _quad[1] = a.Pos - normal * wa;
            _quad[2] = b.Pos + normal * wb;
            _quad[3] = a.Pos - normal * wa;
            _quad[4] = b.Pos - normal * wb;
            _quad[5] = b.Pos + normal * wb;

            var alpha = MathF.Pow((fa + fb) * 0.5f, 1.4f) * alphaScale;
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, _quad, color.WithAlpha(alpha));
        }
    }
}
