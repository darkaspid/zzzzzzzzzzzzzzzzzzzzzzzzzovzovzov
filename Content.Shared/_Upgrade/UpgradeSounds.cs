using Robust.Shared.Audio;
using Robust.Shared.ContentPack;
using Robust.Shared.IoC;

namespace Content.Shared._Upgrade;

/// <summary>
/// Звуки мода. Сначала ищется файл в /Audio/_Upgrade/, если его нет — используется ванильный запасной вариант.
/// Пути проверяются через IResourceManager, поэтому отсутствующие кастомные звуки не ломают сервер.
/// </summary>
public static class UpgradeSounds
{
    private static IResourceManager? _res;
    private static IResourceManager Res => _res ??= IoCManager.Resolve<IResourceManager>();

    private static SoundSpecifier Pick(string custom, string vanilla)
        => Res.ContentFileExists(custom) ? new SoundPathSpecifier(custom) : new SoundPathSpecifier(vanilla);

    // машины
    public static readonly SoundSpecifier MachineIdle = Pick("/Audio/_Upgrade/Machines/machine_idle.ogg", "/Audio/Machines/printer.ogg");
    public static readonly SoundSpecifier MachineWork = Pick("/Audio/_Upgrade/Machines/machine_work.ogg", "/Audio/Machines/circuitprinter.ogg");
    public static readonly SoundSpecifier MachineDone = Pick("/Audio/_Upgrade/Machines/machine_done.ogg", "/Audio/Machines/ding.ogg");
    public static readonly SoundSpecifier MachineRemove = Pick("/Audio/_Upgrade/Machines/machine_remove.ogg", "/Audio/Effects/clang.ogg");
    public static readonly SoundSpecifier MachineFail = Pick("/Audio/_Upgrade/Machines/machine_fail.ogg", "/Audio/Effects/sparks1.ogg");
    public static readonly SoundSpecifier BioVend = Pick("/Audio/_Upgrade/Machines/biovend.ogg", "/Audio/Machines/vending_jingle.ogg");

    // пушки
    public static readonly SoundSpecifier SonicCharge = Pick("/Audio/_Upgrade/Machines/sonic_charge.ogg", "/Audio/Machines/machine_switch.ogg");
    public static readonly SoundSpecifier SonicFire = Pick("/Audio/_Upgrade/Machines/sonic_fire.ogg", "/Audio/Effects/explosion1.ogg");
    public static readonly SoundSpecifier WaterSpray = Pick("/Audio/_Upgrade/Effects/water_spray.ogg", "/Audio/Effects/spray.ogg");
    public static readonly SoundSpecifier WaterSplash = Pick("/Audio/_Upgrade/Effects/water_splash.ogg", "/Audio/Effects/Fluids/splash.ogg");
    public static readonly SoundSpecifier SkewerThrow = Pick("/Audio/_Upgrade/Effects/skewer_throw.ogg", "/Audio/Weapons/bladeslice.ogg");
    public static readonly SoundSpecifier TeslaZap = Pick("/Audio/_Upgrade/Effects/tesla_zap.ogg", "/Audio/Effects/sparks2.ogg");
    public static readonly SoundSpecifier RibsSizzle = Pick("/Audio/_Upgrade/Effects/ribs_sizzle.ogg", "/Audio/Effects/Fluids/watersplash.ogg");
}
