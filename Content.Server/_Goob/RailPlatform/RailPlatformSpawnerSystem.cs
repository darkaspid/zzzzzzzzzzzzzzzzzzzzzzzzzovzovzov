using System.Numerics;
using Content.Server.Atmos.Components;
using Robust.Shared.Prototypes;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Server.Decals;
using Content.Server.DeviceLinking.Systems;
using Content.Shared._Goob.RailPlatform;
using Content.Shared.Atmos.Components;
using Content.Shared.Gravity;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._Goob.RailPlatform;

/// <summary>
/// При MapInit спавнера строит платформу как дочерний грид рельсового грида и удаляет спавнер.
/// Спавнер нужно ставить на тайл рельса: центр платформы ляжет на центр этого тайла.
/// </summary>
public sealed partial class GoobRailPlatformSpawnerSystem : EntitySystem
{
    [Dependency] SharedMapSystem _map = default!;
    [Dependency] SharedTransformSystem _xform = default!;
    [Dependency] ITileDefinitionManager _tileDef = default!;
    [Dependency] DeviceLinkSystem _link = default!;
    [Dependency] DecalSystem _decals = default!;
    [Dependency] MetaDataSystem _meta = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] DamageableSystem _damageable = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<GoobRailPlatformSpawnerComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<GoobRailPlatformSpawnerComponent> ent, ref MapInitEvent args)
    {
        var xform = Transform(ent);
        if (xform.GridUid is not { } railGrid)
        {
            Log.Error("GoobRailPlatformSpawner должен стоять на гриде с рельсами.");
            QueueDel(ent);
            return;
        }

        var local = Vector2.Transform(_xform.GetWorldPosition(xform), _xform.GetInvWorldMatrix(railGrid));
        var center = new Vector2(MathF.Floor(local.X) + 0.5f, MathF.Floor(local.Y) + 0.5f);

        var grid = _map.CreateGridEntity(xform.MapID);
        var g = grid.Owner;
        // платформу нельзя разрывать на отдельные гриды (GridSplit), иначе куски пола
        // «уплывают» на новые сетки при любом изменении фикстур
        grid.Comp.CanSplit = false;
        _meta.SetEntityName(g, "грузовая платформа");

        foreach (var ((x, y), name) in GoobRailPlatformLayout.Tiles)
        {
            var def = _tileDef.TryGetDefinition(name, out var found) ? found : _tileDef["Plating"];
            if (def.TileId == 0)
            {
                Log.Error($"GoobRail: тайл {name} имеет TileId 0 (считается пустым), заменён на Plating.");
                def = _tileDef["Plating"];
            }

            _map.SetTile(g, grid.Comp, new Vector2i(x - 1, y - 1), new Tile(def.TileId));
        }

        // движок не позволяет parent grid→grid: платформа — соседний грид на той же карте,
        // ставим её так, чтобы Center лёг на центр тайла рельса
        var centerWorld = _xform.ToMapCoordinates(new EntityCoordinates(railGrid, center)).Position;
        var railRot = _xform.GetWorldRotation(railGrid);
        _xform.SetWorldRotation(g, railRot);
        _xform.SetWorldPosition(g, centerWorld - railRot.RotateVec(new Vector2(13.5f, 4.5f)));

        var plat = EnsureComp<GoobRailPlatformComponent>(g);
        plat.RailGrid = railGrid;
        var grav = EnsureComp<GravityComponent>(g);
        grav.Enabled = true;
        Dirty(g, grav);
        EnsureComp<GridAtmosphereComponent>(g);
        EnsureComp<GasTileOverlayComponent>(g);

        var doors = new List<EntityUid>();
        var buttons = new List<EntityUid>();
        foreach (var p in GoobRailPlatformLayout.Entities)
        {
            if (!_proto.HasIndex<EntityPrototype>(p.Proto))
            {
                Log.Error($"GoobRail: прототип {p.Proto} не найден в этом форке, пропущен.");
                continue;
            }

            var e = Spawn(p.Proto, new EntityCoordinates(g, new Vector2(p.X - 0.5f, p.Y - 0.5f)));
            if (p.Rot != 0f)
                _xform.SetLocalRotation(e, new Angle(p.Rot));
            if (p.Anchor)
                _xform.AnchorEntity(e);

            if (p.Tag == "door") doors.Add(e);
            else if (p.Tag == "button") buttons.Add(e);

            if (TryComp<DamageableComponent>(e, out var armor))
                _damageable.SetDamageModifierSetId((e, armor), "GoobRailArmor");

            // двери остаются твёрдыми для внешних, чтобы нельзя было пройти сквозь закрытый тамбур;
            // всё остальное — «часть платформы», призрачная для тех, кто не на её гриде
            if (p.Tag != "door" && !p.Proto.Contains("Airlock"))
                EnsureComp<GoobRailPlatformPartComponent>(e);
        }

        foreach (var b in buttons)
            foreach (var d in doors)
                _link.SaveLinks(null, b, d, new List<(string, string)> { ("Pressed", "Toggle") });

        foreach (var (id, cells) in GoobRailPlatformLayout.Decals)
        {
            foreach (var c in cells)
            {
                var (x, y) = GoobRailPlatformLayout.P(c);
                _decals.TryAddDecal(id, new EntityCoordinates(g, new Vector2(x - 1, y - 1)), out _);
            }
        }

        QueueDel(ent);
    }
}
