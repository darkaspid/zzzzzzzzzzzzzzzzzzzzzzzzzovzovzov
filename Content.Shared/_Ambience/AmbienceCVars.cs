using Robust.Shared.Configuration;

namespace Content.Shared._Ambience;

/// <summary>Client settings, for example "cvar ambience.shadows false" in the console.</summary>
[CVarDefs]
public sealed class AmbienceCVars
{
    public static readonly CVarDef<bool> Shadows =
        CVarDef.Create("ambience.shadows", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> ShadowStrength =
        CVarDef.Create("ambience.shadows_strength", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Echo =
        CVarDef.Create("ambience.echo", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> EchoStrength =
        CVarDef.Create("ambience.echo_strength", 1f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Horror =
        CVarDef.Create("ambience.horror", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> HorrorStrength =
        CVarDef.Create("ambience.horror_strength", 1.4f, CVar.CLIENTONLY | CVar.ARCHIVE);
}