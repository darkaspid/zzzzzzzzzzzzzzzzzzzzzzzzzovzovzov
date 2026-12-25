// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Configuration;

namespace Content.Shared._Goob.FirstPerson;

[CVarDefs]
public sealed class FirstPersonCVars
{
    /// <summary>Whether the server allows the experimental first person mode.</summary>
    public static readonly CVarDef<bool> Allowed =
        CVarDef.Create("fpv.allowed", true, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<bool> Active =
        CVarDef.Create("fpv.active", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Horizontal field of view in degrees.</summary>
    public static readonly CVarDef<float> Fov =
        CVarDef.Create("fpv.fov", 90f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>View distance in tiles.</summary>
    public static readonly CVarDef<int> Distance =
        CVarDef.Create("fpv.distance", 10, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Turn speed with arrow keys, degrees per second.</summary>
    public static readonly CVarDef<float> TurnSpeed =
        CVarDef.Create("fpv.turn_speed", 150f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Middle mouse drag sensitivity, degrees per pixel.</summary>
    public static readonly CVarDef<float> Sensitivity =
        CVarDef.Create("fpv.sensitivity", 0.3f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
