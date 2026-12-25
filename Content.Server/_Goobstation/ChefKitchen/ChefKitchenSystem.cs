// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Linq;
using Content.Server.Atmos.Components;
using Content.Server.Construction;
using Content.Server.Power.Components;
using Content.Shared._Goobstation.ChefKitchen;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Goobstation.Maths.FixedPoint;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Placeable;
using Content.Shared.Popups;
using Content.Shared.Temperature;
using Content.Shared.Temperature.Components;
using Content.Shared.Verbs;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.ChefKitchen;

/// <summary>Прожарка двух сторон еды на нагревателе и её переворачивание.</summary>
public sealed partial class ChefKitchenSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private HungerSystem _hunger = default!;

    // ---------------- баланс
    private const float CookStartTemp = 320f;
    private const float CookRateSpan = 60f;
    private const float MaxCookRate = 2.5f;
    private const float SideTarget = 30f;
    private const float DoneFrom = 0.75f;
    private const float DoneTo = 1.3f;
    private const float BurntFrom = 1.8f;
    private const float RuinedAt = 2.6f;
    private const float HotSeconds = 180f;

    private const string BurntProto = "FoodBadRecipe";
    private const string Poison = "Poison";

    private static readonly SoundSpecifier Sizzle = new SoundPathSpecifier("/Audio/Effects/sizzle.ogg");

    private float _accumulator;
    private float _prepareAccumulator = 5f;
    private readonly HashSet<EntityUid> _onHeat = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ChefFoodComponent, GetVerbsEvent<AlternativeVerb>>(OnFoodVerbs);
        SubscribeLocalEvent<ChefFoodComponent, ExaminedEvent>(OnFoodExamined);
        SubscribeLocalEvent<ChefFoodComponent, IngestedEvent>(OnIngested);
        SubscribeLocalEvent<ChefFoodComponent, ConstructionChangeEntityEvent>(OnFoodChanged);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < 1f)
            return;

        var dt = _accumulator;
        _accumulator = 0f;
        UpdateCooking(dt);

        _prepareAccumulator += dt;
        if (_prepareAccumulator >= 5f)
        {
            _prepareAccumulator = 0f;
            PrepareFood();
        }
    }

    // ================================================================ прожарка

    private void UpdateCooking(float dt)
    {
        _onHeat.Clear();
        var query = EntityQueryEnumerator<EntityHeaterComponent, ItemPlacerComponent, ApcPowerReceiverComponent>();
        while (query.MoveNext(out _, out var heater, out var placer, out var power))
        {
            if (!power.Powered || heater.Setting == EntityHeaterSetting.Off)
                continue;

            foreach (var item in placer.PlacedEntities)
            {
                if (TryComp<EdibleComponent>(item, out var edible)
                    && edible.Edible == IngestionSystem.Food
                    && TryComp<TemperatureComponent>(item, out var temp)
                    && temp.CurrentTemperature >= CookStartTemp)
                    _onHeat.Add(item);
            }
        }

        foreach (var uid in _onHeat.ToList())
        {
            var temperature = Comp<TemperatureComponent>(uid).CurrentTemperature;
            var food = EnsureComp<ChefFoodComponent>(uid);
            food.LastHeated = _timing.CurTime;
            var rate = Math.Clamp((temperature - CookStartTemp) / CookRateSpan, 0f, MaxCookRate);
            var before = (food.BDown ? food.SideB : food.SideA) / SideTarget;
            var after = before + rate * dt / SideTarget;

            if (food.BDown)
                food.SideB = after * SideTarget;
            else
                food.SideA = after * SideTarget;

            if (before < DoneFrom && after >= DoneFrom)
            {
                _audio.PlayPvs(Sizzle, uid);
                _popup.PopupEntity(Loc.GetString("chef-side-done", ("food", uid)), uid);
            }
            else if (before <= DoneTo && after > DoneTo)
                _popup.PopupEntity(Loc.GetString("chef-side-burning", ("food", uid)), uid, PopupType.MediumCaution);

            if (after >= RuinedAt)
            {
                _popup.PopupEntity(Loc.GetString("chef-ruined", ("food", uid)), uid, PopupType.MediumCaution);
                SpawnNextToOrDrop(BurntProto, uid);
                QueueDel(uid);
            }
        }
    }

    /// <summary>Любой еде даём температуру, чтобы гриль принимал хлеб, овощи и прочее.</summary>
    private void PrepareFood()
    {
        var cold = new List<EntityUid>();
        var query = EntityQueryEnumerator<EdibleComponent>();
        while (query.MoveNext(out var uid, out var edible))
        {
            if (edible.Edible == IngestionSystem.Food && !HasComp<TemperatureComponent>(uid))
                cold.Add(uid);
        }

        foreach (var uid in cold)
        {
            EnsureComp<TemperatureComponent>(uid);
            EnsureComp<AtmosExposedComponent>(uid);
        }
    }

    private bool IsHot(ChefFoodComponent food)
    {
        if (food.LastHeated is not { } heated)
            return false;
        return _timing.CurTime - heated <= TimeSpan.FromSeconds(HotSeconds);
    }

    /// <summary>Сырое мясо превращается в жареное новой сущностью: переносим всё состояние.</summary>
    private void OnFoodChanged(Entity<ChefFoodComponent> ent, ref ConstructionChangeEntityEvent args)
    {
        var from = ent.Comp;
        var to = EnsureComp<ChefFoodComponent>(args.New);
        to.SideA = from.SideA;
        to.SideB = from.SideB;
        to.BDown = from.BDown;
        to.Cook = from.Cook;
        to.LastHeated = from.LastHeated;
    }

    private static bool WasCooked(ChefFoodComponent food)
        => food.SideA + food.SideB >= 3f;

    // ================================================================ действия

    private void OnFoodVerbs(Entity<ChefFoodComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        var uid = ent.Owner;
        var food = ent.Comp;

        if (_onHeat.Contains(uid) || WasCooked(food))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("chef-verb-flip"),
                Priority = _onHeat.Contains(uid) ? 10 : -1,
                Act = () =>
                {
                    food.BDown = !food.BDown;
                    food.Cook = user;
                    _audio.PlayPvs(Sizzle, uid);
                    _popup.PopupEntity(Loc.GetString("chef-flipped"), uid, user);
                },
            });
        }
    }

    private void OnFoodExamined(Entity<ChefFoodComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var food = ent.Comp;
        if (WasCooked(food))
        {
            args.PushMarkup(Loc.GetString("chef-examine-sides",
                ("top", Loc.GetString(Doneness(food.BDown ? food.SideA : food.SideB))),
                ("bottom", Loc.GetString(Doneness(food.BDown ? food.SideB : food.SideA)))));
        }
        if (IsHot(food))
            args.PushMarkup(Loc.GetString("chef-examine-hot"));
    }

    private static string Doneness(float amount)
    {
        var r = amount / SideTarget;
        if (r < 0.1f)
            return "chef-done-raw";
        if (r < DoneFrom)
            return "chef-done-rare";
        if (r <= DoneTo)
            return "chef-done-perfect";
        return r <= BurntFrom ? "chef-done-over" : "chef-done-burnt";
    }

    // ================================================================ еда

    private void OnIngested(Entity<ChefFoodComponent> ent, ref IngestedEvent args)
    {
        var food = ent.Comp;
        var burnt = Math.Max(food.SideA, food.SideB) / SideTarget > BurntFrom;
        if (burnt)
        {
            Hurt(args.Target, Poison, args.Split.Volume.Float() * 0.1f);
            _popup.PopupEntity(Loc.GetString("chef-eat-burnt"), args.Target, args.Target);
            return;
        }

        var cooked = WasCooked(food);
        if (cooked && food.Cook != null)
            _hunger.ModifyHunger(args.Target, args.Split.Volume.Float() * 0.5f);
    }

    private void Hurt(EntityUid uid, string type, float amount)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict[type] = FixedPoint2.New(amount);
        _damage.TryChangeDamage(uid, damage, ignoreResistances: true, interruptsDoAfters: false);
    }
}
