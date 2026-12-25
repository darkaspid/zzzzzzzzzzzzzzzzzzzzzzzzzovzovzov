// Сгенерировано Add-DisassemblyDrones.ps1
using Content.Shared._MurderDrones.DisassemblyDrone;
using Robust.Shared.Network;

namespace Content.Client._MurderDrones.DisassemblyDrone;

/// <summary>
/// Клиентская часть системы дронов-демонтажников.
/// Нужна для работы UI действий (переключение рук и т.д.).
/// </summary>
public sealed partial class DisassemblyDroneSystem : EntitySystem
{
    [Dependency] INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblySetArmModeEvent>(OnSetArmMode);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyDashEvent>(OnDash);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyTailAcidEvent>(OnTailAcid);
        SubscribeLocalEvent<DisassemblyDroneComponent, DisassemblyChargeEvent>(OnCharge);
    }

    private void OnSetArmMode(EntityUid uid, DisassemblyDroneComponent comp, DisassemblySetArmModeEvent args)
    {
        // Логируем на клиенте для отладки
        Log.Info($"[Drone Client] SetArmMode called: Mode='{args.Mode}', Performer={ToPrettyString(args.Performer)}, Action={ToPrettyString(args.Action)}");
    }

    private void OnDash(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyDashEvent args)
    {
        Log.Info($"[Drone Client] Dash called: Performer={ToPrettyString(args.Performer)}");
    }

    private void OnTailAcid(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyTailAcidEvent args)
    {
        Log.Info($"[Drone Client] TailAcid called: Target={ToPrettyString(args.Target)}");
    }

    private void OnCharge(EntityUid uid, DisassemblyDroneComponent comp, DisassemblyChargeEvent args)
    {
        Log.Info($"[Drone Client] Charge called: Target={ToPrettyString(args.Target)}");
    }
}
