// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Popups;
using Content.Shared.Prying.Components;
using Robust.Shared.Map.Components;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Присосанные переборки: перепад давления на створку держит дверь (даже ломом).
/// Приваренные холодной сваркой шлюзы не открываются вообще.
/// </summary>
public sealed partial class PressureDoorSystem : EntitySystem
{
    [Dependency] private SpaceZoneSystem _zone = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    /// <summary>Площадь створки, м².</summary>
    public const float DoorAreaM2 = 2.0f;
    /// <summary>Порог по силе, тонн-сил.</summary>
    public const float MaxOpenTonnes = 0.5f;

    private static readonly Vector2i[][] Axes =
    {
        new[] { new Vector2i(1, 0), new Vector2i(-1, 0) },
        new[] { new Vector2i(0, 1), new Vector2i(0, -1) },
    };

    public override void Initialize()
    {
        SubscribeLocalEvent<DoorComponent, BeforeDoorOpenedEvent>(OnBeforeOpen);
        SubscribeLocalEvent<TransformComponent, BeforePryEvent>(OnBeforePry);
        SubscribeLocalEvent<ColdWeldedDoorComponent, BeforeDoorOpenedEvent>(OnWeldedOpen);
        SubscribeLocalEvent<ColdWeldedDoorComponent, BeforePryEvent>(OnWeldedPry);
    }

    /// <summary>Сила давления на створку в тоннах (по максимальному перепаду вдоль осей).</summary>
    public float GetForceTonnes(EntityUid door)
    {
        var xform = Transform(door);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var comp))
            return 0f;

        var tile = _map.CoordinatesToTile(grid, comp, xform.Coordinates);
        var best = 0f;
        foreach (var axis in Axes)
        {
            var a = _zone.TilePressure(grid, comp, tile + axis[0]);
            var b = _zone.TilePressure(grid, comp, tile + axis[1]);
            if (a == null || b == null)
                continue;
            best = MathF.Max(best, MathF.Abs(a.Value - b.Value));
        }
        // кПа -> Н/м² -> Н -> тонны-силы
        return best * 1000f * DoorAreaM2 / 9810f;
    }

    public bool IsVacuumNearby(EntityUid door)
    {
        var xform = Transform(door);
        if (xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var comp))
            return false;
        var tile = _map.CoordinatesToTile(grid, comp, xform.Coordinates);
        foreach (var axis in Axes)
        foreach (var off in axis)
        {
            var p = _zone.TilePressure(grid, comp, tile + off);
            if (p != null && p.Value < SpaceZoneSystem.VacuumKpa)
                return true;
        }
        return false;
    }

    private void OnBeforeOpen(Entity<DoorComponent> ent, ref BeforeDoorOpenedEvent args)
    {
        var tonnes = GetForceTonnes(ent);
        if (tonnes <= MaxOpenTonnes)
            return;
        args.Cancel();
        if (args.User is { } user)
            _popup.PopupEntity($"Дверь прижата давлением: ~{tonnes:0.0} т на створку.", ent, user);
    }

    private void OnBeforePry(Entity<TransformComponent> ent, ref BeforePryEvent args)
    {
        if (args.Cancelled || !HasComp<DoorComponent>(ent)) return;
        var tonnes = GetForceTonnes(ent);
        if (tonnes <= MaxOpenTonnes)
            return;
        args.Message = $"Дверь прижата давлением (~{tonnes:0.0} т). Ломом не поднять.";
        args.Cancelled = true;
    }

    private void OnWeldedOpen(Entity<ColdWeldedDoorComponent> ent, ref BeforeDoorOpenedEvent args)
    {
        args.Cancel();
        if (args.User is { } user)
            _popup.PopupEntity("Створки сварились намертво.", ent, user);
    }

    private void OnWeldedPry(Entity<ColdWeldedDoorComponent> ent, ref BeforePryEvent args)
    {
        args.Message = "Створки сварились на молекулярном уровне. Не сдвинуть.";
        args.Cancelled = true;
    }
}
