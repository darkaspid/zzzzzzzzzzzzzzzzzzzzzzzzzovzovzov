using System.Numerics;
using Content.Server.Chat.Systems;
using Content.Shared._Portal.Turrets;
using Content.Shared.Chat;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Throwing;
using Content.Shared.Verbs;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Portal.Turrets;

public sealed partial class PortalTurretSystem : EntitySystem
{
    [Dependency] ChatSystem _chat = default!;
    [Dependency] DamageableSystem _damageable = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] SharedGunSystem _gun = default!;
    [Dependency] SharedPhysicsSystem _physics = default!;
    [Dependency] SharedTransformSystem _transform = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PortalTurretComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<PortalTurretComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
    }

    private void OnMapInit(EntityUid uid, PortalTurretComponent comp, MapInitEvent args)
    {
        if (TryComp<DamageableComponent>(uid, out var dmg))
            comp.LastDamage = Snapshot(dmg);

        comp.NextScan = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(0.2f, 1f));
        SetState(uid, comp, PortalTurretState.Idle);
    }

    private void OnGetVerbs(EntityUid uid, PortalTurretComponent comp, GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || comp.State == PortalTurretState.Dead)
            return;

        var user = args.User;

        if (comp.State is PortalTurretState.Tipped or PortalTurretState.Disabled)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("portal-turret-verb-restore"),
                Priority = 2,
                Act = () => Restore(uid, comp, user)
            });
            return;
        }

        if (comp.CanTip)
        {
            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString("portal-turret-verb-push"),
                Priority = 1,
                Act = () => TipOver(uid, comp, user)
            });
        }

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("portal-turret-verb-disable"),
            Priority = 0,
            Act = () => Disable(uid, comp, user)
        });
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<PortalTurretComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (comp.State == PortalTurretState.Dead)
                continue;

            if (CheckHeld(uid, comp, now))
                continue;

            CheckThrown(uid, comp);
            CheckDamage(uid, comp, xform);

            if (comp.State == PortalTurretState.Dead)
                continue;

            if (comp.Kind == PortalTurretKind.Franken)
                ThinkFranken(uid, comp, now);
            else
                ThinkTurret(uid, comp, xform, now);
        }
    }

    // ------------------------------------------------------------ состояния

    private void ThinkTurret(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, TimeSpan now)
    {
        switch (comp.State)
        {
            case PortalTurretState.Idle:
            {
                if (now < comp.NextScan)
                    break;

                comp.NextScan = now + TimeSpan.FromSeconds(0.4);
                var target = FindTarget(uid, comp, xform, out var blocked);
                if (target != null)
                {
                    Acquire(uid, comp, target.Value, now, false);
                }
                else if (blocked != null && now >= comp.NextBlockedSpeech)
                {
                    // игрок виден, но между ними стекло/окно
                    comp.NextBlockedSpeech = now + TimeSpan.FromSeconds(6);
                    Say(uid, comp, "blocked", blocked, true);
                }
                else if (comp.Kind == PortalTurretKind.Defective && _random.Prob(0.04f))
                {
                    Say(uid, comp, "laugh");
                }
                break;
            }
            case PortalTurretState.Deploying:
                if (now >= comp.StateEnds)
                {
                    SetState(uid, comp, PortalTurretState.Active);
                    comp.LastSeen = now;
                    comp.NextFire = now + TimeSpan.FromSeconds(comp.LockTime);
                    if (comp.Kind == PortalTurretKind.Defective)
                        Say(uid, comp, "beforefail", comp.Target, true);
                }
                break;
            case PortalTurretState.Active:
                ThinkActive(uid, comp, xform, now);
                break;
            case PortalTurretState.Searching:
                ThinkSearching(uid, comp, xform, now);
                break;
            case PortalTurretState.Tipped:
                ThinkTipped(uid, comp, xform, now);
                break;
        }
    }

    private void Acquire(EntityUid uid, PortalTurretComponent comp, EntityUid target, TimeSpan now, bool instant)
    {
        comp.Target = target;
        comp.LastSeen = now;
        Face(uid, target);
        _audio.PlayPvs(comp.AlertSound, uid);

        if (instant)
        {
            SetState(uid, comp, PortalTurretState.Active);
            comp.NextFire = now + TimeSpan.FromSeconds(0.3);
        }
        else
        {
            comp.StateEnds = now + TimeSpan.FromSeconds(comp.DeployTime);
            SetState(uid, comp, PortalTurretState.Deploying);
            _audio.PlayPvs(comp.DeploySound, uid);
        }

        var cat = "active";
        if (comp.Kind == PortalTurretKind.Defective)
        {
            if (HasComp<PortalWheatleyTargetComponent>(target))
                cat = "wheatley";
            else if (HasComp<BorgChassisComponent>(target))
                cat = "glados";
            else
                cat = "response";
        }

        Say(uid, comp, cat, target, true);
    }

    private void ThinkActive(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, TimeSpan now)
    {
        if (comp.Target is { } target && CanKeepTarget(uid, comp, xform, target))
        {
            comp.LastSeen = now;
            Face(uid, target);
            if (now >= comp.NextFire)
            {
                comp.NextFire = now + TimeSpan.FromSeconds(comp.FireDelay);
                Fire(uid, comp, xform, target);
            }
            return;
        }

        if (now >= comp.NextScan)
        {
            comp.NextScan = now + TimeSpan.FromSeconds(0.3);
            var other = FindTarget(uid, comp, xform, out _);
            if (other != null)
            {
                comp.Target = other;
                comp.LastSeen = now;
                return;
            }
        }

        if ((now - comp.LastSeen).TotalSeconds < comp.LoseTargetTime)
            return;

        comp.Target = null;
        comp.StateEnds = now + TimeSpan.FromSeconds(comp.SearchTime);
        comp.NextPing = now + TimeSpan.FromSeconds(3);
        comp.SearchBase = _transform.GetWorldRotation(uid);
        SetState(uid, comp, PortalTurretState.Searching);
        Say(uid, comp, "lost", null, true);
    }

    private void ThinkSearching(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, TimeSpan now)
    {
        _transform.SetWorldRotation(uid, comp.SearchBase + new Angle(Math.Sin(now.TotalSeconds * 1.4) * 1.1));

        if (now >= comp.NextPing)
        {
            comp.NextPing = now + TimeSpan.FromSeconds(3.5);
            _audio.PlayPvs(comp.PingSound, uid);
            Say(uid, comp, "searching");
        }

        if (now >= comp.NextScan)
        {
            comp.NextScan = now + TimeSpan.FromSeconds(0.4);
            var target = FindTarget(uid, comp, xform, out _);
            if (target != null)
            {
                Acquire(uid, comp, target.Value, now, true);
                return;
            }
        }

        if (now >= comp.StateEnds)
        {
            SetState(uid, comp, PortalTurretState.Idle);
            _audio.PlayPvs(comp.RetractSound, uid);
        }
    }

    private void ThinkTipped(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, TimeSpan now)
    {
        // упавшая обычная турель стреляет впустую, пока не отключится
        if (comp.Kind == PortalTurretKind.Normal && now >= comp.NextFire)
        {
            comp.NextFire = now + TimeSpan.FromSeconds(0.2);
            var from = _transform.GetMapCoordinates(uid, xform);
            _audio.PlayPvs(comp.FireSound, uid);
            SpawnTracer(comp, from, _random.NextAngle().ToVec(), _random.NextFloat(2f, 6f));
        }

        if (now < comp.StateEnds)
            return;

        SetState(uid, comp, PortalTurretState.Disabled);
        _audio.PlayPvs(comp.RetractSound, uid);
        Say(uid, comp, "disabled", null, true);
    }

    private void ThinkFranken(EntityUid uid, PortalTurretComponent comp, TimeSpan now)
    {
        switch (comp.State)
        {
            case PortalTurretState.Idle:
            {
                if (now < comp.NextWander)
                    break;

                comp.NextWander = now + TimeSpan.FromSeconds(_random.NextFloat(1.5f, 4f));
                var walkDir = _random.NextAngle().ToVec();
                _physics.SetLinearVelocity(uid, walkDir * 1.1f);
                _transform.SetWorldRotation(uid, walkDir.ToWorldAngle());
                comp.StateEnds = now + TimeSpan.FromSeconds(_random.NextFloat(0.6f, 1.4f));
                SetState(uid, comp, PortalTurretState.Active);
                break;
            }
            case PortalTurretState.Active:
                if (now >= comp.StateEnds)
                {
                    _physics.SetLinearVelocity(uid, Vector2.Zero);
                    SetState(uid, comp, PortalTurretState.Idle);
                }
                break;
            case PortalTurretState.Tipped:
                if (now >= comp.StateEnds)
                    SetState(uid, comp, PortalTurretState.Idle); // сама встаёт обратно
                break;
        }
    }

    // ------------------------------------------------------------ действия

    private void Fire(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, EntityUid target)
    {
        var from = _transform.GetMapCoordinates(uid, xform);
        var to = _transform.GetMapCoordinates(target).Position;
        var delta = to - from.Position;
        var dist = delta.Length();
        if (dist < 0.05f)
            return;

        var dir = delta / dist;

        switch (comp.Kind)
        {
            case PortalTurretKind.Rocket:
            {
                if (comp.Projectile == null)
                    return;
                _audio.PlayPvs(comp.FireSound, uid);
                var rocket = Spawn(comp.Projectile.Value, new MapCoordinates(from.Position + dir * 0.7f, from.MapId));
                _gun.ShootProjectile(rocket, dir, Vector2.Zero, uid, uid, comp.ProjectileSpeed);
                break;
            }
            case PortalTurretKind.Hover:
                SpawnBeam(comp, from, dir, dist);
                if (_random.Prob(0.3f))
                    _audio.PlayPvs(comp.FireSound, uid);
                _damageable.TryChangeDamage(target, new DamageSpecifier(comp.Damage), origin: uid);
                break;
            case PortalTurretKind.Defective:
                // боеприпасов нет: только щёлк-щёлк
                _audio.PlayPvs(comp.FireSound, uid);
                Say(uid, comp, _random.Prob(0.35f) ? "afterfail" : "click");
                break;
            default:
                _audio.PlayPvs(comp.FireSound, uid);
                SpawnTracer(comp, from, dir, dist);
                if (_random.Prob(comp.HitChance))
                    _damageable.TryChangeDamage(target, new DamageSpecifier(comp.Damage), origin: uid);
                break;
        }
    }

    private void TipOver(EntityUid uid, PortalTurretComponent comp, EntityUid? user)
    {
        if (!comp.CanTip || comp.State is PortalTurretState.Tipped or PortalTurretState.Disabled or PortalTurretState.Dead)
            return;

        var now = _timing.CurTime;
        comp.Target = null;
        comp.NextFire = now;
        comp.StateEnds = now + TimeSpan.FromSeconds(comp.TipTime);
        SetState(uid, comp, PortalTurretState.Tipped);
        _audio.PlayPvs(comp.AlarmSound, uid);
        Say(uid, comp, "knocked", user, true);
    }

    private void Disable(EntityUid uid, PortalTurretComponent comp, EntityUid? user)
    {
        comp.Target = null;
        SetState(uid, comp, PortalTurretState.Disabled);
        _audio.PlayPvs(comp.RetractSound, uid);
        Say(uid, comp, "disabled", user, true);
    }

    private void Restore(EntityUid uid, PortalTurretComponent comp, EntityUid? user)
    {
        comp.Target = null;
        comp.NextScan = _timing.CurTime + TimeSpan.FromSeconds(1);
        SetState(uid, comp, PortalTurretState.Idle);
        _audio.PlayPvs(comp.ActivateSound, uid);
        Say(uid, comp, "startup", user, true);
    }

    private void Kill(EntityUid uid, PortalTurretComponent comp)
    {
        comp.Target = null;
        SetState(uid, comp, PortalTurretState.Dead);
        _audio.PlayPvs(comp.DeathSound, uid);
        Say(uid, comp, "death", null, true);

        foreach (var other in _lookup.GetEntitiesInRange<PortalTurretComponent>(Transform(uid).Coordinates, 8f))
        {
            if (other.Owner == uid || other.Comp.State == PortalTurretState.Dead)
                continue;
            Say(other.Owner, other.Comp, "otherdeath");
        }
    }

    // ------------------------------------------------------------ опрос состояния (без событий — меньше зависимости от версии)

    private bool CheckHeld(EntityUid uid, PortalTurretComponent comp, TimeSpan now)
    {
        var holder = (EntityUid?) null;
        if (_container.TryGetContainingContainer(uid, out var container) && HasComp<HandsComponent>(container.Owner))
            holder = container.Owner;

        var held = holder != null;
        if (held && !comp.Held)
        {
            comp.Held = true;
            comp.Target = null;
            if (comp.State is PortalTurretState.Active or PortalTurretState.Deploying or PortalTurretState.Searching)
                SetState(uid, comp, PortalTurretState.Idle);
            _audio.PlayPvs(comp.AlarmSound, uid);
            Say(uid, comp, "pickup", holder, true);
        }
        else if (!held && comp.Held)
        {
            comp.Held = false;
            comp.NextScan = now + TimeSpan.FromSeconds(1);
            Say(uid, comp, "passed", null, true);
        }

        return held;
    }

    private void CheckThrown(EntityUid uid, PortalTurretComponent comp)
    {
        var flying = HasComp<ThrownItemComponent>(uid);
        if (flying == comp.Flying)
            return;

        comp.Flying = flying;
        if (flying)
        {
            comp.Target = null;
            if (comp.State is PortalTurretState.Active or PortalTurretState.Deploying or PortalTurretState.Searching)
                SetState(uid, comp, PortalTurretState.Idle);
            Say(uid, comp, "launched", null, true);
        }
        else
        {
            TipOver(uid, comp, null); // приземлилась — упала
        }
    }

    private void CheckDamage(EntityUid uid, PortalTurretComponent comp, TransformComponent xform)
    {
        if (!TryComp<DamageableComponent>(uid, out var dmg))
            return;

        var cur = Snapshot(dmg);
        var heat = Delta(cur, comp.LastDamage, "Heat");
        var caustic = Delta(cur, comp.LastDamage, "Caustic") + Delta(cur, comp.LastDamage, "Radiation");
        var blunt = Delta(cur, comp.LastDamage, "Blunt");
        var pierce = Delta(cur, comp.LastDamage, "Piercing") + Delta(cur, comp.LastDamage, "Slash");
        comp.LastDamage = cur;

        if (dmg.TotalDamage.Float() >= comp.Health)
        {
            Kill(uid, comp);
            return;
        }

        if (heat > 0)
            Say(uid, comp, "heat");
        else if (caustic > 0)
            Say(uid, comp, "dissolve");
        else if (blunt >= 1f && _lookup.GetEntitiesInRange<DoorComponent>(xform.Coordinates, 0.9f).Count > 0)
            Say(uid, comp, "crushed");
        else if (blunt >= comp.TipDamage)
            TipOver(uid, comp, null);
        else if (pierce > 0)
            Say(uid, comp, "shot");
    }

    private static Dictionary<string, float> Snapshot(DamageableComponent dmg)
    {
        var d = new Dictionary<string, float>();
        foreach (var (k, v) in dmg.Damage.DamageDict)
            d[k] = v.Float();
        return d;
    }

    private static float Delta(Dictionary<string, float> now, Dictionary<string, float> last, string type)
    {
        return now.GetValueOrDefault(type) - last.GetValueOrDefault(type);
    }

    private void Face(EntityUid uid, EntityUid target)
    {
        var d = _transform.GetMapCoordinates(target).Position - _transform.GetMapCoordinates(uid).Position;
        if (d.LengthSquared() < 0.01f)
            return;
        _transform.SetWorldRotation(uid, d.ToWorldAngle());
    }

    // ------------------------------------------------------------ цели и лучи

    private EntityUid? FindTarget(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, out EntityUid? blocked)
    {
        blocked = null;
        var from = _transform.GetMapCoordinates(uid, xform);
        EntityUid? best = null;
        var bestDist = float.MaxValue;

        foreach (var ent in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, comp.Range))
        {
            var t = ent.Owner;
            if (t == uid || HasComp<PortalTurretComponent>(t) || HasComp<PortalTurretIgnoreComponent>(t))
                continue;
            if (!_mobState.IsAlive(t, ent.Comp))
                continue;

            var to = _transform.GetMapCoordinates(t);
            if (to.MapId != from.MapId)
                continue;

            var dist = (to.Position - from.Position).Length();
            if (dist < 0.1f)
                continue;

            if (RayBlocked(uid, t, from, to.Position, CollisionGroup.Opaque))
                continue;

            // виден, но пули не проходят (окно) — турель "видит" игрока за стеклом
            if (RayBlocked(uid, t, from, to.Position, CollisionGroup.BulletImpassable))
            {
                blocked ??= t;
                continue;
            }

            if (dist < bestDist)
            {
                bestDist = dist;
                best = t;
            }
        }

        return best;
    }

    private bool CanKeepTarget(EntityUid uid, PortalTurretComponent comp, TransformComponent xform, EntityUid target)
    {
        if (!Exists(target) || TerminatingOrDeleted(target))
            return false;
        if (!TryComp<MobStateComponent>(target, out var ms) || !_mobState.IsAlive(target, ms))
            return false;

        var from = _transform.GetMapCoordinates(uid, xform);
        var to = _transform.GetMapCoordinates(target);
        if (to.MapId != from.MapId)
            return false;
        if ((to.Position - from.Position).Length() > comp.Range + 1f)
            return false;

        return !RayBlocked(uid, target, from, to.Position, CollisionGroup.Opaque)
               && !RayBlocked(uid, target, from, to.Position, CollisionGroup.BulletImpassable);
    }

    private bool RayBlocked(EntityUid self, EntityUid target, MapCoordinates from, Vector2 toPos, CollisionGroup group)
    {
        var delta = toPos - from.Position;
        var dist = delta.Length();
        if (dist <= 0.01f)
            return false;

        var ray = new CollisionRay(from.Position, Vector2.Normalize(delta), (int) group);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, dist, self, false))
        {
            var e = hit.HitEntity;
            if (e == target || e == self || HasComp<MobStateComponent>(e) || HasComp<PortalTurretComponent>(e))
                continue;
            return true;
        }

        return false;
    }

    private void SpawnTracer(PortalTurretComponent comp, MapCoordinates from, Vector2 dir, float dist)
    {
        if (comp.Tracer == null)
            return;

        var d = dist <= 0.8f ? dist * 0.5f : _random.NextFloat(0.6f, dist);
        var ent = Spawn(comp.Tracer.Value, new MapCoordinates(from.Position + dir * d, from.MapId));
        _transform.SetWorldRotation(ent, dir.ToWorldAngle());
    }

    private void SpawnBeam(PortalTurretComponent comp, MapCoordinates from, Vector2 dir, float dist)
    {
        if (comp.Tracer == null)
            return;

        var n = (int) MathF.Ceiling(dist);
        for (var i = 0; i < n; i++)
        {
            var ent = Spawn(comp.Tracer.Value, new MapCoordinates(from.Position + dir * (i + 0.5f), from.MapId));
            _transform.SetWorldRotation(ent, dir.ToWorldAngle());
        }
    }

    // ------------------------------------------------------------ речь

    private void Say(EntityUid uid, PortalTurretComponent comp, string cat, EntityUid? target = null, bool force = false)
    {
        if (!comp.CanSpeak)
            return;

        if (comp.LineMap.TryGetValue(cat, out var mapped))
            cat = mapped;

        if (!comp.Lines.TryGetValue(cat, out var count) || count <= 0)
            return;

        var now = _timing.CurTime;
        if (!force && now < comp.NextSpeak)
            return;

        comp.NextSpeak = now + TimeSpan.FromSeconds(comp.SpeechCooldown);

        var key = $"portal-turret-{comp.LinePrefix}-{cat}-{_random.Next(1, count + 1)}";
        var text = Loc.GetString(key, ("target", target ?? uid));

        // единственное место, зависящее от версии ChatSystem
        _chat.TrySendInGameICMessage(uid, text, InGameICChatType.Speak, ChatTransmitRange.Normal, hideLog: true, checkRadioPrefix: false);
    }

    private void SetState(EntityUid uid, PortalTurretComponent comp, PortalTurretState state)
    {
        comp.State = state;
        _appearance.SetData(uid, PortalTurretVisuals.State, state);
    }
}