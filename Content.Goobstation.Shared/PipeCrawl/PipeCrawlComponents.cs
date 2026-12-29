// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Goobstation.Shared.PipeCrawl;

/// <summary>
/// A pipe that can be cut open with a welder and crawled through.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PipeCrawlAccessComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Breached;

    [DataField]
    public float BreachTime = 6f;

    [DataField]
    public float SealTime = 4f;

    [DataField]
    public float FuelCost = 3f;

    /// <summary>Share of the pipe net gas that escapes through the hole each second.</summary>
    [DataField]
    public float LeakRatio = 0.02f;

    /// <summary>Chance for passing disposals contents to fall out of the hole.</summary>
    [DataField]
    public float SpillChance = 0.35f;

    [DataField]
    public SoundSpecifier KnockSound = new SoundPathSpecifier("/Audio/Effects/clang.ogg");

    /// <summary>Last disposals holder that already rolled for a spill here.</summary>
    [ViewVariables]
    public EntityUid? LastSpillRoll;
}

/// <summary>
/// Added to a mob while it is inside the pipes.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PipeCrawlingComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid Holder;
}
