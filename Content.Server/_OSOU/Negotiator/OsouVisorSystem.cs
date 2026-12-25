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
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;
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

public sealed partial class OsouVisorSystem : OsouSystemBase
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedTransformSystem _xform = default!;

    private readonly Dictionary<EntityUid, TimeSpan> _lastMark = new();
    private TimeSpan _nextSweep;
    private static readonly string[] FlashNames = { "FlashImmunity" };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OsouVisorComponent, ClothingGotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<OsouVisorComponent, ClothingGotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<OsouVisorComponent, OsouVisionCycleActionEvent>(OnVisionCycleAction);
        SubscribeNetworkEvent<OsouMarkRequestEvent>(OnMarkRequest);
    }

    private void OnEquipped(EntityUid uid, OsouVisorComponent v, ref ClothingGotEquippedEvent args)
    {
        v.Wearer = args.Wearer;
        // вспышки блокируем штатным компонентом движка — вешаем на НОСИТЕЛЯ
        v.AddedFlashImmunity = args.Wearer != default
            && !HasByName(args.Wearer, FlashNames[0])
            && TryAddByName(args.Wearer, FlashNames[0]);
        RefreshMember(args.Wearer);
        ApplyMode(v);
    }

    private void OnUnequipped(EntityUid uid, OsouVisorComponent v, ref ClothingGotUnequippedEvent args)
    {
        var w = args.Wearer;
        ClearVision(w);
        if (v.AddedFlashImmunity && w != default) RemByName(w, FlashNames[0]);
        v.Wearer = null;
        RefreshMember(args.Wearer);
    }

    private void ClearVision(EntityUid w)
    {
        foreach (var n in OsouConfig.NightVisionComps) RemByName(w, n);
        foreach (var n in OsouConfig.ThermalVisionComps) RemByName(w, n);
    }

    private void ApplyMode(OsouVisorComponent v)
    {
        if (v.Wearer is not { } w) return;
        ClearVision(w);
        var names = v.Mode switch { OsouVisionMode.Night => OsouConfig.NightVisionComps, OsouVisionMode.Thermal => OsouConfig.ThermalVisionComps, _ => Array.Empty<string>() };
        foreach (var n in names) if (TryAddByName(w, n)) break;
    }

    private void OnVisionCycleAction(EntityUid uid, OsouVisorComponent v, OsouVisionCycleActionEvent args)
    {
        v.Mode = v.Mode switch { OsouVisionMode.Off => OsouVisionMode.Night, OsouVisionMode.Night => OsouVisionMode.Thermal, _ => OsouVisionMode.Off };
        Dirty(uid, v); ApplyMode(v);
        if (v.Wearer is { } w) _popup.PopupEntity($"Визор «ТД-3П Диалог»: {v.Mode}", w, w);
    }

    // ─────────────── тактические метки ───────────────
    private void OnMarkRequest(OsouMarkRequestEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } player) return;
        var wearsVisor = OsouConfig.VisorSlots.Any(s => Inv.TryGetSlotEntity(player, s, out var e) && HasComp<OsouVisorComponent>(e));
        if (!wearsVisor) return;

        var now = _timing.CurTime;
        if (_lastMark.TryGetValue(player, out var t) && now < t) return;
        _lastMark[player] = now + TimeSpan.FromSeconds(0.8);

        // лимит 12 меток на бойца: удаляем самую старую
        var mine = new List<(EntityUid, OsouMarkComponent)>();
        var q = EntityQueryEnumerator<OsouMarkComponent>();
        while (q.MoveNext(out var e, out var m)) if (m.Owner == player) mine.Add((e, m));
        if (mine.Count >= 12) QueueDel(mine.OrderBy(x => x.Item2.Expire).First().Item1);

        var coords = GetCoordinates(ev.Coordinates);
        if (!coords.IsValid(EntityManager)) return;
        SpawnMark(coords, ev.Type, player, TimeSpan.FromSeconds(120));
    }

    public EntityUid SpawnMark(EntityCoordinates coords, OsouMarkType type, EntityUid? owner, TimeSpan life)
    {
        var e = Spawn(null, coords);
        var m = AddComp<OsouMarkComponent>(e);
        m.Type = type; m.Owner = owner; m.Expire = _timing.CurTime + life;
        Dirty(e, m);
        return e;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextSweep) return;
        _nextSweep = now + TimeSpan.FromSeconds(1);
        var q = EntityQueryEnumerator<OsouMarkComponent>();
        while (q.MoveNext(out var e, out var m)) if (now >= m.Expire) QueueDel(e);
    }
}