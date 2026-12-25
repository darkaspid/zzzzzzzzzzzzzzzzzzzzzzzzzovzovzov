// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Graphics;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Client.Cinematic;

public sealed partial class CinematicOverlay : Overlay
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    private readonly OverlayResourceCache<Resources> _cache = new();

    public CinematicOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = 1000;
    }

    private ShaderInstance Make(string id) => _proto.Index<ShaderPrototype>(id).InstanceUnique();

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || args.Viewport.Eye is not { } eye)
            return;

        var viewport = args.Viewport;
        var handle = args.WorldHandle;
        var bounds = args.WorldBounds;
        var res = _cache.GetForViewport(viewport, static _ => new Resources());

        if (res.ViewportSize != viewport.Size)
            Allocate(res, viewport.Size);

        void Pass(IRenderTexture target, ShaderInstance shader, Color? clear)
        {
            var scale = viewport.RenderScale * ((Vector2) target.Size / (Vector2) viewport.Size);
            var matrix = target.GetWorldToLocalMatrix(eye, scale);
            shader.SetParameter("invSize", Vector2.One / (Vector2) target.Size);

            handle.RenderInRenderTarget(target, () =>
            {
                handle.SetTransform(matrix);
                handle.UseShader(shader);
                handle.DrawRect(bounds, Color.White);
                handle.UseShader(null);
            }, clear);
        }

        // Fast 3-pass quarter/eighth-res bloom
        res.Bright.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        res.Bright.SetParameter("threshold", Math.Clamp(_cfg.GetCVar(CinematicCVars.BloomThreshold), 0.1f, 1f));
        Pass(res.Quarter, res.Bright, Color.Black);

        res.Down.SetParameter("source", res.Quarter.Texture);
        res.Down.SetParameter("texel", Vector2.One / (Vector2) res.Quarter.Size);
        Pass(res.Eighth, res.Down, Color.Black);

        res.Up.SetParameter("source", res.Eighth.Texture);
        res.Up.SetParameter("texel", Vector2.One / (Vector2) res.Eighth.Size);
        Pass(res.Quarter, res.Up, null);

        var grade = res.Grade;
        grade.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        grade.SetParameter("bloomTexture", res.Quarter.Texture);
        grade.SetParameter("bloomStrength", Math.Clamp(_cfg.GetCVar(CinematicCVars.Bloom), 0f, 2f));
        grade.SetParameter("halation", Math.Clamp(_cfg.GetCVar(CinematicCVars.Halation), 0f, 1f));
        grade.SetParameter("relief", Math.Clamp(_cfg.GetCVar(CinematicCVars.Relief), 0f, 1f));
        grade.SetParameter("crevice", Math.Clamp(_cfg.GetCVar(CinematicCVars.Crevice), 0f, 1f));
        grade.SetParameter("tonemap", Math.Clamp(_cfg.GetCVar(CinematicCVars.Tonemap), 0f, 1f));
        grade.SetParameter("cold", Math.Clamp(_cfg.GetCVar(CinematicCVars.ColdShadows), 0f, 1f));
        grade.SetParameter("vignette", Math.Clamp(_cfg.GetCVar(CinematicCVars.Vignette), 0f, 1f));

        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(grade);
        handle.DrawRect(bounds, Color.White);
        handle.UseShader(null);
    }

    private void Allocate(Resources res, Vector2i size)
    {
        res.Dispose();
        res.ViewportSize = size;

        var format = new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb);
        var linear = new TextureSampleParameters { Filter = true };

        var qSize = new Vector2i(Math.Max(1, size.X / 4), Math.Max(1, size.Y / 4));
        var eSize = new Vector2i(Math.Max(1, size.X / 8), Math.Max(1, size.Y / 8));

        res.Quarter = _clyde.CreateRenderTarget(qSize, format, linear, "cinematic-q");
        res.Eighth = _clyde.CreateRenderTarget(eSize, format, linear, "cinematic-e");

        res.Bright = Make("CinematicBright");
        res.Down = Make("CinematicDown");
        res.Up = Make("CinematicUp");
        res.Grade = Make("CinematicGrade");
    }

    protected override void DisposeBehavior()
    {
        _cache.Dispose();
        base.DisposeBehavior();
    }

    private sealed partial class Resources : IDisposable
    {
        public Vector2i ViewportSize;
        public IRenderTexture Quarter = default!;
        public IRenderTexture Eighth = default!;
        public ShaderInstance Bright = default!;
        public ShaderInstance Down = default!;
        public ShaderInstance Up = default!;
        public ShaderInstance Grade = default!;

        public void Dispose()
        {
            Quarter?.Dispose();
            Eighth?.Dispose();
            Bright?.Dispose();
            Down?.Dispose();
            Up?.Dispose();
            Grade?.Dispose();
        }
    }
}