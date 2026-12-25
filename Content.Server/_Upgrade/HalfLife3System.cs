using Content.Server.Chat.Systems;
using Content.Server.Explosion.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Server.Stack;
using Content.Shared._Upgrade;
using Content.Shared.CartridgeLoader;
using Content.Shared.Chat;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server._Upgrade;

/// <summary>
/// Машина-Говорящая-Три. Кредиты копятся в её балансе; на 24 081 996 говорит «Три.» и печатает картридж Half-Life 3.
/// Картридж в КПК = через 10 секунд ядерный взрыв (параметры как у боеголовки).
/// </summary>
public sealed partial class HalfLife3System : EntitySystem
{
    [Dependency] UpgradableMachineSystem _upg = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] StackSystem _stack = default!;
    [Dependency] ChatSystem _chat = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] ExplosionSystem _explosion = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<SayThreeMachineComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<SayThreeMachineComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<SayThreeMachineComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<HalfLife3CartridgeComponent, CartridgeAddedEvent>(OnCartridgeAdded);
    }

    private void SetMode(EntityUid uid, UpgradeMachineMode m) => _appearance.SetData(uid, UpgradeMachineVisuals.Mode, m);

    private void OnInteractUsing(Entity<SayThreeMachineComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<StackComponent>(args.Used, out var stack)) return;
        string type = stack.StackTypeId;
        if (type != "Credit") return;

        args.Handled = true;
        if (!_upg.IsPowered(ent)) { _popup.PopupEntity("Нет питания.", ent, args.User); return; }
        if (ent.Comp.PrintAt != null) { _popup.PopupEntity("Идёт печать. Не отвлекайте.", ent, args.User); return; }

        var amount = (long) _stack.GetCount(args.Used);
        ent.Comp.Balance += amount;
        QueueDel(args.Used);
        _popup.PopupEntity($"Внесено {amount:N0}. Баланс: {ent.Comp.Balance:N0} / {ent.Comp.Price:N0} кр.", ent, args.User);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/ding.ogg"), ent);

        if (ent.Comp.Balance >= ent.Comp.Price)
        {
            _chat.TrySendInGameICMessage(ent, "Три.", InGameICChatType.Speak, false);
            ent.Comp.PrintAt = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.PrintSeconds / _upg.Tempo(ent));
            SetMode(ent, UpgradeMachineMode.Working);
        }
    }

    private void OnActivate(Entity<SayThreeMachineComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex) return;
        args.Handled = true;
        _popup.PopupEntity($"Внесите {ent.Comp.Price:N0} кредитов. Баланс: {ent.Comp.Balance:N0}.", ent, args.User);
    }

    private void OnExamined(Entity<SayThreeMachineComponent> ent, ref ExaminedEvent args)
        => args.PushMarkup($"Цена: [color=orange]{ent.Comp.Price:N0}[/color] кр. Внесено: {ent.Comp.Balance:N0}. Единственное число, которое она знает.");

    private void OnCartridgeAdded(Entity<HalfLife3CartridgeComponent> ent, ref CartridgeAddedEvent args)
    {
        if (ent.Comp.DetonateAt != null) return;
        ent.Comp.Loader = args.Loader;
        ent.Comp.DetonateAt = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.FuseSeconds);
        _popup.PopupEntity("Half-Life 3: установка… 1%", args.Loader, PopupType.LargeCaution);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        var q = EntityQueryEnumerator<SayThreeMachineComponent>();
        while (q.MoveNext(out var uid, out var m))
        {
            var mode = _appearance.TryGetData<UpgradeMachineMode>(uid, UpgradeMachineVisuals.Mode, out var mm) ? mm : UpgradeMachineMode.Off;
            if (!_upg.IsPowered(uid))
            {
                if (mode != UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Off);
                continue;
            }
            if (mode == UpgradeMachineMode.Off) SetMode(uid, UpgradeMachineMode.Idle);
            if (m.PrintAt is not { } at || now < at) continue;
            m.PrintAt = null;
            m.Balance -= m.Price;
            Spawn(m.Cartridge, Transform(uid).Coordinates);
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/Machines/printer.ogg"), uid);
            SetMode(uid, UpgradeMachineMode.Idle);
        }

        var c = EntityQueryEnumerator<HalfLife3CartridgeComponent>();
        while (c.MoveNext(out var uid, out var cart))
        {
            if (cart.DetonateAt is not { } d || cart.Loader is not { } loader) continue;

            if (now >= d)
            {
                cart.DetonateAt = null;
                _explosion.QueueExplosion(loader, ExplosionSystem.DefaultExplosionPrototypeId,
                    cart.TotalIntensity, cart.Slope, cart.MaxIntensity, user: uid);
                continue;
            }

            var left = (d - now).TotalSeconds;
            if (left < cart.FuseSeconds && (int) left != (int) (left + frameTime))
                _popup.PopupEntity($"Half-Life 3: установка… {Math.Clamp(100 - (int) (left * 10f / cart.FuseSeconds), 1, 99)}%", loader, PopupType.LargeCaution);
        }
    }
}
