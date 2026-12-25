#define OSOU_BLOODSTREAM
#define OSOU_PULLER
#define OSOU_HELD_SPEED
#define OSOU_CLOTHSPEED
#define OSOU_LISTEN
#define OSOU_RADIO_CHANNELS
#define OSOU_RADIO_RECEIVE
#define OSOU_RADIO_JAM
#define OSOU_PAPER_CONTENT
#define OSOU_SUITSENSOR
#define OSOU_CABLE
#define OSOU_FLASH
#define OSOU_FOOTSTEP_EVENT
#define OSOU_DOOR
#define OSOU_WELD
#define OSOU_SILENT_STEPS
#define OSOU_EXPLOSIVE
#define OSOU_KEYS
using System.Linq;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Content.Shared._OSOU.Negotiator;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Clothing;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Shared.Popups;
using Content.Server.Popups;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Verbs;
using Content.Shared.DoAfter;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Server.Doors.Systems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Content.Server.Tools;
using Content.Shared.Movement.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Weapons.Ranged;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Electrocution;
using Content.Server.Electrocution;
using Content.Shared.Item;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Tag;
using Content.Shared.Gravity;
using Content.Shared.Medical.SuitSensor;
using Content.Server.Medical.SuitSensors;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Server.Radio;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Speech;
using Content.Shared.Chat;
using Content.Server.Chat.Systems;
using Content.Server.Chat.Managers;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Throwing;
using Content.Shared.Stunnable;
using Content.Shared.Standing;
using Content.Shared.Examine;
using Content.Shared.Audio;
using Content.Shared.Paper;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.CombatMode;
using Content.Shared.Explosion.Components;
using Content.Shared.Power;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Wires;
using Content.Shared.Actions;
using Content.Shared.Administration;
using Content.Server.Administration;
using Content.Shared.Input;
using Content.Shared.Eye;

namespace Content.Server._OSOU.Negotiator;

