using System.Linq;
using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Server.Polymorph.Systems;
using Content.Server.Power.EntitySystems;
using Content.Shared._Upgrade;
using Content.Shared.Bed.Sleep;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Content.Shared.Throwing;
using Content.Shared.VendingMachines;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Био-Венд: автомат со ВСЕМИ товарами сектора (берёт все VendingMachineInventory). Бесплатно, но каждая покупка
/// мутирует покупателя: таркан, безрукость, бормотание, нарколепсия, скользкие пальцы, радужная аура.
/// </summary>
public sealed partial class BioVendSystem : EntitySystem
{
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IRobustRandom _rng = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedHandsSystem _hands = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] PolymorphSystem _polymorph = default!;
    [Dependency] SleepingSystem _sleep = default!;
    [Dependency] SharedPointLightSystem _light = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] DamageableSystem _damage = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] ThrowingSystem _throw = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] SharedTransformSystem _xform = default!;

    private static readonly string[] Mutations = { "tarkan", "hands", "babble", "sleep", "fingers", "rainbow", "poly", "shock", "stun", "magnet", "belch" };
    private static readonly string[] Babble = { "бла-бла", "хыр", "уууу", "бзз", "мням", "кхе-кхе", "тарк-тарк", "ыыы" };
    private static readonly string[] AnimalForms = { "Mouse", "Chicken", "Monkey" };

    public override void Initialize()
    {
        SubscribeLocalEvent<BioVendComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<BioVendComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<BioVendComponent, ExaminedEvent>((u, c, a) => a.PushMarkup("Здесь есть [bold]всё[/bold]. Бесплатно. Почти."));
        SubscribeLocalEvent<BioVendMutatedComponent, TransformSpeechEvent>(OnSpeech);
        SubscribeLocalEvent<BioVendMutatedComponent, PickupAttemptEvent>(OnPickup);
    }

    private void SetMode(EntityUid uid, UpgradeMachineMode m) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, m);

    private IEnumerable<VendingMachineInventoryPrototype> Packs() =>
        _proto.EnumeratePrototypes<VendingMachineInventoryPrototype>().Where(p => p.StartingInventory.Count > 0).OrderBy(p => p.ID);

    private void OnActivate(Entity<BioVendComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex) return;
        args.Handled = true;
        var packs = Packs().ToList();
        if (packs.Count == 0) return;
        Dispense(ent, args.User, packs[_rng.Next(packs.Count)]);
    }

    private void OnVerbs(Entity<BioVendComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract) return;
        var uid = ent.Owner;
        var user = args.User;
        foreach (var pack in Packs())
        {
            var id = pack.ID;
            args.Verbs.Add(new AlternativeVerb
            {
                Text = id.Replace("Inventory", ""),
                Category = VerbCategory.Eject,
                Act = () =>
                {
                    if (_proto.TryIndex<VendingMachineInventoryPrototype>(id, out var p) && TryComp<BioVendComponent>(uid, out var c))
                        Dispense((uid, c), user, p);
                },
            });
        }
    }

    private EntProtoId? Pick(VendingMachineInventoryPrototype pack)
    {
        var total = 0;
        foreach (var kv in pack.StartingInventory) total += (int) kv.Value;
        if (total <= 0) return null;
        var roll = _rng.Next(total);
        foreach (var kv in pack.StartingInventory)
        {
            roll -= (int) kv.Value;
            if (roll < 0) return kv.Key;
        }
        return null;
    }

    private void Dispense(Entity<BioVendComponent> ent, EntityUid user, VendingMachineInventoryPrototype pack)
    {
        var now = _timing.CurTime;
        if (now < ent.Comp.NextUse) return;
        if (!_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания.", ent, user); return; }
        if (Pick(pack) is not { } item) return;

        ent.Comp.NextUse = now + TimeSpan.FromSeconds(ent.Comp.Cooldown * _upg.Stats(ent.Owner).Charge);
        var spawned = Spawn(item, Transform(ent).Coordinates);
        _hands.PickupOrDrop(user, spawned);
        Mutate(user);
        SetMode(ent, UpgradeMachineMode.Working);
    }

    private void Mutate(EntityUid user)
    {
        var m = EnsureComp<BioVendMutatedComponent>(user);
        var now = _timing.CurTime;
        var options = Mutations.Where(x => !m.Until.TryGetValue(x, out var t) || t < now).ToList();
        if (options.Count == 0) return;
        var pick = options[_rng.Next(options.Count)];
        m.NextEvent = now + TimeSpan.FromSeconds(10);

        switch (pick)
        {
            case "tarkan":
                m.Until[pick] = now + TimeSpan.FromMinutes(8);
                _popup.PopupEntity("Ваши усы растут сами собой. Вы становитесь Таркан!", user, user, PopupType.LargeCaution);
                _polymorph.PolymorphEntity(user, "BioVendTarkan");
                break;
            case "hands":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                DropAll(user);
                _popup.PopupEntity("Ваши руки аккуратно отщёлкиваются и исчезают в недрах Био-Венда.", user, user, PopupType.LargeCaution);
                break;
            case "babble":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Тау-Китайский больше вам незнаком. Любой язык — тоже.", user, user, PopupType.LargeCaution);
                break;
            case "sleep":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Вам внезапно хочется прилечь. Надолго. Много раз.", user, user, PopupType.MediumCaution);
                break;
            case "fingers":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Ваши пальцы покрылись чем-то скользким.", user, user, PopupType.MediumCaution);
                break;
            case "rainbow":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Вы начинаете светиться всеми цветами радуги.", user, user, PopupType.Medium);
                var l = EnsureComp<PointLightComponent>(user);
                _light.SetEnabled(user, true, l);
                _light.SetRadius(user, 4f, l);
                break;
            case "poly":
                m.Until[pick] = now + TimeSpan.FromMinutes(8);
                var form = AnimalForms[_rng.Next(AnimalForms.Length)];
                _popup.PopupEntity("Био-Венд решает, что вам идёт роль животного.", user, user, PopupType.LargeCaution);
                _polymorph.PolymorphEntity(user, form);
                break;
            case "shock":
                m.Until[pick] = now + TimeSpan.FromMinutes(8);
                _popup.PopupEntity("По коже пробегают микроразряды. Био-Венд не любит статическое электричество.", user, user, PopupType.MediumCaution);
                break;
            case "stun":
                m.Until[pick] = now + TimeSpan.FromMinutes(8);
                _popup.PopupEntity("Ваша координация временно «улучшается» до нуля.", user, user, PopupType.MediumCaution);
                break;
            case "magnet":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Вас начинает тянуть к ближайшему металлолому. Буквально.", user, user, PopupType.Medium);
                break;
            case "belch":
                m.Until[pick] = now + TimeSpan.FromMinutes(10);
                _popup.PopupEntity("Желудок Био-Венда требует обратной связи.", user, user, PopupType.MediumCaution);
                break;
        }
    }

    /// <summary>Магнитная мутация: всё лежащее рядом (не в контейнерах) прилипает к покупателю.</summary>
    private void MagnetPull(EntityUid uid)
    {
        var center = _xform.GetMapCoordinates(uid);
        var q = EntityQueryEnumerator<ItemComponent, TransformComponent>();
        var pulled = 0;
        while (q.MoveNext(out var iuid, out _, out var xform) && pulled < 6)
        {
            if (iuid == uid || _container.TryGetContainingContainer(iuid, out _) || xform.Anchored) continue;
            var there = _xform.GetMapCoordinates(iuid);
            if (there.MapId != center.MapId) continue;
            var d = there.Position - center.Position;
            var distSq = d.LengthSquared();
            if (distSq is < 0.4f or > 9f) continue;
            _throw.TryThrow(iuid, Vector2.Normalize(center.Position - there.Position), 7f, uid, playSound: false);
            pulled++;
        }
        if (pulled > 0) _popup.PopupEntity("Всё вокруг липнет к вам!", uid, uid, PopupType.SmallCaution);
    }

    private void DropAll(EntityUid uid)
    {
        if (!TryComp<HandsComponent>(uid, out var hands)) return;
        var ent = (uid, hands);
        foreach (var held in _hands.EnumerateHeld(ent).ToArray())
            _hands.TryDrop(ent, held, checkActionBlocker: false);
    }

    private bool Active(Entity<BioVendMutatedComponent> ent, string key) =>
        ent.Comp.Until.TryGetValue(key, out var t) && _timing.CurTime < t;

    // Если в форке есть система языков — отключайте знание языков здесь вместо подмены текста.
    private void OnSpeech(Entity<BioVendMutatedComponent> ent, ref TransformSpeechEvent args)
    {
        if (!Active(ent, "babble")) return;
        var words = Math.Max(1, args.Message.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
        args.Message = string.Join(' ', Enumerable.Range(0, words).Select(_ => Babble[_rng.Next(Babble.Length)]));
    }

    private void OnPickup(Entity<BioVendMutatedComponent> ent, ref PickupAttemptEvent args)
    {
        if (Active(ent, "hands")) args.Cancel();
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        var bq = EntityQueryEnumerator<BioVendComponent>();
        while (bq.MoveNext(out var uid, out var bc))
        {
            var mode = _appearance.TryGetData<UpgradeMachineMode>(uid, UpgradeMachineVisuals.Mode, out var m) ? m : UpgradeMachineMode.Off;
            if (!_upg.IsPowered(uid))
            {
                if (mode != UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Off);
                continue;
            }
            if (mode == UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Idle);
            else if (mode == UpgradeMachineMode.Working && now >= bc.NextUse) SetMode(uid, UpgradeMachineMode.Idle);
        }

        var q = EntityQueryEnumerator<BioVendMutatedComponent>();
        while (q.MoveNext(out var uid, out var m))
        {
            var ent = (uid, m);

            if (Active(ent, "rainbow") && now >= m.NextColor)
            {
                m.NextColor = now + TimeSpan.FromSeconds(0.7);
                _light.SetColor(uid, Color.FromHsv(new System.Numerics.Vector4(_rng.NextFloat(), 1f, 1f, 1f)));
            }

            if (now < m.NextEvent) continue;
            m.NextEvent = now + TimeSpan.FromSeconds(_rng.Next(15, 45));

            if (Active(ent, "sleep") && _rng.Prob(0.6f))
            {
                _popup.PopupEntity("Ваши глаза закрываются сами…", uid, uid);
                _sleep.TrySleeping(uid);
            }
            if (Active(ent, "fingers") && _rng.Prob(0.7f))
            {
                DropAll(uid);
                _popup.PopupEntity("Всё выскальзывает из рук!", uid, uid, PopupType.SmallCaution);
            }
            if (Active(ent, "shock") && _rng.Prob(0.8f))
            {
                var zap = new DamageSpecifier();
                zap.DamageDict["Shock"] = 8;
                _damage.TryChangeDamage(uid, zap);
                _popup.PopupEntity("Вас бьёт статический разряд!", uid, uid, PopupType.SmallCaution);
            }
            if (Active(ent, "stun") && _rng.Prob(0.5f))
            {
                _stun.TryAddStunDuration(uid, TimeSpan.FromSeconds(2.5));
                _popup.PopupEntity("Всё плывёт… Координация потеряна!", uid, uid, PopupType.SmallCaution);
            }
            if (Active(ent, "magnet")) MagnetPull(uid);
            if (Active(ent, "belch") && _rng.Prob(0.8f))
            {
                Spawn("PuddleVomit", Transform(uid).Coordinates);
                _popup.PopupEntity("Био-Венд требует обратной связи. Вы её дали.", uid, uid, PopupType.SmallCaution);
            }
        }
    }
}
