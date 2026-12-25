using System;

namespace Content.Client._Effects;

/// <summary>Global switches + tiny event bus for the effects pack.</summary>
public static class ClientEffects
{
    public static bool Enabled = true;
    public static float Intensity = 1f;

    /// <summary>When true the old DamageOverlay / FlashOverlay are suppressed (patched by installer).</summary>
    public static bool LegacyDisabled = true;

    // Debug override driven by the fx_vitals command.
    public static bool DebugActive;
    public static float DbgPain, DbgOxygen, DbgCrit, DbgDead;

    public static event Action<float>? FlashRequested;
    public static void Flash(float seconds) => FlashRequested?.Invoke(seconds);
}