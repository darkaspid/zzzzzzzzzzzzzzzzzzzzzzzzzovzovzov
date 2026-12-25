using System.Globalization;
using JetBrains.Annotations;
using Robust.Shared.Console;

namespace Content.Client._Effects;

[UsedImplicitly]
public sealed class FxVitalsCommand : IConsoleCommand
{
    public string Command => "fx_vitals";
    public string Description => "Preview vitals effects.";
    public string Help => "fx_vitals <pain> <oxygen> <crit> <dead> | fx_vitals off";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 1 && args[0] == "off")
        {
            ClientEffects.DebugActive = false;
            return;
        }
        if (args.Length != 4)
        {
            shell.WriteLine(Help);
            return;
        }
        float P(string s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0f;
        ClientEffects.DbgPain = P(args[0]);
        ClientEffects.DbgOxygen = P(args[1]);
        ClientEffects.DbgCrit = P(args[2]);
        ClientEffects.DbgDead = P(args[3]);
        ClientEffects.DebugActive = true;
    }
}

[UsedImplicitly]
public sealed class FxFlashCommand : IConsoleCommand
{
    public string Command => "fx_flash";
    public string Description => "Preview flashbang effect.";
    public string Help => "fx_flash [seconds]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var s = 5f;
        if (args.Length > 0)
            float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out s);
        ClientEffects.Flash(s);
    }
}

[UsedImplicitly]
public sealed class FxIntensityCommand : IConsoleCommand
{
    public string Command => "fx_intensity";
    public string Description => "Global strength of vitals effects (flash is unaffected).";
    public string Help => "fx_intensity <0..1.5>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 1 &&
            float.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            ClientEffects.Intensity = System.Math.Clamp(v, 0f, 1.5f);
        else
            shell.WriteLine(Help);
    }
}

[UsedImplicitly]
public sealed class FxLegacyCommand : IConsoleCommand
{
    public string Command => "fx_legacy";
    public string Description => "Toggle legacy (patched) overlays.";
    public string Help => "fx_legacy <true|false> (true = legacy suppressed)";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 1 && bool.TryParse(args[0], out var v))
            ClientEffects.LegacyDisabled = v;
        else
            shell.WriteLine(Help);
    }
}