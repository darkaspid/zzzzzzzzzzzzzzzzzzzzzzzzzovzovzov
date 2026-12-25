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
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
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

/// <summary>Обратная связь экипировки: восстановление щита, предупреждения о заряде, искры при критическом заряде.</summary>
public sealed partial class OsouStatusSystem : OsouSystemBase
{
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedPopupSystem _popup = default!;

    private sealed partial class FxState
    {
        public bool ShieldDown;
        public int ChargeTier;
        public TimeSpan NextSpark;
    }

    private readonly Dictionary<EntityUid, FxState> _state = new();
    private TimeSpan _next;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OsouSuitComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnShutdown(EntityUid uid, OsouSuitComponent comp, ComponentShutdown args) => _state.Remove(uid);

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _next) return;
        _next = now + TimeSpan.FromSeconds(0.5);

        var query = EntityQueryEnumerator<OsouSuitComponent>();
        while (query.MoveNext(out var uid, out var s))
        {
            if (s.Wearer is not { } w || Deleted(w)) { _state.Remove(uid); continue; }
            if (!_state.TryGetValue(uid, out var st))
            {
                st = new FxState { ShieldDown = s.Shield <= 0.5f };
                _state[uid] = st;
            }

            // щит: пробой фиксируется в OnDamageModify, здесь — восстановление
            if (!st.ShieldDown && s.Shield <= 0.5f) st.ShieldDown = true;
            else if (st.ShieldDown && s.Shield >= s.MaxShield * 0.5f)
            {
                st.ShieldDown = false;
                Fx("OsouFxShieldUp", w);
                Snd(OsouConfig.SndShieldUp, w);
                _popup.PopupEntity("Энергощит восстановлен.", w, w);
            }

            // заряд мегареактора
            var frac = s.MaxCharge > 0f ? s.Charge / s.MaxCharge : 0f;
            var tier = frac < 0.1f ? 2 : frac < 0.25f ? 1 : 0;
            if (frac > 0.35f) st.ChargeTier = 0;
            if (tier > st.ChargeTier)
            {
                st.ChargeTier = tier;
                Snd(OsouConfig.SndLowCharge, w);
                _popup.PopupEntity(tier == 2
                    ? "КС-6П: КРИТИЧЕСКИЙ заряд мегареактора! Системы отключатся."
                    : "КС-6П: заряд мегареактора ниже 25%.", w, w);
            }
            if (tier == 2 && now >= st.NextSpark)
            {
                st.NextSpark = now + TimeSpan.FromSeconds(2.5);
                Fx("OsouFxSpark", w);
            }
        }
    }
}