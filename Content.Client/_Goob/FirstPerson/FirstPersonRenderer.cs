// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Numerics;
using System.Runtime.InteropServices;
using Content.Client.Clickable;
using Content.Shared._Goob.FirstPerson;
using Content.Shared.Doors.Components;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Item;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Client.ComponentTrees;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Goob.FirstPerson;

public sealed partial class FirstPersonRenderer
{
    private const float EyeHeight = 0.68f;
    private const float Near = 0.05f;
    private const float Ambient = 0.18f;
    private const float TableTopHeight = 0.44f;
    private const float TableSkirtHeight = 0.38f;
    private const float GrilleHeight = 0.72f;

    private static readonly ProtoId<TagPrototype> WindowTag = "Window";

    [Dependency] IEntityManager _ent = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IResourceCache _res = default!;
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] ITileDefinitionManager _tiles = default!;

    private partial record struct Vertex(Vector3 Camera, Vector2 Uv, Color Color);

    private partial record struct Tex(Texture Texture, UIBox2 Region);

    private sealed partial class Drawable
    {
        public float Depth;
        public Vector2 A, B;       // Р”Р»СЏ РІРµСЂС‚РёРєР°Р»СЊРЅС‹С… РіСЂР°РЅРµР№: A -> B. Р”Р»СЏ РіРѕСЂРёР·РѕРЅС‚Р°Р»СЊРЅС‹С…: A=TL, B=TR
        public Vector2 C, D;       // Р”Р»СЏ РіРѕСЂРёР·РѕРЅС‚Р°Р»СЊРЅС‹С… РіСЂР°РЅРµР№: C=BR, D=BL
        public float BottomY;
        public float TopY = 1f;
        public Vector2 Normal;
        public Tex Tex;
        public Color Tint;
        public EntityUid Entity;
        public bool Sprite;
        public bool Horizontal;
        public bool NoCull;
        public Vector2 Screen;
        public float Scale;
        public Box2 Bounds;
    }

    private readonly List<Drawable> _items = new();
    private readonly Dictionary<Texture, List<DrawVertexUV2DColor>> _flat = new();
    private readonly List<DrawVertexUV2DColor> _batchVertices = new();
    private readonly Dictionary<string, Tex> _tileTexCache = new();
    private readonly Dictionary<Vector2i, EntityUid> _walls = new();
    private readonly HashSet<Vector2i> _opaqueWalls = new();
    private readonly HashSet<Vector2i> _glass = new();
    private readonly HashSet<Vector2i> _grilleCells = new();
    private readonly HashSet<Vector2i> _tableCells = new();
    private readonly List<(Vector2 Pos, Color Color, float Radius, float Energy)> _lights = new();
    private readonly Dictionary<(int, int), Vector3> _lightCache = new();
    private List<Entity<MapGridComponent>> _grids = new();

    private readonly Vertex[] _quad = new Vertex[4];
    private readonly Vertex[] _clipped = new Vertex[8];

    private Tex _whiteTex;
    private Matrix3x2 _shadowInvMatrix = Matrix3x2.Identity;
    private float _shadowTileSize = 1f;
    private bool _hasShadowGrid;

    private Vector2 _origin, _forward, _right, _center, _crosshair;
    private UIBox2 _lastBox;
    private float _focal;
    private int _range;
    private MapId _map;
    private bool _fullBright;
    private bool _ready;

    public FirstPersonRenderer()
    {
        IoCManager.InjectDependencies(this);
        _whiteTex = new Tex(Texture.White, new UIBox2(0, 0, 1, 1));
    }

    public void Draw(DrawingHandleScreen handle, UIBox2 box, IEye eye)
    {
        var system = _ent.System<FirstPersonSystem>();
        system.ViewportWidth = box.Width;
        handle.DrawRect(box, Color.Black);
        _ready = false;

        if (_player.LocalEntity is { } local
            && _ent.TryGetComponent(local, out BlindableComponent? blind)
            && blind.IsBlind)
            return;

        _map = eye.Position.MapId;
        if (_map == MapId.Nullspace)
            return;

        _origin = eye.Position.Position;
        _forward = system.GetForward(eye);
        _right = new Vector2(_forward.Y, -_forward.X);
        var fov = Math.Clamp(_cfg.GetCVar(FirstPersonCVars.Fov), 50f, 120f);
        _focal = box.Width / 2f / MathF.Tan(MathHelper.DegreesToRadians(fov) / 2f);
        _lastBox = box;
        _crosshair = box.Center;
        _center = box.Center + new Vector2(0, system.Pitch * box.Height);
        _fullBright = !eye.DrawLight;
        _range = Math.Clamp(_cfg.GetCVar(FirstPersonCVars.Distance), 6, 24);
        _ready = true;

        var area = Box2.CenteredAround(_origin, new Vector2(_range * 2, _range * 2));

        _items.Clear();
        _lightCache.Clear();
        _tableCells.Clear();
        _grilleCells.Clear();
        foreach (var list in _flat.Values)
            list.Clear();

        var xforms = _ent.System<SharedTransformSystem>();
        GatherLights(area, xforms);
        GatherGrids(area, _range, xforms);
        DrawFlat(handle);
        GatherSprites(area, _range, xforms);

        // РЎРѕСЂС‚РёСЂРѕРІРєР° РїРѕ РіР»СѓР±РёРЅРµ РєР°РјРµСЂС‹ (Z) СЃ РґР°Р»СЊРЅРёС… Рє Р±Р»РёР¶РЅРёРј
        _items.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));

        Texture? currentTex = null;
        _batchVertices.Clear();

        foreach (var item in _items)
        {
            if (!item.Sprite)
            {
                if (currentTex != null && currentTex != item.Tex.Texture)
                {
                    Flush(handle, currentTex, _batchVertices);
                    _batchVertices.Clear();
                }

                currentTex = item.Tex.Texture;
                AppendGeometry(item);
                continue;
            }

            if (currentTex != null)
            {
                Flush(handle, currentTex, _batchVertices);
                _batchVertices.Clear();
                currentTex = null;
            }

            if (!_ent.TryGetComponent(item.Entity, out SpriteComponent? sprite)
                || !_ent.TryGetComponent(item.Entity, out TransformComponent? xform))
                continue;

            var rotation = xforms.GetWorldRotation(xform);
            var eyeRot = -(new Angle(_forward) - Angle.FromDegrees(90));
            var direction = (rotation + eyeRot).GetCardinalDir();
            handle.DrawEntity(item.Entity, item.Screen, new Vector2(item.Scale, item.Scale),
                Angle.Zero, Angle.Zero, direction, sprite, xform);
        }

        if (currentTex != null)
            Flush(handle, currentTex, _batchVertices);

        handle.DrawLine(_crosshair - new Vector2(6, 0), _crosshair + new Vector2(6, 0), Color.White.WithAlpha(0.75f));
        handle.DrawLine(_crosshair - new Vector2(0, 6), _crosshair + new Vector2(0, 6), Color.White.WithAlpha(0.75f));
    }

    private void GatherLights(Box2 area, SharedTransformSystem xforms)
    {
        _lights.Clear();
        if (_fullBright)
            return;

        var query = _ent.AllEntityQueryEnumerator<PointLightComponent, TransformComponent>();
        while (query.MoveNext(out _, out var light, out var xform))
        {
            if (!light.Enabled || light.Radius <= 0.1f || xform.MapID != _map)
                continue;

            var pos = xforms.GetWorldPosition(xform);
            if (area.Enlarged(light.Radius).Contains(pos))
                _lights.Add((pos, light.Color, light.Radius, light.Energy));
        }
    }

    private bool IsLightBlocked(Vector2 from, Vector2 to)
    {
        if (!_hasShadowGrid || _opaqueWalls.Count == 0)
            return false;

        var a = Vector2.Transform(from, _shadowInvMatrix) / _shadowTileSize;
        var b = Vector2.Transform(to, _shadowInvMatrix) / _shadowTileSize;

        var startCell = new Vector2i((int) MathF.Floor(a.X), (int) MathF.Floor(a.Y));
        var endCell = new Vector2i((int) MathF.Floor(b.X), (int) MathF.Floor(b.Y));

        if (startCell == endCell)
            return false;

        var delta = b - a;
        var steps = (int) MathF.Ceiling(MathF.Max(MathF.Abs(delta.X), MathF.Abs(delta.Y)));
        if (steps <= 1)
            return false;

        for (var i = 1; i < steps; i++)
        {
            var p = Vector2.Lerp(a, b, (float) i / steps);
            var cell = new Vector2i((int) MathF.Floor(p.X), (int) MathF.Floor(p.Y));
            if (cell != startCell && cell != endCell && _opaqueWalls.Contains(cell))
                return true;
        }

        return false;
    }

    private Vector3 LightIntensity(Vector2 world)
    {
        var key = ((int) MathF.Round(world.X * 2f), (int) MathF.Round(world.Y * 2f));
        if (_lightCache.TryGetValue(key, out var cached))
            return cached;

        var distance = Vector2.Distance(world, _origin);
        var fog = Math.Clamp(1.1f - distance / (_range * 0.98f), 0f, 1f);

        Vector3 result;
        if (_fullBright)
        {
            result = new Vector3(fog, fog, fog);
        }
        else
        {
            float r = Ambient, g = Ambient, b = Ambient;
            foreach (var (pos, color, radius, energy) in _lights)
            {
                var dSq = Vector2.DistanceSquared(pos, world);
                if (dSq >= radius * radius)
                    continue;

                var k = 1f - MathF.Sqrt(dSq) / radius;
                k *= MathF.Min(energy, 2.2f) * 0.85f;
                if (k < 0.03f)
                    continue;

                if (IsLightBlocked(pos, world))
                    continue;

                r += color.R * k;
                g += color.G * k;
                b += color.B * k;
            }

            result = new Vector3(
                MathF.Min(r, 1f) * fog,
                MathF.Min(g, 1f) * fog,
                MathF.Min(b, 1f) * fog);
        }

        _lightCache[key] = result;
        return result;
    }

    private Color Light(Vector2 world, Color tint, float shade = 1f)
    {
        var l = LightIntensity(world) * shade;
        return new Color(
            Math.Clamp(tint.R * l.X, 0f, 1f),
            Math.Clamp(tint.G * l.Y, 0f, 1f),
            Math.Clamp(tint.B * l.Z, 0f, 1f),
            tint.A);
    }

    private void GatherGrids(Box2 area, int range, SharedTransformSystem xforms)
    {
        var mapSystem = _ent.System<SharedMapSystem>();
        var tags = _ent.System<TagSystem>();

        _grids.Clear();
        _opaqueWalls.Clear();
        _hasShadowGrid = false;
        mapSystem.FindGridsIntersecting(_map, area, ref _grids, approx: true, includeMap: true);

        var ceiling = TileTexture("/Textures/Tiles/steel.png");
        var rangeSq = range * range;

        foreach (var grid in _grids)
        {
            var (_, _, matrix, invMatrix) = xforms.GetWorldPositionRotationMatrixWithInv(grid.Owner);
            var size = grid.Comp.TileSize;
            var local = Vector2.Transform(_origin, invMatrix) / size;
            var center = new Vector2i((int) MathF.Floor(local.X), (int) MathF.Floor(local.Y));

            _walls.Clear();
            _glass.Clear();

            // РџРµСЂРІС‹Р№ РїСЂРѕС…РѕРґ: СЃРѕР±РёСЂР°РµРј СЃС‚РµРЅС‹, РѕРєРЅР°, СЃС‚РѕР»С‹ Рё СЂРµС€С‘С‚РєРё РґР»СЏ СЃРѕСЃРµРґРµР№ Рё РІС‹СЃРѕС‚С‹ РїСЂРµРґРјРµС‚РѕРІ
            for (var x = -range - 1; x <= range + 1; x++)
            for (var y = -range - 1; y <= range + 1; y++)
            {
                var index = center + new Vector2i(x, y);
                var anchored = mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, index);
                while (anchored.MoveNext(out var uid))
                {
                    var solid = _ent.TryGetComponent(uid.Value, out OccluderComponent? occluder) && occluder.Enabled;
                    var window = !solid && IsFullWindow(uid.Value, tags);
                    if (solid || window)
                    {
                        _walls[index] = uid.Value;
                        if (window)
                            _glass.Add(index);
                        else
                            _opaqueWalls.Add(index);
                    }
                    else if (IsTable(uid.Value, tags))
                    {
                        _tableCells.Add(index);
                    }
                    else if (IsGrille(uid.Value, tags))
                    {
                        _grilleCells.Add(index);
                    }
                }
            }

            if (_opaqueWalls.Count > 0)
            {
                _shadowInvMatrix = invMatrix;
                _shadowTileSize = size;
                _hasShadowGrid = true;
            }

            // Р’С‚РѕСЂРѕР№ РїСЂРѕС…РѕРґ: РїРѕР», РїРѕС‚РѕР»РѕРє, СЃС‚РµРЅС‹, СЃС‚РѕР»С‹, СЂРµС€С‘С‚РєРё, РѕС‚РєСЂС‹С‚С‹Рµ РґРІРµСЂРё, РЅР°РїСЂР°РІР»РµРЅРЅС‹Рµ РѕРєРЅР°
            for (var x = -range; x <= range; x++)
            for (var y = -range; y <= range; y++)
            {
                var index = center + new Vector2i(x, y);
                var mid = Vector2.Transform(((Vector2) index + new Vector2(0.5f, 0.5f)) * size, matrix);
                var rel = mid - _origin;
                var depth = Vector2.Dot(rel, _forward);

                if (rel.LengthSquared() > rangeSq
                    || depth < -1.5f
                    || MathF.Abs(Vector2.Dot(rel, _right)) > MathF.Max(depth, 0) * 2f + 2f)
                    continue;

                var c00 = Vector2.Transform((Vector2) index * size, matrix);
                var c10 = Vector2.Transform(((Vector2) index + new Vector2(1, 0)) * size, matrix);
                var c11 = Vector2.Transform(((Vector2) index + new Vector2(1, 1)) * size, matrix);
                var c01 = Vector2.Transform(((Vector2) index + new Vector2(0, 1)) * size, matrix);

                var isWall = _walls.TryGetValue(index, out var wall);
                var isGlass = isWall && _glass.Contains(index);

                if ((!isWall || isGlass)
                    && mapSystem.TryGetTileRef(grid.Owner, grid.Comp, index, out var tileRef)
                    && !tileRef.Tile.IsEmpty
                    && _tiles[tileRef.Tile.TypeId] is ContentTileDefinition def
                    && def.Sprite is { } path)
                {
                    var floor = TileTexture(path.ToString());
                    AddFlat(floor, c01, c11, c10, c00, 0f, Color.White, depth);
                    AddFlat(ceiling, c01, c11, c10, c00, 1f, new Color(0.78f, 0.78f, 0.84f), depth);
                }

                if (isWall && _ent.TryGetComponent(wall, out SpriteComponent? wallSprite) && wallSprite.Visible)
                {
                    if (EntityTexture(wall, wallSprite, true) is { } tex)
                    {
                        var tint = wallSprite.Color.WithAlpha(isGlass ? 0.4f : 1f);
                        AddWallFace(index + new Vector2i(0, -1), c00, c10);
                        AddWallFace(index + new Vector2i(1, 0), c10, c11);
                        AddWallFace(index + new Vector2i(0, 1), c11, c01);
                        AddWallFace(index + new Vector2i(-1, 0), c01, c00);

                        void AddWallFace(Vector2i neighbour, Vector2 a, Vector2 b)
                        {
                            if (_walls.ContainsKey(neighbour) && (isGlass || !_glass.Contains(neighbour)))
                                return;

                            AddVerticalQuad(wall, a, b, 0f, 1f, tex, tint, mid, false);
                        }
                    }
                }

                // Р“РµРѕРјРµС‚СЂРёСЏ РґР»СЏ РЅРµ-СЃС‚РµРЅРѕРІС‹С… РѕР±СЉРµРєС‚РѕРІ РІ С‚Р°Р№Р»Рµ (СЃС‚РѕР»С‹, СЂРµС€С‘С‚РєРё, РЅР°РїСЂР°РІР»РµРЅРЅС‹Рµ РѕРєРЅР°, РѕС‚РєСЂС‹С‚С‹Рµ РґРІРµСЂРё)
                var anchored = mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, index);
                while (anchored.MoveNext(out var uid))
                {
                    if (isWall && uid.Value == wall)
                        continue;

                    if (!_ent.TryGetComponent(uid.Value, out SpriteComponent? sprite) || !sprite.Visible)
                        continue;

                    if (IsTable(uid.Value, tags))
                    {
                        AddTableGeometry(uid.Value, sprite, mid, size, matrix, index);
                    }
                    else if (IsGrille(uid.Value, tags))
                    {
                        AddGrilleGeometry(uid.Value, sprite, mid, size, matrix, index);
                    }
                    else if (IsDirectionalWindow(uid.Value, tags))
                    {
                        AddDirectionalWindow(uid.Value, sprite, mid, size, xforms);
                    }
                    else if (_ent.TryGetComponent(uid.Value, out DoorComponent? door) && door.State == DoorState.Open)
                    {
                        AddOpenDoorFrame(uid.Value, sprite, mid, size, xforms);
                    }
                }
            }
        }
    }

    private void AddTableGeometry(EntityUid uid, SpriteComponent sprite, Vector2 mid, float size, Matrix3x2 matrix, Vector2i index)
    {
        var tex = EntityTexture(uid, sprite, false);
        var protoId = _ent.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID ?? string.Empty;
        var isWood = protoId.Contains("Wood", StringComparison.OrdinalIgnoreCase);
        var isGlass = protoId.Contains("Glass", StringComparison.OrdinalIgnoreCase);

        var legColor = isWood
            ? new Color(0.42f, 0.25f, 0.12f)
            : isGlass
                ? new Color(0.65f, 0.85f, 0.95f, 0.65f)
                : new Color(0.46f, 0.50f, 0.55f);

        var skirtColor = isWood
            ? new Color(0.55f, 0.34f, 0.18f)
            : isGlass
                ? new Color(0.75f, 0.90f, 0.98f, 0.55f)
                : new Color(0.64f, 0.68f, 0.72f);

        var pad = 0.04f;
        var c00 = Vector2.Transform(((Vector2) index + new Vector2(pad, pad)) * size, matrix);
        var c10 = Vector2.Transform(((Vector2) index + new Vector2(1 - pad, pad)) * size, matrix);
        var c11 = Vector2.Transform(((Vector2) index + new Vector2(1 - pad, 1 - pad)) * size, matrix);
        var c01 = Vector2.Transform(((Vector2) index + new Vector2(pad, 1 - pad)) * size, matrix);

        // 1. Р“РѕСЂРёР·РѕРЅС‚Р°Р»СЊРЅР°СЏ РєСЂС‹С€РєР° СЃС‚РѕР»Р° РЅР° РІС‹СЃРѕС‚Рµ 0.44f
        var topColor = isGlass ? new Color(0.70f, 0.88f, 0.96f, 0.55f) : new Color(MathF.Min(skirtColor.R * 1.18f, 1f), MathF.Min(skirtColor.G * 1.18f, 1f), MathF.Min(skirtColor.B * 1.18f, 1f), 1f);
        AddHorizontalQuad(uid, c01, c11, c10, c00, TableTopHeight, _whiteTex, topColor);

        // 2. РўРѕРЅРєР°СЏ РєСЂРѕРјРєР° (С‚РѕР»С‰РёРЅР° СЃС‚РѕР»РµС€РЅРёС†С‹ 0.38..0.44f)
        if (!_tableCells.Contains(index + new Vector2i(0, -1)))
            AddVerticalQuad(uid, c00, c10, TableSkirtHeight, TableTopHeight, _whiteTex, skirtColor, mid, false);
        if (!_tableCells.Contains(index + new Vector2i(1, 0)))
            AddVerticalQuad(uid, c10, c11, TableSkirtHeight, TableTopHeight, _whiteTex, skirtColor, mid, false);
        if (!_tableCells.Contains(index + new Vector2i(0, 1)))
            AddVerticalQuad(uid, c11, c01, TableSkirtHeight, TableTopHeight, _whiteTex, skirtColor, mid, false);
        if (!_tableCells.Contains(index + new Vector2i(-1, 0)))
            AddVerticalQuad(uid, c01, c00, TableSkirtHeight, TableTopHeight, _whiteTex, skirtColor, mid, false);

        // 3. Р§РµС‚С‹СЂРµ РЅРѕР¶РєРё (РїРѕ РґРІРµ СЃРєСЂРµС‰С‘РЅРЅС‹Рµ С‚РѕРЅРєРёРµ РїРѕР»РѕСЃРєРё РЅР° СѓРіРѕР» вЂ” РІРёРґРЅРѕ РїРѕРґ Р»СЋР±С‹Рј СѓРіР»РѕРј)
        var legW = 0.055f;
        var inset = 0.12f;
        AddLeg(new Vector2(inset, inset));
        AddLeg(new Vector2(1 - inset, inset));
        AddLeg(new Vector2(1 - inset, 1 - inset));
        AddLeg(new Vector2(inset, 1 - inset));

        void AddLeg(Vector2 localCorner)
        {
            var p = Vector2.Transform(((Vector2) index + localCorner) * size, matrix);
            var ax = new Vector2(legW, 0f);
            var ay = new Vector2(0f, legW);
            AddVerticalQuad(uid, p - ax, p + ax, 0f, TableSkirtHeight, _whiteTex, legColor, mid, true);
            AddVerticalQuad(uid, p - ay, p + ay, 0f, TableSkirtHeight, _whiteTex, legColor, mid, true);
        }
    }

    private void AddGrilleGeometry(EntityUid uid, SpriteComponent sprite, Vector2 mid, float size, Matrix3x2 matrix, Vector2i index)
    {
        var tex = EntityTexture(uid, sprite, false);
        if (tex == null)
            return;

        var left = _grilleCells.Contains(index + new Vector2i(-1, 0)) || _walls.ContainsKey(index + new Vector2i(-1, 0));
        var right = _grilleCells.Contains(index + new Vector2i(1, 0)) || _walls.ContainsKey(index + new Vector2i(1, 0));
        var down = _grilleCells.Contains(index + new Vector2i(0, -1)) || _walls.ContainsKey(index + new Vector2i(0, -1));
        var up = _grilleCells.Contains(index + new Vector2i(0, 1)) || _walls.ContainsKey(index + new Vector2i(0, 1));

        var horizontal = left || right;
        var vertical = up || down;

        // Р•СЃР»Рё СЂРµС€С‘С‚РєР° СЃС‚РѕРёС‚ РѕРґРЅР° вЂ” РєСЂРµСЃС‚ РёР· РґРІСѓС… РїР»РѕСЃРєРѕСЃС‚РµР№, РёРЅР°С‡Рµ СЃС‚С‹РєСѓРµРј Рє СЃРѕСЃРµРґСЏРј
        if (horizontal || !vertical)
        {
            var a = Vector2.Transform(((Vector2) index + new Vector2(0f, 0.5f)) * size, matrix);
            var b = Vector2.Transform(((Vector2) index + new Vector2(1f, 0.5f)) * size, matrix);
            AddVerticalQuad(uid, a, b, 0f, GrilleHeight, tex.Value, sprite.Color, mid, true);
        }

        if (vertical || !horizontal)
        {
            var a = Vector2.Transform(((Vector2) index + new Vector2(0.5f, 0f)) * size, matrix);
            var b = Vector2.Transform(((Vector2) index + new Vector2(0.5f, 1f)) * size, matrix);
            AddVerticalQuad(uid, a, b, 0f, GrilleHeight, tex.Value, sprite.Color, mid, true);
        }
    }

    private void AddDirectionalWindow(EntityUid uid, SpriteComponent sprite, Vector2 mid, float size, SharedTransformSystem xforms)
    {
        var tex = EntityTexture(uid, sprite, false);
        if (tex == null)
            return;

        var rot = xforms.GetWorldRotation(uid);
        var dir = rot.ToVec();
        var tangent = new Vector2(-dir.Y, dir.X) * (size * 0.5f);
        var center = mid + dir * (size * 0.45f);
        AddVerticalQuad(uid, center - tangent, center + tangent, 0f, 1f, tex.Value, sprite.Color.WithAlpha(0.45f), mid, true);
    }

    private void AddOpenDoorFrame(EntityUid uid, SpriteComponent sprite, Vector2 mid, float size, SharedTransformSystem xforms)
    {
        var tex = EntityTexture(uid, sprite, false) ?? _whiteTex;
        var rot = xforms.GetWorldRotation(uid);
        var side = rot.ToVec() * (size * 0.5f);
        var leftEdge = mid - side;
        var rightEdge = mid + side;
        var leftInner = mid - side * 0.72f;
        var rightInner = mid + side * 0.72f;
        var tint = new Color(0.55f, 0.58f, 0.62f);

        AddVerticalQuad(uid, leftEdge, leftInner, 0f, 1f, tex, tint, mid, true);
        AddVerticalQuad(uid, rightInner, rightEdge, 0f, 1f, tex, tint, mid, true);
    }

    private void AddVerticalQuad(EntityUid uid, Vector2 a, Vector2 b, float bottomY, float topY,
        Tex tex, Color tint, Vector2 cellCenter, bool noCull)
    {
        var faceMid = (a + b) * 0.5f;
        var normal = faceMid - cellCenter;
        if (normal.LengthSquared() < 1e-6f)
        {
            var edge = b - a;
            normal = Vector2.Normalize(new Vector2(edge.Y, -edge.X));
        }
        else
        {
            normal = Vector2.Normalize(normal);
        }

        if (!noCull && Vector2.Dot(normal, _origin - faceMid) <= 0)
            return;

        var faceDepth = Vector2.Dot(faceMid - _origin, _forward);
        if (faceDepth < Near)
            return;

        _items.Add(new Drawable
        {
            Entity = uid,
            A = a,
            B = b,
            BottomY = bottomY,
            TopY = topY,
            Normal = normal,
            Tex = tex,
            Tint = tint,
            Depth = faceDepth,
            NoCull = noCull,
        });
    }

    private void AddHorizontalQuad(EntityUid uid, Vector2 tl, Vector2 tr, Vector2 br, Vector2 bl,
        float height, Tex tex, Color tint)
    {
        var mid = (tl + tr + br + bl) * 0.25f;
        var depth = Vector2.Dot(mid - _origin, _forward);
        if (depth < Near)
            return;

        _items.Add(new Drawable
        {
            Entity = uid,
            Horizontal = true,
            A = tl,
            B = tr,
            C = br,
            D = bl,
            BottomY = height,
            TopY = height,
            Normal = Vector2.Zero,
            Tex = tex,
            Tint = tint,
            Depth = depth,
        });
    }

    private void GatherSprites(Box2 area, int range, SharedTransformSystem xforms)
    {
        var tree = _ent.System<SpriteTreeSystem>();
        var sprites = _ent.System<SpriteSystem>();
        var tags = _ent.System<TagSystem>();
        var mapSystem = _ent.System<SharedMapSystem>();
        var rangeSq = range * range;

        foreach (var entry in tree.QueryAabb(_map, area))
        {
            var uid = entry.Uid;
            var sprite = entry.Component;
            var xform = entry.Transform;

            if (uid == _player.LocalEntity || !sprite.Visible || sprite.ContainerOccluded)
                continue;

            // Р’СЃС‘, С‡С‚Рѕ СѓР¶Рµ РЅР°СЂРёСЃРѕРІР°РЅРѕ 3D-РіРµРѕРјРµС‚СЂРёРµР№, РїСЂРѕРїСѓСЃРєР°РµРј
            if ((_ent.TryGetComponent(uid, out OccluderComponent? occluder) && occluder?.Enabled == true)
                || IsFullWindow(uid, tags)
                || IsDirectionalWindow(uid, tags)
                || IsTable(uid, tags)
                || IsGrille(uid, tags)
                || (_ent.TryGetComponent(uid, out DoorComponent? door) && door.State == DoorState.Open))
                continue;

            var dd = sprite.DrawDepth;
            if (dd <= (int) DrawDepth.ThinWire
                || dd == (int) DrawDepth.WallMountedItems
                || dd == (int) DrawDepth.WallTops)
                continue;

            var world = xforms.GetWorldPosition(xform);
            var rel = world - _origin;
            var depth = Vector2.Dot(rel, _forward);
            if (depth < 0.45f || rel.LengthSquared() > rangeSq)
                continue;

            if (_hasShadowGrid && IsLightBlocked(_origin, world))
                continue;

            var small = !xform.Anchored && _ent.HasComponent<ItemComponent>(uid);
            var floorLevel = dd < (int) DrawDepth.Objects;

            // Р•СЃР»Рё РїСЂРµРґРјРµС‚ Р»РµР¶РёС‚ РІ С‚Р°Р№Р»Рµ СЃРѕ СЃС‚РѕР»РѕРј вЂ” РїРѕРґРЅРёРјР°РµРј РЅР° РєСЂС‹С€РєСѓ СЃС‚РѕР»Р° (0.44f)
            var onTable = false;
            if (_hasShadowGrid && (small || dd <= (int) DrawDepth.SmallObjects))
            {
                var cell = Vector2.Transform(world, _shadowInvMatrix) / _shadowTileSize;
                var cellIdx = new Vector2i((int) MathF.Floor(cell.X), (int) MathF.Floor(cell.Y));
                onTable = _tableCells.Contains(cellIdx);
            }

            float size;
            float baseHeight;
            if (onTable)
            {
                size = small ? 0.34f : 0.48f;
                baseHeight = TableTopHeight;
            }
            else if (small)
            {
                size = 0.34f;
                baseHeight = 0f;
            }
            else if (floorLevel)
            {
                size = 0.48f;
                baseHeight = 0f;
            }
            else
            {
                size = 0.85f;
                baseHeight = 0f;
            }

            // РџСЂРёР¶РёРјР°РµРј РЅРёР· СЃРїСЂР°Р№С‚Р° Рє РїРѕР»Сѓ РёР»Рё РєСЂС‹С€РєРµ СЃС‚РѕР»Р°
            var centerHeight = onTable ? baseHeight + size * 0.14f : small ? baseHeight + size * 0.32f : baseHeight + size * 0.44f;

            _items.Add(new Drawable
            {
                Sprite = true,
                Entity = uid,
                Depth = depth,
                Screen = Project(new Vector3(Vector2.Dot(rel, _right), centerHeight - EyeHeight, depth)),
                Scale = _focal * size / (depth * EyeManager.PixelsPerMeter),
                Bounds = sprites.GetLocalBounds((uid, sprite)),
            });
        }
    }

    private bool IsFullWindow(EntityUid uid, TagSystem tags)
    {
        return tags.HasTag(uid, WindowTag)
            && _ent.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID.Contains("Directional") != true;
    }

    private bool IsDirectionalWindow(EntityUid uid, TagSystem tags)
    {
        return tags.HasTag(uid, WindowTag)
            && _ent.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID.Contains("Directional") == true;
    }

    private bool IsTable(EntityUid uid, TagSystem tags)
    {
        var id = _ent.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
        return id != null
            && (id.StartsWith("Table", StringComparison.Ordinal) && !id.StartsWith("Tablet", StringComparison.Ordinal)
                || id.StartsWith("Counter", StringComparison.Ordinal));
    }

    private bool IsGrille(EntityUid uid, TagSystem tags)
    {
        var id = _ent.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID;
        return id != null && id.Contains("Grille", StringComparison.Ordinal);
    }

    private Tex TileTexture(string path)
    {
        if (_tileTexCache.TryGetValue(path, out var cached))
            return cached;

        var texture = _res.GetResource<TextureResource>(path).Texture;
        var side = Math.Min(texture.Width, texture.Height);
        var tex = new Tex(texture, new UIBox2(0, 0, side, side));
        _tileTexCache[path] = tex;
        return tex;
    }

    private Tex? EntityTexture(EntityUid uid, SpriteComponent sprite, bool isWall)
    {
        Texture? texture = null;
        if (isWall && sprite.BaseRSI is { } rsi)
        {
            var name = _ent.HasComponent<DoorComponent>(uid) ? "closed" : "full";
            if (rsi.TryGetState(name, out var state))
                texture = state.Frame0;
        }

        texture ??= sprite.Icon?.Default;

        return texture switch
        {
            null => null,
            AtlasTexture atlas => new Tex(atlas.SourceTexture, atlas.SubRegion),
            _ => new Tex(texture, new UIBox2(0, 0, texture.Width, texture.Height)),
        };
    }

    private Vector3 ToCamera(Vector2 world, float height)
    {
        var rel = world - _origin;
        return new Vector3(Vector2.Dot(rel, _right), height - EyeHeight, Vector2.Dot(rel, _forward));
    }

    private Vector2 Project(Vector3 camera)
    {
        return _center + new Vector2(camera.X, -camera.Y) * (_focal / camera.Z);
    }

    private static Vector2 Uv(Tex tex, float x, float y)
    {
        var px = tex.Region.Left + tex.Region.Width * x;
        var py = tex.Region.Top + tex.Region.Height * y;
        return new Vector2(px / tex.Texture.Width, (tex.Texture.Height - py) / tex.Texture.Height);
    }

    private void Tessellate(List<DrawVertexUV2DColor> output, Tex tex, Vector2 tl, Vector2 tr, Vector2 br, Vector2 bl,
        float topHeight, float bottomHeight, Color tint, float depth, Vector2 lightOffset, float shade = 1f)
    {
        var n = depth < 5.5f ? 2 : 1;

        var cTL = Light(tl + lightOffset, tint, shade);
        var cTR = Light(tr + lightOffset, tint, shade);
        var cBR = Light(br + lightOffset, tint, shade);
        var cBL = Light(bl + lightOffset, tint, shade);

        Vertex Make(float u, float v)
        {
            var world = Vector2.Lerp(Vector2.Lerp(tl, tr, u), Vector2.Lerp(bl, br, u), v);
            var height = MathHelper.Lerp(topHeight, bottomHeight, v);
            var topC = Color.InterpolateBetween(cTL, cTR, u);
            var botC = Color.InterpolateBetween(cBL, cBR, u);
            return new Vertex(ToCamera(world, height), Uv(tex, u, v), Color.InterpolateBetween(topC, botC, v));
        }

        for (var i = 0; i < n; i++)
        for (var j = 0; j < n; j++)
        {
            float u0 = (float) i / n, u1 = (float) (i + 1) / n;
            float v0 = (float) j / n, v1 = (float) (j + 1) / n;
            _quad[0] = Make(u0, v0);
            _quad[1] = Make(u1, v0);
            _quad[2] = Make(u1, v1);
            _quad[3] = Make(u0, v1);

            var count = 0;
            for (var k = 0; k < 4; k++)
            {
                var a = _quad[k];
                var b = _quad[(k + 1) % 4];
                var aIn = a.Camera.Z >= Near;
                if (aIn)
                    _clipped[count++] = a;

                if (aIn == (b.Camera.Z >= Near))
                    continue;

                var t = (Near - a.Camera.Z) / (b.Camera.Z - a.Camera.Z);
                _clipped[count++] = new Vertex(Vector3.Lerp(a.Camera, b.Camera, t),
                    Vector2.Lerp(a.Uv, b.Uv, t),
                    Color.InterpolateBetween(a.Color, b.Color, t));
            }

            for (var k = 1; k + 1 < count; k++)
            {
                output.Add(Out(_clipped[0]));
                output.Add(Out(_clipped[k]));
                output.Add(Out(_clipped[k + 1]));
            }
        }

        DrawVertexUV2DColor Out(Vertex v) => new(new DrawVertexUV2D(Project(v.Camera), v.Uv), v.Color);
    }

    private void AddFlat(Tex tex, Vector2 tl, Vector2 tr, Vector2 br, Vector2 bl, float height, Color tint, float depth)
    {
        if (!_flat.TryGetValue(tex.Texture, out var list))
            _flat[tex.Texture] = list = new List<DrawVertexUV2DColor>();

        Tessellate(list, tex, tl, tr, br, bl, height, height, tint, depth, Vector2.Zero);
    }

    private void DrawFlat(DrawingHandleScreen handle)
    {
        foreach (var (texture, vertices) in _flat)
        {
            if (vertices.Count > 0)
                Flush(handle, texture, vertices);
        }
    }

    private static void Flush(DrawingHandleScreen handle, Texture texture, List<DrawVertexUV2DColor> vertices)
    {
        const int chunk = 3000;
        var span = CollectionsMarshal.AsSpan(vertices);
        for (var i = 0; i < span.Length; i += chunk)
        {
            handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, texture,
                span.Slice(i, Math.Min(chunk, span.Length - i)));
        }
    }

    private void AppendGeometry(Drawable item)
    {
        if (item.Horizontal)
        {
            Tessellate(_batchVertices, item.Tex, item.A, item.B, item.C, item.D,
                item.TopY, item.BottomY, item.Tint, item.Depth, Vector2.Zero, 1f);
            return;
        }

        var shade = MathF.Abs(item.Normal.X) > MathF.Abs(item.Normal.Y) ? 1f : 0.84f;
        var offset = item.Normal * 0.06f;
        Tessellate(_batchVertices, item.Tex, item.A, item.B, item.B, item.A,
            item.TopY, item.BottomY, item.Tint, item.Depth, offset, shade);
    }

    public MapCoordinates Pick(Vector2 point, IEye eye)
    {
        if (!_ready)
            return new MapCoordinates(eye.Position.Position, eye.Position.MapId);

        if (point.X <= _lastBox.Left + 0.5f || point.X >= _lastBox.Right - 0.5f
            || point.Y <= _lastBox.Top + 0.5f || point.Y >= _lastBox.Bottom - 0.5f)
        {
            var wx = point.X < _crosshair.X ? _origin.X - 16f : _origin.X + 16f;
            var wy = point.Y > _crosshair.Y ? _origin.Y - 16f : _origin.Y + 16f;
            return new MapCoordinates(wx, wy, _map);
        }

        if (!_ent.System<FirstPersonSystem>().FreeCursor)
            point = _crosshair;

        var xforms = _ent.System<SharedTransformSystem>();
        var clickable = _ent.System<ClickableSystem>();

        for (var i = _items.Count - 1; i >= 0; i--)
        {
            var item = _items[i];
            if (!_ent.EntityExists(item.Entity) || item.Horizontal)
                continue;

            if (item.Sprite)
            {
                if (!_ent.TryGetComponent(item.Entity, out SpriteComponent? sprite)
                    || !_ent.TryGetComponent(item.Entity, out TransformComponent? xform))
                    continue;

                var offset = (point - item.Screen) / (item.Scale * EyeManager.PixelsPerMeter);
                offset.Y = -offset.Y;
                if (!item.Bounds.Enlarged(0.05f).Contains(offset))
                    continue;

                var world = xforms.GetWorldPosition(xform) + (-eye.Rotation).RotateVec(offset);
                if (clickable.CheckClick((item.Entity, null, sprite, xform), world, eye, false, out _, out _, out _))
                    return new MapCoordinates(world, _map);

                continue;
            }

            var a = ToCamera(item.A, 0);
            var b = ToCamera(item.B, 0);
            var ray = (point.X - _center.X) / _focal;
            var denominator = b.X - a.X - ray * (b.Z - a.Z);
            if (MathF.Abs(denominator) < 1e-5f)
                continue;

            var t = (ray * a.Z - a.X) / denominator;
            var z = a.Z + (b.Z - a.Z) * t;
            if (t < 0 || t > 1 || z < Near)
                continue;

            var y = (_center.Y - point.Y) * z / _focal + EyeHeight;
            if (y >= item.BottomY && y <= item.TopY)
                return new MapCoordinates(xforms.GetWorldPosition(item.Entity), _map);
        }

        var side = (point.X - _center.X) / _focal;
        var down = (point.Y - _center.Y) / _focal;
        var distance = down > 0.01f ? MathF.Min(EyeHeight / down, 10f) : 10f;
        return new MapCoordinates(_origin + (_forward + _right * side) * distance, _map);
    }

    public Vector2 Unpick(Vector2 world)
    {
        var camera = ToCamera(world, 0.75f);
        if (Vector2.DistanceSquared(world, _origin) < 0.1f)
            camera = new Vector3(0, -0.3f, 1f);

        return camera.Z < 0.2f ? new Vector2(-10000, -10000) : Project(camera);
    }
}
