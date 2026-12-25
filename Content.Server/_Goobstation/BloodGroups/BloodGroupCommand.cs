using System.Linq;
using Content.Server.Administration;
using Content.Shared._Goobstation.BloodGroups;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._Goobstation.BloodGroups;

[AdminCommand(AdminFlags.Debug)]
public sealed partial class BloodGroupCommand : IConsoleCommand
{
    [Dependency] IEntityManager _entMan = default!;
    [Dependency] IPrototypeManager _proto = default!;

    public string Command => "bloodgroup";
    public string Description => "Просмотр и изменение группы крови.";
    public string Help => "bloodgroup list [systemId] | get <netEntity> | set <netEntity> <groupId>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length >= 1 && args[0] == "list")
        {
            foreach (var g in _proto.EnumeratePrototypes<BloodGroupPrototype>()
                         .Where(g => args.Length < 2 || g.BloodSystem.Id == args[1])
                         .OrderBy(g => g.ID))
                shell.WriteLine($"{g.ID}  ({g.DisplayName})");
            return;
        }

        if (args.Length < 2 || args[0] is not ("get" or "set"))
        {
            shell.WriteLine(Help);
            return;
        }

        if (!NetEntity.TryParse(args[1], out var net) || !_entMan.TryGetEntity(net, out var uid))
        {
            shell.WriteError("Нужен корректный NetEntity.");
            return;
        }

        if (args[0] == "get")
        {
            if (!_entMan.TryGetComponent(uid.Value, out BloodGroupComponent? comp))
            {
                shell.WriteLine("У сущности нет группы крови.");
                return;
            }

            var antibodies = comp.Sensitized.Count == 0 ? "-" : string.Join(", ", comp.Sensitized.Select(s => s.Id));
            shell.WriteLine($"Группа: {comp.Group}\nАнтитела: {antibodies}\nРеакция: {comp.Reaction:0.00}");
            return;
        }

        if (args.Length < 3 || !_proto.TryIndex<BloodGroupPrototype>(args[2], out var group))
        {
            shell.WriteError("Неизвестная группа. См. 'bloodgroup list'.");
            return;
        }

        if (_entMan.System<BloodGroupSystem>().SetGroup(uid.Value, group))
            shell.WriteLine($"Установлена группа {group.DisplayName}.");
        else
            shell.WriteError("У сущности нет кровотока.");
    }
}