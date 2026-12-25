// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._Goobstation.StrategicLaunchers;
using Content.Shared._Mono.ShipGuns;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.Projectiles;
using Content.Shared.Verbs;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Goobstation.StrategicLaunchers;

public sealed partial class StrategicLauncherSystem : EntitySystem
{
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] ItemSlotsSystem _itemSlots = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] PowerReceiverSystem _power = default!;
    [Dependency] GunSystem _gun = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] IRobustRandom _random = default!;

    private float _loadAccumulator;
    private const float LoadInterval = 0.4f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StrategicLauncherComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<StrategicLauncherComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<StrategicAmmoComponent, GetVerbsEvent<AlternativeVerb>>(OnAmmoVerbs);
    }

    private const string CrewContainerId = "apex_crew";

    private void OnAmmoVerbs(EntityUid uid, StrategicAmmoComponent component, GetVerbsEvent<AlternativeVerb> args)
    {
        if (component.CrewCapacity <= 0 || !args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("strategic-capsule-board"),
            Act = () =>
            {
                var crew = _container.EnsureContainer<Container>(uid, CrewContainerId);
                if (crew.ContainedEntities.Count < component.CrewCapacity && !_container.IsEntityInContainer(user))
                    _container.Insert(user, crew);
            },
        });
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("strategic-capsule-unload"),
            Act = () => UnloadCrewFrom(uid),
        });
    }

    private void UnloadCrewFrom(EntityUid uid, MapCoordinates? where = null)
    {
        if (!_container.TryGetContainer(uid, CrewContainerId, out var crew))
            return;

        var drop = where ?? _xform.GetMapCoordinates(uid);
        foreach (var mob in crew.ContainedEntities.ToArray())
        {
            _container.Remove(mob, crew, force: true);
            _xform.SetMapCoordinates(mob, drop);
        }
    }

    private void OnMapInit(EntityUid uid, StrategicLauncherComponent component, MapInitEvent args)
    {
        EnsureComp<ItemSlotsComponent>(uid);

        for (var i = 1; i <= component.MagazineSlots; i++)
        {
            var id = $"mag{i}";
            if (_itemSlots.TryGetSlot(uid, id, out _))
                continue;

            _itemSlots.AddItemSlot(uid, id, new ItemSlot
            {
                Name = "strategic-launcher-magazine-slot",
                Swap = false,
                Whitelist = new Content.Shared.Whitelist.EntityWhitelist
                {
                    Components = new[] { "StrategicAmmo" },
                },
            });
        }
    }

    private void OnExamined(EntityUid uid, StrategicLauncherComponent component, ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        var loaded = CountLoaded(uid, component);
        var cooldown = MathF.Max(0f, (float)(component.NextFire - _timing.CurTime).TotalSeconds);
        args.PushMarkup(Loc.GetString("strategic-launcher-examine",
            ("loaded", loaded),
            ("capacity", component.MagazineSlots),
            ("cooldown", cooldown.ToString("0.0"))));
    }

    public int CountLoaded(EntityUid uid, StrategicLauncherComponent component)
    {
        var count = 0;
        for (var i = 1; i <= component.MagazineSlots; i++)
        {
            if (_itemSlots.TryGetSlot(uid, $"mag{i}", out var slot) && slot.HasItem)
                count++;
        }
        return count;
    }

    public int CountAmmoOfCaliber(EntityUid uid, StrategicLauncherComponent component, StrategicCaliber caliber)
    {
        var count = 0;
        for (var i = 1; i <= component.MagazineSlots; i++)
        {
            if (!_itemSlots.TryGetSlot(uid, $"mag{i}", out var slot) || slot.Item is not { } item)
                continue;
            if (TryComp<StrategicAmmoComponent>(item, out var ammo) && ammo.Caliber == caliber)
                count++;
        }
        return count;
    }

    public bool HasLoadedAmmo(EntityUid uid, out string ammoName, out int count)
    {
        ammoName = Loc.GetString("strategic-launcher-empty");
        count = 0;
        if (!TryComp<StrategicLauncherComponent>(uid, out var launcher))
            return false;

        for (var i = 1; i <= launcher.MagazineSlots; i++)
        {
            if (!_itemSlots.TryGetSlot(uid, $"mag{i}", out var slot) || slot.Item is not { } item)
                continue;
            if (!TryComp<StrategicAmmoComponent>(item, out var ammo) || ammo.Caliber != launcher.Caliber)
                continue;
            if (count == 0)
                ammoName = MetaData(item).EntityName;
            count++;
        }

        return count > 0;
    }

    private bool TryFindCompatibleAmmo(EntityUid uid, StrategicLauncherComponent launcher,
        out string slotId, out EntityUid item, out StrategicAmmoComponent ammo)
    {
        slotId = string.Empty;
        item = default;
        ammo = default!;

        for (var i = 1; i <= launcher.MagazineSlots; i++)
        {
            var id = $"mag{i}";
            if (!_itemSlots.TryGetSlot(uid, id, out var slot) || slot.Item is not { } candidate)
                continue;
            if (!TryComp<StrategicAmmoComponent>(candidate, out var candidateAmmo))
                continue;
            if (candidateAmmo.Caliber != launcher.Caliber)
                continue;

            slotId = id;
            item = candidate;
            ammo = candidateAmmo;
            return true;
        }

        return false;
    }

    public bool HasWaypointAmmo(EntityUid uid, StrategicLauncherComponent launcher)
    {
        for (var i = 1; i <= launcher.MagazineSlots; i++)
        {
            if (!_itemSlots.TryGetSlot(uid, $"mag{i}", out var slot) || slot.Item is not { } item)
                continue;
            if (!TryComp<StrategicAmmoComponent>(item, out var ammo))
                continue;
            if (ammo.Caliber == launcher.Caliber && ammo.WaypointCapable)
                return true;
        }
        return false;
    }

    public bool IsPowered(EntityUid uid)
    {
        if (!TryComp<ApcPowerReceiverComponent>(uid, out var receiver))
            return true;
        return _power.IsPowered(uid, receiver);
    }

    /// <summary>
    /// Fires a loaded physical shell/module from the launcher towards target coordinates.
    /// </summary>
    public bool TryFire(EntityUid launcherUid,
        MapCoordinates target,
        out string? failReason,
        EntityUid? consoleUid = null,
        KuvConsoleComponent? console = null,
        float cooldownMultiplier = 1f,
        float spreadMultiplier = 1f,
        bool twoKeyAuthorized = false)
    {
        failReason = null;

        if (!TryComp<StrategicLauncherComponent>(launcherUid, out var launcher) ||
            !TryComp<TransformComponent>(launcherUid, out var xform))
            return false;

        if (!IsPowered(launcherUid))
        {
            failReason = "strategic-launcher-no-power";
            return false;
        }

        if (_timing.CurTime < launcher.NextFire)
        {
            failReason = "strategic-launcher-cooldown";
            return false;
        }

        var source = _xform.GetMapCoordinates(launcherUid, xform);
        if (source.MapId != target.MapId)
        {
            failReason = "strategic-launcher-different-map";
            return false;
        }

        if (!TryFindCompatibleAmmo(launcherUid, launcher, out var slotId, out var ammoItem, out var ammo))
        {
            failReason = "strategic-launcher-empty";
            return false;
        }

        if (ammo.RequiresTwoKey && !twoKeyAuthorized)
        {
            failReason = "strategic-launcher-needs-two-keys";
            return false;
        }

        if (ammo.Projectile is not { } projectileProto)
        {
            failReason = "strategic-launcher-invalid-ammo";
            return false;
        }

        var delta = target.Position - source.Position;
        if (delta.LengthSquared() < 0.0001f)
            delta = new Vector2(1f, 0f);
        var direction = delta.Normalized();

        var spreadDegrees = Math.Clamp((spreadMultiplier - 1f) * 10f, -8f, 25f);
        if (spreadDegrees > 0f)
        {
            direction = new Angle((_random.NextFloat() - 0.5f) * MathHelper.DegreesToRadians(spreadDegrees)).RotateVec(direction);
        }

        var projectileUid = Spawn(projectileProto, xform.Coordinates);
        if (TryComp<ProjectileComponent>(projectileUid, out var projectile))
        {
            projectile.IgnoredEntities.Add(launcherUid);
            if (xform.GridUid is { } ownGrid)
                projectile.IgnoredEntities.Add(ownGrid);
            if (consoleUid != null)
                projectile.IgnoredEntities.Add(consoleUid.Value);
        }

        // Transfer any boarded crew from the physical capsule item into the projectile.
        var strategicProjectile = EnsureComp<StrategicProjectileComponent>(projectileUid);
        strategicProjectile.LaunchOrigin = source;
        strategicProjectile.Target = target;
        strategicProjectile.MaxDistance = MathF.Max(1f, launcher.Range * 1.3f);
        if (ammo.CrewCapacity > strategicProjectile.CrewCapacity)
            strategicProjectile.CrewCapacity = ammo.CrewCapacity;

        var speed = ammo.Speed > 0f ? ammo.Speed : (launcher.ColdLaunch ? 8f : 20f);
        strategicProjectile.Speed = speed;

        if (_container.TryGetContainer(ammoItem, CrewContainerId, out var ammoCrew) &&
            ammoCrew.ContainedEntities.Count > 0)
        {
            var projCrew = _container.EnsureContainer<Container>(projectileUid, CrewContainerId);
            foreach (var mob in ammoCrew.ContainedEntities.ToArray())
                _container.Insert(mob, projCrew);
        }

        // Consume physical ammo item.
        Del(ammoItem);

        _gun.ShootProjectile(projectileUid, direction, Vector2.Zero, launcherUid, null, speed, target.Position);

        if (ammo.Guided || HasComp<StrategicGuidedComponent>(projectileUid))
        {
            var guided = EnsureComp<StrategicGuidedComponent>(projectileUid);
            // Honour the physical ammo's own flight speed instead of the component's default launch speed.
            guided.LaunchSpeed = speed;
            guided.CurrentSpeed = speed;
            if (guided.MaxSpeed < speed)
                guided.MaxSpeed = speed;
            guided.ButDoNotUseInitialVelocity();
            guided.CursorTarget = target;
            guided.GuidingConsole = consoleUid;
            guided.AutoSeek = console == null;
            guided.TimeSinceCursorUpdate = 0f;
            guided.LastDirection = direction.ToWorldAngle();
            if (console != null)
            {
                guided.Waypoints.AddRange(console.Waypoints);
            }
            // If launched via waypoints, the first waypoint becomes the immediate target.
            if (guided.Waypoints.Count > 0)
                guided.CursorTarget = guided.Waypoints[0];
        }

        var cooldown = launcher.Cooldown * MathF.Max(0.15f, cooldownMultiplier);
        launcher.NextFire = _timing.CurTime + TimeSpan.FromSeconds(cooldown);
        launcher.LastConsole = consoleUid;
        launcher.SpreadMultiplier = spreadMultiplier;

        return true;
    }

    /// <summary>
    /// Spawns an arbitrary strategic projectile at a position.
    /// </summary>
    public EntityUid? SpawnProjectile(EntProtoId proto, EntityCoordinates from, Vector2 direction, EntityUid? weapon, float speed)
    {
        if (direction.LengthSquared() < 0.0001f)
            direction = Vector2.UnitX;

        var projectileUid = Spawn(proto, from);
        if (TryComp<ProjectileComponent>(projectileUid, out var projectile) && weapon != null)
            projectile.IgnoredEntities.Add(weapon.Value);

        if (TryComp<StrategicProjectileComponent>(projectileUid, out var strategic))
        {
            strategic.LaunchOrigin = _xform.ToMapCoordinates(from);
            strategic.Speed = speed;
        }

        _gun.ShootProjectile(projectileUid, direction.Normalized(), Vector2.Zero, weapon, null, speed, null);
        return projectileUid;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _loadAccumulator += frameTime;
        if (_loadAccumulator < LoadInterval)
            return;
        _loadAccumulator = 0f;

        var query = EntityQueryEnumerator<StrategicLauncherComponent, TransformComponent, ItemSlotsComponent>();
        while (query.MoveNext(out var uid, out var launcher, out var xform, out var slots))
        {
            if (!launcher.AutomaticLoading)
                continue;

            var free = false;
            for (var i = 1; i <= launcher.MagazineSlots; i++)
            {
                if (_itemSlots.TryGetSlot(uid, $"mag{i}", out var checkSlot) && !checkSlot.HasItem)
                {
                    free = true;
                    break;
                }
            }

            if (!free)
                continue;

            foreach (var itemEnt in _lookup.GetEntitiesInRange<StrategicAmmoComponent>(xform.Coordinates, launcher.AutoLoadRadius))
            {
                var item = itemEnt.Owner;
                if (TerminatingOrDeleted(item))
                    continue;
                if (itemEnt.Comp.Caliber != launcher.Caliber)
                    continue;
                if (_container.IsEntityInContainer(item))
                    continue;
                if (!_itemSlots.TryGetAvailableSlot((uid, slots), item, null, out var slot, emptyOnly: true))
                    break;
                _itemSlots.TryInsert(uid, slot, item, null);
            }
        }
    }
}

internal static partial class StrategicGuidedExtensions
{
    // Marker helper kept for readability at call-sites; actual initial velocity is overwritten by the guidance system on the next tick.
    public static void ButDoNotUseInitialVelocity(this StrategicGuidedComponent _)
    {
    }
}
