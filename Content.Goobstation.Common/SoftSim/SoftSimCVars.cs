// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Goobstation.Common.SoftSim;

[CVarDefs]
public sealed partial class SoftSimCVars
{
    public static readonly CVarDef<bool> Visuals =
        CVarDef.Create("softsim.visuals", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Cloth =
        CVarDef.Create("softsim.cloth", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Cables =
        CVarDef.Create("softsim.cables", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Wind =
        CVarDef.Create("softsim.wind", true, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Kick =
        CVarDef.Create("softsim.kick_items", true, CVar.SERVERONLY);

    public static readonly CVarDef<bool> Bounce =
        CVarDef.Create("softsim.bounce", true, CVar.SERVERONLY);

    public static readonly CVarDef<bool> MassFriction =
        CVarDef.Create("softsim.mass_friction", true, CVar.SERVER | CVar.REPLICATED);
}