/// <summary>osou_equip [uid] — навешивает механики на надетую экипировку (или спавнит найденные базовые прототипы).</summary>
[AdminCommand(AdminFlags.Fun)]
public sealed partial class OsouEquipCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    [Dependency] IPrototypeManager _proto = default!;

    public string Command => "osou_equip";
    public string Description => "Экипировка переговорщика ОСОУ (механики из C#).";
    public string Help => "osou_equip [entityUid] [commander]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        EntityUid? target = shell.Player?.AttachedEntity;
        if (args.Length > 0 && EntityUid.TryParse(args[0], out var parsed)) target = parsed;
        if (target is not { } t || !_ent.EntityExists(t)) { shell.WriteError("Нет цели."); return; }
        var commander = args.Contains("commander");

        var inv = _ent.System<InventorySystem>();
        var meta = _ent.System<MetaDataSystem>();

        void Gear<T>(string slot, string fallbackProto, string name, string desc, Action<EntityUid, T>? init = null) where T : Component, new()
        {
            EntityUid? item = null;
            if (inv.TryGetSlotEntity(t, slot, out var cur) && _ent.HasComponent<T>(cur.Value)) { item = cur; }
            else if (!string.IsNullOrEmpty(fallbackProto) && _proto.HasIndex<EntityPrototype>(fallbackProto))
                item = _ent.SpawnEntity(fallbackProto, _ent.GetComponent<TransformComponent>(t).Coordinates);
            else if (inv.TryGetSlotEntity(t, slot, out var curAny)) { inv.TryUnequip(t, slot, out item, true, true); }
            if (item is not { } it) { shell.WriteLine($"[{slot}] нет базового предмета — пропущен (надень что-нибудь в слот и повтори)."); return; }
            var comp = _ent.EnsureComponent<T>(it);
            init?.Invoke(it, comp);
            meta.SetEntityName(it, name);
            meta.SetEntityDescription(it, desc);
            if (!(inv.TryGetSlotEntity(t, slot, out var nowWorn) && nowWorn == it)) { inv.TryUnequip(t, slot, out EntityUid? oldItem, true, true); if (!inv.TryEquip(t, it, slot, true, true)) shell.WriteLine($"не удалось экипировать слот {slot}."); }
        }

        Gear<OsouSuitComponent>("outerClothing", OsouConfig.OutfitSuit, "скафандр КС-6П «Бастион-П»",
            "Облегчённый скафандр ОСОУ с пластинами КЗ-3. Динамическая защита, энергощит, автоинъекторы, экзоскелет, маскировка, телепорт.");
        Gear<OsouBootsComponent>("shoes", OsouConfig.OutfitBoots, "магнитные ботинки ОСОУ",
            "Продвинутые магнитные ботинки: джетпак, заземление, притягивание оружия, подзарядка скафандра от кабелей.");
        Gear<OsouVisorComponent>("eyes", OsouConfig.OutfitVisor, "визор ТД-3П «Диалог»",
            "Тонированный визор: подсветка угроз, тепловизор/ночное видение, зум, Smart-Link и тактические метки.");
        Gear<OsouHeadsetComponent>("ears", OsouConfig.OutfitHeadset, "гарнитура РС-11П «Нексус-П»",
            "Закрытая гарнитура: шумоподавление, запись переговоров, анализатор стресса собеседника.",
            (_, h) => h.CommandSink = commander);

        // униформа — только косметика (шлюз к механикам не нужен)
        if (inv.TryGetSlotEntity(t, "jumpsuit", out var uni) && (string.IsNullOrEmpty(OsouConfig.OutfitUniform) || !_proto.HasIndex<EntityPrototype>(OsouConfig.OutfitUniform)))
        { meta.SetEntityName(uni.Value, "униформа «Ф-14 Дипломат»"); meta.SetEntityDescription(uni.Value, "Тёмно-синий огнеупорный костюм с нашивкой «ОСОУ-Переговоры» и белой светоотражающей лентой на левом рукаве."); }
        else if (!string.IsNullOrEmpty(OsouConfig.OutfitUniform) && _proto.HasIndex<EntityPrototype>(OsouConfig.OutfitUniform))
        {
            var u = _ent.SpawnEntity(OsouConfig.OutfitUniform, _ent.GetComponent<TransformComponent>(t).Coordinates);
            meta.SetEntityName(u, "униформа «Ф-14 Дипломат»");
            meta.SetEntityDescription(u, "Тёмно-синий огнеупорный костюм с нашивкой «ОСОУ-Переговоры» и белой светоотражающей лентой на левом рукаве.");
            inv.TryUnequip(t, "jumpsuit", out EntityUid? oldUni, true, true);
            inv.TryEquip(t, u, "jumpsuit", true, true);
        }

        // «Прочее»: спавним по найденным прототипам и вешаем компоненты
        var coords = _ent.GetComponent<TransformComponent>(t).Coordinates;
        void Extra<T>(string proto, string name) where T : Component, new()
        {
            if (string.IsNullOrEmpty(proto) || !_proto.HasIndex<EntityPrototype>(proto)) { shell.WriteLine($"{name}: базовый прототип не найден; используй osou_attach на любом предмете."); return; }
            var e = _ent.SpawnEntity(proto, coords); _ent.EnsureComponent<T>(e); meta.SetEntityName(e, name); _ent.System<SharedHandsSystem>().TryPickupAnyHand(t, e);
        }
        Extra<OsouMegaphoneComponent>(OsouConfig.ItemMegaphone, "громкоговоритель ОСОУ");
        Extra<OsouWhiteFlagComponent>(OsouConfig.ItemFlag, "белый флаг");
        Extra<OsouNotebookComponent>(OsouConfig.ItemNotebook, "блокнот переговорщика");
        Extra<OsouBeaconComponent>(OsouConfig.ItemBeacon, "аварийный маяк ОСОУ");

        // штатное оружие в руках → Smart-Link
        var hands = _ent.System<SharedHandsSystem>();
        foreach (var held in hands.EnumerateHeld(t))
            if (_ent.HasComponent<GunComponent>(held)) _ent.EnsureComponent<OsouIssueWeaponComponent>(held);

        shell.WriteLine("Экипировка ОСОУ применена.");
    }
}

/// <summary>osou_attach &lt;megaphone|flag|notebook|beacon|issueweapon&gt; &lt;uid&gt;</summary>
[AdminCommand(AdminFlags.Fun)]
public sealed partial class OsouAttachCommand : IConsoleCommand
{
    [Dependency] IEntityManager _ent = default!;
    public string Command => "osou_attach";
    public string Description => "Навешивает механику ОСОУ на произвольный предмет.";
    public string Help => "osou_attach <megaphone|flag|notebook|beacon|issueweapon> <entityUid>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2 || !EntityUid.TryParse(args[1], out var uid) || !_ent.EntityExists(uid)) { shell.WriteError(Help); return; }
        switch (args[0].ToLowerInvariant())
        {
            case "megaphone": _ent.EnsureComponent<OsouMegaphoneComponent>(uid); break;
            case "flag": _ent.EnsureComponent<OsouWhiteFlagComponent>(uid); break;
            case "notebook": _ent.EnsureComponent<OsouNotebookComponent>(uid); break;
            case "beacon": _ent.EnsureComponent<OsouBeaconComponent>(uid); break;
            case "issueweapon": _ent.EnsureComponent<OsouIssueWeaponComponent>(uid); break;
            default: shell.WriteError(Help); return;
        }
        shell.WriteLine("Готово.");
    }
}
