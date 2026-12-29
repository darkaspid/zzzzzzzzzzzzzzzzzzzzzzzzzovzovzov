// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.SoftSim;

/// <summary>Server to client: tiles near the player where air is moving. Grid-local, length 0..1.</summary>
[Serializable, NetSerializable]
public sealed class SoftSimWindEvent(List<SoftSimWindSample> samples) : EntityEventArgs
{
    public readonly List<SoftSimWindSample> Samples = samples;
}

[Serializable, NetSerializable]
public readonly record struct SoftSimWindSample(NetEntity Grid, Vector2i Tile, Vector2 Wind);
