// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.SoftSim.Core;
using Robust.Client.Graphics;

namespace Content.Goobstation.Client.SoftSim;

[RegisterComponent]
public sealed partial class SoftSimVisualComponent : Component
{
    public SoftSimKind Kind;
    public SoftSimMotion Motion;
    public readonly SoftLattice Lattice = new();
    public readonly Vector2[] Resolved = new Vector2[SoftLattice.Count];
    public ShaderInstance? Shader;
    public bool Applied;
    public bool WasInAir;
    public float Lift;
}
