using System.Numerics;
using Content.Shared._Goobstation.ZLevels;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client._Goobstation.ZLevels;

/// <summary>
/// Вид вниз. Нижний этаж рендерится ВТОРЫМ viewport'ом движка тем же глазом, сдвинутым на смещение этажей
/// (полноценные спрайты, свет и тени, без ручной отрисовки тайлов). Затем шейдер семплирует его по FRAGCOORD и
/// рисуется только поверх тайлов-проёмов: дыра — тёмный, стекло — размытый, перила — светлее.
/// Размер viewport'а и глаз синхронизированы с основным, поэтому зум/разрешение не «съезжают».
/// Если картинка вверх ногами — поставьте FlipY = true.
/// </summary>
public sealed partial class ZLowerViewOverlay : Overlay
{
    public const bool FlipY = false;

    [Dependency] IEntityManager _ent = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IClyde _clyde = default!;
    [Dependency] IEyeManager _eyes = default!;

    private readonly ZLevelSystem _z;
    private readonly SharedTransformSystem _xform;
    private readonly ShaderInstance[] _shaders = new ShaderInstance[3]; // Hole, Glass, Railing
    private readonly List<(Vector2 Pos, Angle Rot, int Kind)> _draw = new();
    private readonly Robust.Shared.Graphics.Eye _eye = new();
    private IClydeViewport? _vp;
    private Vector2i _vpSize;
    private Vector2 _renderScale = Vector2.One;
    private Texture? _tex;
    private EntityUid _grid, _below;
    private MapId _mapId;
    private bool _busy;

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

    public ZLowerViewOverlay()
    {
        IoCManager.InjectDependencies(this);
        _z = _ent.System<ZLevelSystem>();
        _xform = _ent.System<SharedTransformSystem>();

        // darkness, blur, alpha, tint
        Make(0, 0.38f, 1.2f, 1.0f, new Vector3(0.85f, 0.90f, 1.00f));
        Make(1, 0.50f, 2.4f, 0.9f, new Vector3(0.80f, 0.90f, 1.00f));
        Make(2, 0.22f, 0.6f, 1.0f, new Vector3(1.00f, 1.00f, 1.00f));
        _eye.DrawFov = false;
    }

    private void Make(int i, float dark, float blur, float alpha, Vector3 tint)
    {
        var s = _proto.Index<ShaderPrototype>("ZLowerView").InstanceUnique();
        s.SetParameter("darkness", dark);
        s.SetParameter("blur", blur);
        s.SetParameter("alpha", alpha);
        s.SetParameter("tint", tint);
        s.SetParameter("flipY", FlipY ? 1f : 0f);
        _shaders[i] = s;
    }

    /// <summary>
    /// Вызывается из FrameUpdate ДО основного рендера: считает проёмы, двигает нижний viewport
    /// и рендерит его в текстуру. Рендерить viewport внутри Draw нельзя — это реентерабельно ломает
    /// итерацию сущностей Clyde ("Collection was modified").
    /// </summary>
    public void Tick()
    {
        _draw.Clear();
        _tex = null;

        if (_busy || _vpSize == default) return;
        if (_player.LocalEntity is not { } me || !_ent.TryGetComponent(me, out TransformComponent? xf)
            || xf.GridUid is not { } g || _z.Below(g) is not { } below)
            return;

        var eye = _eyes.CurrentEye;
        if (eye == null) return;

        // ViewOpenings — сетевые слепки (ZOpeningViewComponent): маркеры ZOpening ghost-only,
        // поэтому у обычных игроков их нет, а слепки есть. Сервер отдаёт их все (global PVS override),
        // дальность не режем — за экраном их всё равно отсеет BeforeDraw.
        foreach (var o in _z.ViewOpenings)
        {
            if (!_ent.TryGetComponent(o, out ZOpeningViewComponent? op) || !op.Enabled) continue;
            var oxf = _ent.GetComponent<TransformComponent>(o);
            if (oxf.GridUid != g) continue;
            var wp = _xform.GetWorldPosition(oxf);

            var kind = op.Kind == ZOpeningKind.Railing ? 2 : op.Kind == ZOpeningKind.Glass && !op.Broken ? 1 : 0;
            _draw.Add((wp, _xform.GetWorldRotation(oxf), kind));
            if (_draw.Count >= ZConfig.ClientMaxOpenings) break;
        }
        if (_draw.Count == 0) return;

        _grid = g;
        _below = below;
        _mapId = xf.MapID;

        if (_vp == null || _vp.Size != _vpSize)
        {
            _vp?.Dispose();
            _vp = _clyde.CreateViewport(_vpSize, "ZLowerView");
        }

        var offset = _xform.GetWorldPosition(_below) - _xform.GetWorldPosition(_grid);
        _eye.Position = new MapCoordinates(eye.Position.Position + offset, eye.Position.MapId);
        _eye.Offset = eye.Offset;
        _eye.Rotation = eye.Rotation;
        _eye.Zoom = eye.Zoom;
        _vp.Eye = _eye;
        _vp.RenderScale = _renderScale;

        _busy = true;
        try { _vp.Render(); }
        finally { _busy = false; }

        _tex = _vp.RenderTarget.Texture;
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        _vpSize = args.Viewport.Size;
        _renderScale = args.Viewport.RenderScale;
        if (_busy || _tex == null || _draw.Count == 0 || args.MapId != _mapId) return false;

        var bounds = args.WorldAABB.Enlarged(1f);
        var any = false;
        foreach (var (pos, _, _) in _draw)
            if (bounds.Contains(pos)) { any = true; break; }
        return any;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_tex == null) return;

        var h = args.WorldHandle;
        for (var k = 0; k < 3; k++)
        {
            var sh = _shaders[k];
            sh.SetParameter("lowerTex", _tex);
            h.UseShader(sh);
            foreach (var (pos, rot, kind) in _draw)
                if (kind == k) h.DrawRect(new Box2Rotated(Box2.CenteredAround(pos, Vector2.One), rot, pos), Color.White);
        }
        h.UseShader(null);
    }

    public void Cleanup()
    {
        _vp?.Dispose();
        _vp = null;
        _tex = null;
    }
}
