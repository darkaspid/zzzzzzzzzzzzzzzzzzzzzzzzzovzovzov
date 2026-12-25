// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server.Explosion.EntitySystems;
using Content.Shared._Goobstation.Trigger;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Examine;
using Content.Shared.Inventory.Events;
using Content.Shared.Popups;
using Content.Shared.Trigger;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.Trigger;

public sealed partial class ExplosiveDeviceSystem : EntitySystem
{
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ExplosiveDeviceComponent, MapInitEvent>((u, c, _) => UpdateVisuals((u, c)));
        SubscribeLocalEvent<ExplosiveDeviceComponent, GetVerbsEvent<AlternativeVerb>>(OnVerbs);
        SubscribeLocalEvent<ExplosiveDeviceComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<ExplosiveDeviceComponent, TriggerEvent>(OnTrigger);
        SubscribeLocalEvent<ExplosiveDeviceComponent, EntRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<ExplosiveDeviceComponent, ContainerIsRemovingAttemptEvent>(OnRemoveAttempt);
        SubscribeLocalEvent<ExplosiveDeviceComponent, BeingUnequippedAttemptEvent>(OnUnequipAttempt);
    }

    private void OnUnequipAttempt(Entity<ExplosiveDeviceComponent> ent, ref BeingUnequippedAttemptEvent args)
    {
        if (!ent.Comp.UnremovableUntilDisarmed)
            return;

        if (ent.Comp.Armed || ent.Comp.ArmAt != null)
        {
            args.Reason = "explosive-device-unequip-locked";
            args.Cancel();
        }
    }

    private void OnRemoveAttempt(Entity<ExplosiveDeviceComponent> ent, ref ContainerIsRemovingAttemptEvent args)
    {
        if (args.Container.ID != ent.Comp.TriggerSlot)
            return;

        if (ent.Comp.RequiresWireDisarm && (ent.Comp.Armed || ent.Comp.ArmAt != null))
            args.Cancel();
    }

    private void OnTrigger(Entity<ExplosiveDeviceComponent> ent, ref TriggerEvent args)
    {
        if (args.Key != null && args.Key != "trigger")
            return;

        if (!ent.Comp.Armed)
            return;

        Detonate(ent, args.User);
        args.Handled = true;
    }

    private void OnRemoved(Entity<ExplosiveDeviceComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.TriggerSlot)
            return;

        ent.Comp.Armed = false;
        ent.Comp.ArmAt = null;
        UpdateVisuals(ent);
    }

    private void OnExamined(Entity<ExplosiveDeviceComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ent.Comp.Armed ? "explosive-device-examine-armed" : "explosive-device-examine-safe"));
    }

    private void OnVerbs(Entity<ExplosiveDeviceComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var comp = ent.Comp;
        if (!args.CanAccess || !args.CanInteract || comp.Detonated)
            return;

        var user = args.User;

        if (comp.Armed || comp.ArmAt != null)
        {
            if (!comp.RequiresWireDisarm)
            {
                args.Verbs.Add(new AlternativeVerb
                {
                    Text = Loc.GetString(comp.Armed ? "explosive-device-verb-disarm" : "explosive-device-verb-cancel-arming"),
                    Priority = 3,
                    Act = () => Disarm(ent, user)
                });
            }
        }
        else if (HasTrigger(ent))
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("explosive-device-verb-arm", ("time", comp.ArmDelay)),
                Priority = 3,
                Act = () => StartArming(ent, user)
            });
        }

        if (!comp.AllowManualDetonation || comp.FuseAt != null)
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("explosive-device-verb-detonate"),
            Priority = 2,
            ConfirmationPopup = true,
            Act = () => Detonate(ent, user)
        });

        if (comp.FuseTime > 0f)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("explosive-device-verb-fuse", ("time", comp.FuseTime)),
                Priority = 1,
                ConfirmationPopup = true,
                Act = () => StartFuse(ent, user)
            });
        }
    }

    private bool HasTrigger(Entity<ExplosiveDeviceComponent> ent)
    {
        return _container.TryGetContainer(ent, ent.Comp.TriggerSlot, out var c) && c.ContainedEntities.Count > 0;
    }

    private void StartArming(Entity<ExplosiveDeviceComponent> ent, EntityUid user)
    {
        ent.Comp.ArmAt = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.ArmDelay);
        ent.Comp.NextBeep = _timing.CurTime;
        ent.Comp.User = user;
        _popup.PopupEntity(Loc.GetString("explosive-device-arming"), ent, user);
        _adminLog.Add(LogType.Trigger, LogImpact.Medium, $"{ToPrettyString(user):user} started arming {ToPrettyString(ent):entity}");
    }

    public void ForceDisarm(EntityUid uid, EntityUid? user = null)
    {
        if (!TryComp<ExplosiveDeviceComponent>(uid, out var comp))
            return;

        Disarm((uid, comp), user);
    }

    public void ForceDetonate(EntityUid uid, EntityUid? user = null)
    {
        if (!TryComp<ExplosiveDeviceComponent>(uid, out var comp))
            return;

        Detonate((uid, comp), user);
    }

    private void Disarm(Entity<ExplosiveDeviceComponent> ent, EntityUid? user)
    {
        ent.Comp.Armed = false;
        ent.Comp.ArmAt = null;
        ent.Comp.FuseAt = null;
        UpdateVisuals(ent);
        if (user != null)
        {
            _popup.PopupEntity(Loc.GetString("explosive-device-disarmed"), ent, user.Value);
            _adminLog.Add(LogType.Trigger, LogImpact.Medium, $"{ToPrettyString(user.Value):user} disarmed {ToPrettyString(ent):entity}");
        }
    }

    private void StartFuse(Entity<ExplosiveDeviceComponent> ent, EntityUid user)
    {
        ent.Comp.FuseAt = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.FuseTime);
        ent.Comp.NextBeep = _timing.CurTime;
        ent.Comp.User = user;
        _popup.PopupEntity(Loc.GetString("explosive-device-fuse-started"), ent, user);
        _adminLog.Add(LogType.Trigger, LogImpact.High, $"{ToPrettyString(user):user} lit the fuse of {ToPrettyString(ent):entity}");
    }

    private void Detonate(Entity<ExplosiveDeviceComponent> ent, EntityUid? user)
    {
        if (ent.Comp.Detonated)
            return;

        ent.Comp.Detonated = true;
        _adminLog.Add(LogType.Explosion, LogImpact.High, $"{ToPrettyString(ent):entity} detonated. User: {ToPrettyString(user):user}");
        _explosion.TriggerExplosive(ent.Owner, user: user);
    }

    private void UpdateVisuals(Entity<ExplosiveDeviceComponent> ent)
    {
        _appearance.SetData(ent, ExplosiveDeviceVisuals.Armed, ent.Comp.Armed);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ExplosiveDeviceComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Detonated || (comp.ArmAt == null && comp.FuseAt == null))
                continue;

            if (comp.NextBeep <= now)
            {
                if (comp.BeepSound != null)
                    _audio.PlayPvs(comp.BeepSound, uid);
                comp.NextBeep = now + TimeSpan.FromSeconds(comp.FuseAt != null ? 0.5 : 1.0);
            }

            if (comp.FuseAt is { } fuse && now >= fuse)
            {
                Detonate((uid, comp), comp.User);
                continue;
            }

            if (comp.ArmAt is { } arm && now >= arm)
            {
                comp.ArmAt = null;
                comp.Armed = true;
                UpdateVisuals((uid, comp));
                _popup.PopupEntity(Loc.GetString("explosive-device-armed"), uid, PopupType.Small);
            }
        }
    }
}
