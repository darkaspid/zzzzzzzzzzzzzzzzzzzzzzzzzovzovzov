// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Containers;

namespace Content.Goobstation.Shared.PipeCrawl;

/// <summary>
/// Invisible entity that carries a crawler. It is parented to the grid, never to the pipe,
/// so destroying a pipe can not delete whoever is inside it.
/// </summary>
[RegisterComponent]
public sealed partial class PipeCrawlHolderComponent : Component
{
    public const string ContainerId = "pipe_crawler";

    [ViewVariables]
    public ContainerSlot Slot = default!;

    [ViewVariables]
    public EntityUid CurrentPipe;

    [ViewVariables]
    public EntityUid? NextPipe;

    [ViewVariables]
    public PipeCrawlNetwork Network;

    [ViewVariables]
    public float Progress;

    [ViewVariables]
    public float StepTime = 0.35f;

    /// <summary>
    /// True once movement keys were released (or changed). Required to climb out,
    /// so that holding a key while reaching a hole does not throw the crawler out.
    /// </summary>
    [ViewVariables]
    public bool ExitArmed;

    public Direction LastInput = Direction.Invalid;

    public Direction Heading = Direction.Invalid;

    public int Steps;

    /// <summary>Set when we turned on the vent crawler flag and have to turn it off again.</summary>
    public bool SetVentFlag;
}

public enum PipeCrawlNetwork : byte
{
    Atmos,
    Disposal,
}
