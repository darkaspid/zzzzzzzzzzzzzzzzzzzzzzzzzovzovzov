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
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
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

public abstract partial class OsouSystemBase : EntitySystem
{
    [Dependency] IComponentFactory CompFactory = default!;
    [Dependency] protected InventorySystem Inv = default!;

    protected bool HasByName(EntityUid uid, string name)
        => CompFactory.TryGetRegistration(name, out var reg) && EntityManager.HasComponent(uid, reg.Type);

    protected bool TryAddByName(EntityUid uid, string name)
    {
        if (!CompFactory.TryGetRegistration(name, out var reg)) return false;
        if (EntityManager.HasComponent(uid, reg.Type)) return true;
        var comp = (Component) CompFactory.GetComponent(reg);
        EntityManager.AddComponent(uid, comp);
        return true;
    }

    protected void RemByName(EntityUid uid, string name)
    {
        if (CompFactory.TryGetRegistration(name, out var reg)) EntityManager.RemoveComponent(uid, reg.Type);
    }

    /// <summary>«Свой» = носит хотя бы один предмет ОСОУ.</summary>
    public void RefreshMember(EntityUid wearer)
    {
        var any = false;
        if (Inv.TryGetContainerSlotEnumerator(wearer, out var en))
        {
            while (en.MoveNext(out var slot))
            {
                var e = slot.ContainedEntity;
                if (e != null && (HasComp<OsouSuitComponent>(e.Value) || HasComp<OsouVisorComponent>(e.Value)
                    || HasComp<OsouBootsComponent>(e.Value) || HasComp<OsouHeadsetComponent>(e.Value)))
                    any = true;
            }
        }
        if (any) EnsureComp<OsouMemberComponent>(wearer); else RemComp<OsouMemberComponent>(wearer);
    }

    protected bool IsMember(EntityUid uid) => HasComp<OsouMemberComponent>(uid);

    [Dependency] Robust.Shared.Prototypes.IPrototypeManager _fxProto = default!;
    [Dependency] Robust.Shared.Audio.Systems.SharedAudioSystem _fxAudio = default!;

    /// <summary>Эффект, прикреплённый к сущности (следует за ней).</summary>
    protected void Fx(string proto, EntityUid at)
    {
        if (Deleted(at) || !_fxProto.HasIndex<Robust.Shared.Prototypes.EntityPrototype>(proto)) return;
        EntityManager.SpawnEntity(proto, new Robust.Shared.Map.EntityCoordinates(at, System.Numerics.Vector2.Zero));
    }

    /// <summary>Эффект в точке сущности, не следующий за ней.</summary>
    protected void FxWorld(string proto, EntityUid at)
    {
        if (Deleted(at) || !_fxProto.HasIndex<Robust.Shared.Prototypes.EntityPrototype>(proto)) return;
        EntityManager.SpawnEntity(proto, Transform(at).Coordinates);
    }

    protected void Snd(string path, EntityUid at)
    {
        if (string.IsNullOrEmpty(path) || Deleted(at)) return;
        _fxAudio.PlayPvs(new Robust.Shared.Audio.SoundPathSpecifier(path), at);
    }
}