// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Goobstation.Client.Cinematic;

[CVarDefs]
public sealed partial class CinematicCVars
{
    private const CVar F = CVar.CLIENTONLY | CVar.ARCHIVE;

    public static readonly CVarDef<bool> Enabled = CVarDef.Create("cinematic.enabled", true, F);
    public static readonly CVarDef<float> Bloom = CVarDef.Create("cinematic.bloom_amount", 0.65f, F);
    public static readonly CVarDef<float> BloomThreshold = CVarDef.Create("cinematic.bloom_knee", 0.52f, F);
    public static readonly CVarDef<float> Halation = CVarDef.Create("cinematic.halation", 0.35f, F);
    public static readonly CVarDef<float> Relief = CVarDef.Create("cinematic.relief", 0.35f, F);
    public static readonly CVarDef<float> Crevice = CVarDef.Create("cinematic.crevice", 0.35f, F);
    public static readonly CVarDef<float> Tonemap = CVarDef.Create("cinematic.tonemap", 0.8f, F);
    public static readonly CVarDef<float> ColdShadows = CVarDef.Create("cinematic.cold_shadows", 0.65f, F);
    public static readonly CVarDef<float> Vignette = CVarDef.Create("cinematic.vignette_amount", 0.22f, F);
}