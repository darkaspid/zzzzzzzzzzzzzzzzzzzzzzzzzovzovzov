// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Goobstation.Client.Ragdoll;

/// <summary>Client-only runtime state. Never networked, never saved.</summary>
[RegisterComponent]
public sealed partial class ActiveRagdollComponent : Component
{
    public RagdollBody Body = default!;
    public RagdollMesh Mesh = default!;
    public RagdollTail? Tail;
    public RagdollMesh? TailMesh;

    public IRenderTexture? BodyTarget;
    public IRenderTexture? TailBackTarget;
    public IRenderTexture? TailFrontTarget;
    public IRenderTexture? ProbeTarget;

    public Direction Facing;
    public EntityUid Parent;
    public Vector2 LastLocalPosition;

    public float CaptureTimer;
    public bool Captured;
    public bool TailProbed;
    public IRenderTexture? PartsTarget;
    public bool PartsProbed;

    /// <summary>Above zero while blending back into the normal sprite.</summary>
    public float Recovery;
    public float RecoveryAngle;
}
