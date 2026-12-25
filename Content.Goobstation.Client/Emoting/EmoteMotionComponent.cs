// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;

namespace Content.Goobstation.Client.Emoting;

/// <summary>
///     Client-only runtime state of a running procedural emote motion. Stores the sprite's resting values
///     so animations compose with species scale / offsets, and so everything is restored exactly afterwards.
/// </summary>
[RegisterComponent]
public sealed partial class EmoteMotionComponent : Component
{
    public MotionDef Def = default!;
    public MotionContext Context;
    public TimeSpan Start;
    public float Duration;
    public bool InterruptOnMove;

    public Vector2 BaseOffset;
    public Vector2 BaseScale = Vector2.One;
    public Angle BaseRotation;
    public Angle BaseLocalRotation;
}
