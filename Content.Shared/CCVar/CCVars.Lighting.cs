using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<bool> AmbientOcclusion =
        CVarDef.Create("light.ambient_occlusion", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Distance in world-pixels of ambient occlusion.
    /// </summary>
    public static readonly CVarDef<string> AmbientOcclusionColor =
        CVarDef.Create("light.ambient_occlusion_color", "#04080FAA", CVar.CLIENTONLY);

    /// <summary>
    /// Distance in world-pixels of ambient occlusion.
    /// </summary>
    public static readonly CVarDef<float> AmbientOcclusionDistance =
        CVarDef.Create("light.ambient_occlusion_distance", 4f, CVar.CLIENTONLY);

    /// <summary>
    /// Enables high-quality planar reflections on puddles and windows.
    /// </summary>
    public static readonly CVarDef<bool> SurfaceReflections =
        CVarDef.Create("light.surface_reflections", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Reflection strength multiplier for liquid puddles.
    /// </summary>
    public static readonly CVarDef<float> PuddleReflectionIntensity =
        CVarDef.Create("light.puddle_reflection_intensity", 0.78f, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Reflection strength multiplier for glass windows.
    /// </summary>
    public static readonly CVarDef<float> WindowReflectionIntensity =
        CVarDef.Create("light.window_reflection_intensity", 0.55f, CVar.CLIENTONLY | CVar.ARCHIVE);
}
