using Content.Server.Administration;
using Content.Shared._Goobstation.HardcoreMedical;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Goobstation.HardcoreMedical;

[AdminCommand(AdminFlags.Debug)]
public sealed partial class HardMedCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;

    public string Command => "hardmed";
    public string Description => "Inflict (or cure) a hardcore medical condition on an entity.";
    public string Help => "hardmed <pneumo|frac|dcs|sepsis|cure> <NetEntity>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || !NetEntity.TryParse(args[1], out var net) || !_ent.TryGetEntity(net, out var uid))
        {
            shell.WriteLine(Help);
            return;
        }

        var e = uid.Value;
        switch (args[0].ToLowerInvariant())
        {
            case "pneumo": _ent.System<PneumothoraxSystem>().Start(e); break;
            case "frac": _ent.System<FractureSystem>().Break(e); break;
            case "dcs": _ent.System<DecompressionSicknessSystem>().MakeSick(e); break;
            case "sepsis": _ent.System<SepsisSystem>().Infect(e); break;
            case "cure":
                _ent.RemoveComponent<PneumothoraxComponent>(e);
                _ent.RemoveComponent<FracturedLegComponent>(e);
                _ent.RemoveComponent<SepsisComponent>(e);
                _ent.System<DecompressionSicknessSystem>().Cure(e);
                break;
            default: shell.WriteLine(Help); break;
        }
    }
}