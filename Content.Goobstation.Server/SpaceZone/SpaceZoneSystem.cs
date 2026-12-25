// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Goobstation.Maths.FixedPoint;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Maps;
using Content.Shared.Stunnable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Общие хелперы космоса + выдача компонентов гуманоидам.
/// </summary>
public sealed partial class SpaceZoneSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmos = default!;
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private TurfSystem _turf = default!;

    /// <summary>Давление (кПа) ниже которого считаем вакуумом.</summary>
    public const float VacuumKpa = 5f;

    public override void Initialize()
    {
        SubscribeLocalEvent<HumanoidAppearanceComponent, MapInitEvent>(OnHumanoidInit);
    }

    private void OnHumanoidInit(Entity<HumanoidAppearanceComponent> ent, ref MapInitEvent args)
    {
        EnsureComp<SpaceStatusComponent>(ent);
        EnsureComp<SpaceDoseComponent>(ent);
        EnsureComp<SpaceAdaptationComponent>(ent);
    }

    public bool IsSpaceTile(Tile tile)
        => tile.IsEmpty || _turf.IsSpace(tile);

    /// <summary>Сущность на открытом космосе: вне грида либо на тайле-космосе. Корпус станции = убежище.</summary>
    public bool IsOnOpenSpace(EntityUid uid, TransformComponent? xform = null)
    {
        if (!Resolve(uid, ref xform) || xform.MapUid == null)
            return false;
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return true;
        return IsSpaceTile(_map.GetTileRef(grid, gridComp, xform.Coordinates).Tile);
    }

    public bool IsInVacuum(EntityUid uid)
    {
        var mix = _atmos.GetContainingMixture(uid);
        return mix == null || mix.Pressure < VacuumKpa;
    }

    /// <summary>Давление тайла в кПа; null = тайл газонепроницаем (стена).</summary>
    public float? TilePressure(EntityUid grid, MapGridComponent comp, Vector2i tile)
    {
        if (_atmos.IsTileAirBlocked(grid, tile, mapGridComp: comp))
            return null;
        return _atmos.GetTileMixture(grid, null, tile)?.Pressure ?? 0f;
    }

    public void Knockout(EntityUid uid, float seconds)
        => _stun.TryAddParalyzeDuration(uid, TimeSpan.FromSeconds(seconds)); // если сигнатура другая — правится здесь

    public void Hurt(EntityUid uid, string damageType, float amount)
    {
        var spec = new DamageSpecifier();
        spec.DamageDict[damageType] = FixedPoint2.New(amount);
        _damageable.TryChangeDamage(uid, spec, true);
    }
}
