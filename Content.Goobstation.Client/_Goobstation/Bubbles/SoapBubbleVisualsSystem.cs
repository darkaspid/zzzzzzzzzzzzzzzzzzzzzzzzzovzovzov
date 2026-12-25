using System.Numerics;
using Content.Shared._Goobstation.Bubbles;
using Robust.Client.GameObjects;
using Robust.Shared.Timing;

namespace Content.Client._Goobstation.Bubbles;

/// <summary>
///     Purely cosmetic: lazy bobbing along a Lissajous path plus the surface-tension
///     oscillation of a real bubble (width and height wobble in anti-phase).
/// </summary>
public sealed partial class SoapBubbleVisualsSystem : EntitySystem
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SpriteSystem _sprite = default!;

    public override void FrameUpdate(float frameTime)
    {
        var t = (float) _timing.RealTime.TotalSeconds;
        var query = EntityQueryEnumerator<SoapBubbleComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out var bubble, out var sprite))
        {
            var p = bubble.WobblePhase;
            var offset = new Vector2(
                MathF.Sin(t * 1.7f + p) * bubble.BobAmount * 0.6f,
                MathF.Sin(t * 2.3f + p * 1.3f) * bubble.BobAmount);

            var w = MathF.Sin(t * 6.5f + p) * bubble.WobbleAmount;

            _sprite.SetOffset((uid, sprite), offset);
            _sprite.SetScale((uid, sprite), new Vector2(1f + w, 1f - w));
        }
    }
}
