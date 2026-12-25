using System.Linq;
using Content.Goobstation.Shared._CrewLog;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Systems;
using Content.Server.GameTicking;
using Content.Server.Popups;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.Player;

namespace Content.Goobstation.Server._CrewLog;

/// <summary>
/// Пишет журнал действий всех мобов (речь, урон, удары, выстрелы, смерти, еда, взаимодействия)
/// и отдаёт его админам через сканер.
/// </summary>
public sealed partial class CrewLogSystem : EntitySystem
{
    [Dependency] private IAdminManager _admin = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private GameTicker _ticker = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<MobStateComponent, MapInitEvent>(OnMobInit);
        SubscribeLocalEvent<ActionLogComponent, EntitySpokeEvent>(OnSpoke);
        SubscribeLocalEvent<ActionLogComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<ActionLogComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<MetaDataComponent, MeleeHitEvent>(OnMelee);
        SubscribeLocalEvent<MetaDataComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<ThrowEvent>(OnThrown);
        SubscribeLocalEvent<CrewLogScannerComponent, AfterInteractEvent>(OnScan);
    }

    private void OnMobInit(Entity<MobStateComponent> ent, ref MapInitEvent args) => EnsureComp<ActionLogComponent>(ent);

    private string N(EntityUid? uid) => uid is { } u && !Deleted(u) ? Name(u) : "—";

    public void Log(EntityUid? who, string text)
    {
        if (who is not { } u || !TryComp<ActionLogComponent>(u, out var log))
            return;
        var t = _ticker.RoundDuration();
        log.Entries.Add($"[{(int) t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}] {text}");
        if (log.Entries.Count > ActionLogComponent.MaxEntries)
            log.Entries.RemoveRange(0, log.Entries.Count - ActionLogComponent.MaxEntries);
    }

    private void OnSpoke(Entity<ActionLogComponent> ent, ref EntitySpokeEvent args)
        => Log(ent, $"{(args.IsWhisper ? "ШЁПОТ" : "РЕЧЬ")}: {args.Message}");

    private void OnDamage(Entity<ActionLogComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageDelta == null || args.DamageDelta.GetTotal() <= 0)
            return;
        var dmg = string.Join(", ", args.DamageDelta.DamageDict.Where(p => p.Value > 0).Select(p => $"{p.Key}:{p.Value}"));
        Log(ent, $"ПОЛУЧИЛ УРОН [{dmg}] от {N(args.Origin)}");
        if (args.Origin is { } o && o != ent.Owner)
            Log(o, $"НАНЁС УРОН [{dmg}] → {N(ent)}");
    }

    private void OnMobState(Entity<ActionLogComponent> ent, ref MobStateChangedEvent args)
    {
        Log(ent, $"СОСТОЯНИЕ: {args.OldMobState} → {args.NewMobState} (причина: {N(args.Origin)})");
        if (args.NewMobState == MobState.Dead && args.Origin is { } o && o != ent.Owner)
            Log(o, $"УБИЛ: {N(ent)}");
    }

    private void OnMelee(Entity<MetaDataComponent> ent, ref MeleeHitEvent args)
    {
        if (args.HitEntities.Count == 0)
            Log(args.User, $"УДАР {N(ent)}: промах");
        else
            Log(args.User, $"УДАР {N(ent)} → {string.Join(", ", args.HitEntities.Select(e => N(e)))}");
    }

    private void OnShot(Entity<MetaDataComponent> ent, ref GunShotEvent args)
        => Log(args.User, $"ВЫСТРЕЛ из {N(ent)} (зарядов: {args.Ammo.Count})");

    private void OnInteractUsing(InteractUsingEvent args)
    {
        var verb = HasComp<EdibleComponent>(args.Used) ? "ЕСТ/КОРМИТ" : "ИСПОЛЬЗУЕТ";
        Log(args.User, $"{verb}: {N(args.Used)} на {N(args.Target)}");
    }

    private void OnActivate(ActivateInWorldEvent args) => Log(args.User, $"АКТИВИРОВАЛ {N(args.Target)}");
    private void OnUseInHand(UseInHandEvent args) => Log(args.User, "ИСПОЛЬЗОВАЛ ПРЕДМЕТ В РУКЕ");
    private void OnThrown(ref ThrowEvent args) => Log(args.User, $"БРОСИЛ {N(args.Thrown)}");

    private void OnScan(Entity<CrewLogScannerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;
        if (!TryComp<ActorComponent>(args.User, out var actor) || !_admin.IsAdmin(actor.PlayerSession))
        {
            _popup.PopupEntity("Доступ только для администрации.", args.User, args.User);
            return;
        }
        if (!TryComp<ActionLogComponent>(target, out var log))
        {
            _popup.PopupEntity("Журнал недоступен.", args.User, args.User);
            return;
        }
        args.Handled = true;
        _ui.OpenUi(ent.Owner, CrewLogUiKey.Key, args.User);
        _ui.SetUiState(ent.Owner, CrewLogUiKey.Key, new CrewLogScannerState(N(target), new List<string>(log.Entries)));
    }
}
