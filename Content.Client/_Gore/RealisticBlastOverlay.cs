using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Gore;

public sealed class RealisticBlastWorldOverlay : Overlay
{
    private const float PixelSize = 1f / 32f;

    private readonly RealisticExplosionsClientSystem _system;
    private readonly IGameTiming _timing;
    private readonly ShaderPrototype? _fxProto;
    private readonly List<ShaderInstance> _fxPool = new(4);

    // Рисуется над тайлами и мобами, но ПОД маской FOV/теней (не светит сквозь закрытые стены).
    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

    public RealisticBlastWorldOverlay(
        RealisticExplosionsClientSystem system,
        IGameTiming timing,
        IPrototypeManager proto)
    {
        _system = system;
        _timing = timing;

        proto.TryIndex("RealisticBlastFx", out _fxProto);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_system.ActiveBlasts.Count == 0)
            return;

        var handle = args.WorldHandle;
        var now = _timing.CurTime;
        var shaderIdx = 0;

        foreach (var blast in _system.ActiveBlasts)
        {
            if (blast.MapId != args.MapId)
                continue;

            var elapsed = (float) (now - blast.StartTime).TotalSeconds;
            if (elapsed < 0f)
                continue;

            // 1. Тёмные обломки/щебень на полу (под дымом и огнём)
            DrawPixelDebris(handle, blast);

            // 2. Попиксельный FBM-шейдер взрыва (кратер, пылевая волна, чёрный дым, плазма)
            if (_fxProto != null)
            {
                if (shaderIdx >= _fxPool.Count)
                    _fxPool.Add(_fxProto.InstanceUnique());

                var fx = _fxPool[shaderIdx++];
                var halfExtent = MathF.Max(blast.MaxRadius + 1.0f, 6.5f);

                fx.SetParameter("worldCenter", blast.Position);
                fx.SetParameter("halfExtent", halfExtent);
                fx.SetParameter("elapsed", elapsed);
                fx.SetParameter("powerScale", blast.PowerScale);
                fx.SetParameter("maxRadius", blast.MaxRadius);
                fx.SetParameter("waveSpeed", blast.WaveSpeed);
                fx.SetParameter("totalDuration", blast.TotalDuration);
                fx.SetParameter("seed", blast.Seed);

                var quad = new Box2(
                    blast.Position.X - halfExtent,
                    blast.Position.Y - halfExtent,
                    blast.Position.X + halfExtent,
                    blast.Position.Y + halfExtent);

                handle.UseShader(fx);
                handle.DrawRect(quad, Color.White);
                handle.UseShader(null);
            }

            // 3. Попиксельные раскалённые искры с пунктирным следом и тлеющие угли
            DrawPixelSparks(handle, blast);
            DrawPixelEmbers(handle, blast, elapsed);
        }
    }

    private static void DrawPixelDebris(DrawingHandleWorld handle, ActiveBlastVisual blast)
    {
        for (var i = 0; i < blast.Debris.Length; i++)
        {
            ref readonly var db = ref blast.Debris[i];
            if (db.Age >= db.Lifetime)
                continue;

            var fade = db.Age > db.Lifetime * 0.7f
                ? 1f - (db.Age - db.Lifetime * 0.7f) / (db.Lifetime * 0.3f)
                : 1f;

            var col = new Color(db.Shade, db.Shade * 0.94f, db.Shade * 0.90f, 0.92f * fade);
            DrawSnappedPixel(handle, db.Pos, db.Large ? 2 : 1, col);
        }
    }

    private static void DrawPixelSparks(DrawingHandleWorld handle, ActiveBlastVisual blast)
    {
        for (var i = 0; i < blast.Sparks.Length; i++)
        {
            ref readonly var sp = ref blast.Sparks[i];
            if (sp.Age >= sp.Lifetime)
                continue;

            var t = sp.Age / sp.Lifetime;
            var inv = 1f - t;
            var speed = sp.Vel.Length();
            if (speed < 0.25f)
                continue;

            var dir = sp.Vel / speed;
            var headCol = sp.HotWhite
                ? Color.InterpolateBetween(new Color(1.0f, 0.99f, 0.88f, inv), new Color(1.0f, 0.44f, 0.08f, inv), t)
                : Color.InterpolateBetween(new Color(1.0f, 0.78f, 0.22f, inv), new Color(0.82f, 0.16f, 0.03f, inv), t);

            // Головка искры (1x1 пиксель в сетке SS14)
            DrawSnappedPixel(handle, sp.Pos, 1, headCol);

            // Пиксельный хвост из 1..4 точек пропорционально скорости
            var steps = Math.Clamp((int) (speed * 0.18f), 1, 4);
            for (var s = 1; s <= steps; s++)
            {
                var tailPos = sp.Pos - dir * (s * PixelSize * 1.35f);
                var tailFactor = (1f - (float) s / (steps + 1)) * inv;
                var tailCol = Color.InterpolateBetween(
                    new Color(1.0f, 0.56f, 0.12f, tailFactor * 0.85f),
                    new Color(0.65f, 0.10f, 0.02f, tailFactor * 0.55f),
                    (float) s / steps);
                DrawSnappedPixel(handle, tailPos, 1, tailCol);
            }
        }
    }

    private static void DrawPixelEmbers(DrawingHandleWorld handle, ActiveBlastVisual blast, float elapsed)
    {
        for (var i = 0; i < blast.Embers.Length; i++)
        {
            ref readonly var em = ref blast.Embers[i];
            if (em.Age >= em.Lifetime)
                continue;

            var t = em.Age / em.Lifetime;
            var flicker = MathF.Sin(elapsed * 22f + em.Phase) > -0.25f ? 1f : 0.35f;
            var alpha = MathF.Pow(1f - t, 1.2f) * flicker;

            var col = t < 0.45f
                ? new Color(1.0f, 0.68f, 0.16f, alpha)
                : new Color(0.88f, 0.20f, 0.04f, alpha * 0.85f);

            DrawSnappedPixel(handle, em.Pos, 1, col);
        }
    }

    private static void DrawSnappedPixel(DrawingHandleWorld handle, Vector2 worldPos, int pixelCount, Color color)
    {
        var px = MathF.Floor(worldPos.X * 32f) * PixelSize;
        var py = MathF.Floor(worldPos.Y * 32f) * PixelSize;
        var size = PixelSize * pixelCount;
        handle.DrawRect(new Box2(px, py, px + size, py + size), color);
    }
}

public sealed class RealisticBlastPostProcessOverlay : Overlay
{
    private readonly RealisticExplosionsClientSystem _system;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance? _shader;

    // КЛЮЧЕВОЕ ИСПРАВЛЕНИЕ: WorldSpace + WorldBounds гарантирует 1:1 с SCREEN_TEXTURE без растяжения!
    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public RealisticBlastPostProcessOverlay(
        RealisticExplosionsClientSystem system,
        IGameTiming timing,
        IPrototypeManager proto)
    {
        _system = system;
        _timing = timing;
        ZIndex = 100;

        if (proto.TryIndex<ShaderPrototype>("RealisticBlastPostProcess", out var shaderProto))
            _shader = shaderProto.InstanceUnique();
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (_system.ActiveBlasts.Count == 0 || _shader == null || ScreenTexture == null)
            return;

        var now = _timing.CurTime;
        var vpSize = args.Viewport.Size;
        if (vpSize.X <= 0 || vpSize.Y <= 0)
            return;

        var aspect = (float) vpSize.X / vpSize.Y;

        var totalFlash = 0f;
        var totalExposure = 0f;
        var totalChroma = 0f;
        var totalConcussion = 0f;
        var shake = Vector2.Zero;

        var pos0 = Vector2.Zero;
        var data0 = Vector4.Zero;
        var pos1 = Vector2.Zero;
        var data1 = Vector4.Zero;
        var pos2 = Vector2.Zero;
        var data2 = Vector4.Zero;
        var slot = 0;

        foreach (var blast in _system.ActiveBlasts)
        {
            if (blast.MapId != args.MapId)
                continue;

            var elapsed = (float) (now - blast.StartTime).TotalSeconds;
            if (elapsed < 0f)
                continue;

            // Короткая жёсткая вспышка + лёгкая переэкспозиция камеры
            if (blast.ScreenFlashIntensity > 0.005f && elapsed < blast.FlashDuration * 2.1f)
            {
                var flashT = Math.Clamp(elapsed / blast.FlashDuration, 0f, 1f);
                totalFlash += blast.ScreenFlashIntensity * MathF.Pow(1f - flashT, 2.0f);

                var expT = Math.Clamp(elapsed / (blast.FlashDuration * 2.1f), 0f, 1f);
                totalExposure += blast.ScreenFlashIntensity * MathF.Pow(1f - expT, 1.8f);
            }

            // Контузия и микротряска строго в момент прихода ударной волны
            var sinceHit = elapsed - blast.ConcussionDelay;
            if (blast.ConcussionIntensity > 0.01f && sinceHit >= 0f && sinceHit < 1.15f)
            {
                var hitT = sinceHit / 1.15f;
                var decay = MathF.Pow(1f - hitT, 2.2f);
                var strength = blast.ConcussionIntensity * decay;

                totalConcussion += strength;
                totalChroma += strength * 0.9f;

                if (sinceHit < 0.34f)
                {
                    var shakeDecay = MathF.Pow(1f - sinceHit / 0.34f, 2.2f);
                    var amp = 0.016f * blast.ConcussionIntensity * shakeDecay;
                    shake += new Vector2(
                        MathF.Sin(sinceHit * 105f) * amp,
                        MathF.Cos(sinceHit * 87f) * amp);
                }
            }

            // Параметры преломления ударной волны и теплового марева (до 3 взрывов одновременно)
            if (slot < 3)
            {
                var localCenter = args.Viewport.WorldToLocal(blast.Position);
                var centerUv = new Vector2(localCenter.X / vpSize.X, 1f - localCenter.Y / vpSize.Y);

                var frontWorldR = elapsed * blast.WaveSpeed;
                var ringRadiusUv = 0f;
                var ringWidthUv = 0f;
                var distortion = 0f;

                if (frontWorldR <= blast.MaxRadius)
                {
                    var edgeLocal = args.Viewport.WorldToLocal(blast.Position + new Vector2(frontWorldR, 0f));
                    ringRadiusUv = (edgeLocal - localCenter).Length() / vpSize.Y;

                    var widthWorld = Math.Clamp(0.55f + blast.PowerScale * 0.22f, 0.55f, 1.35f);
                    var widthEdge = args.Viewport.WorldToLocal(blast.Position + new Vector2(widthWorld, 0f));
                    ringWidthUv = MathF.Max(0.012f, (widthEdge - localCenter).Length() / vpSize.Y);

                    var progress = frontWorldR / MathF.Max(blast.MaxRadius, 0.1f);
                    distortion = MathF.Pow(1f - progress, 1.3f) * Math.Clamp(0.012f + blast.PowerScale * 0.0055f, 0.014f, 0.032f);
                }

                var heatRadiusUv = 0f;
                if (elapsed < 2.8f)
                {
                    var heatDecay = MathF.Pow(1f - elapsed / 2.8f, 1.4f);
                    var heatWorld = Math.Clamp(1.1f + blast.PowerScale * 0.55f, 1.2f, 3.2f) * (0.45f + 0.55f * heatDecay);
                    var heatEdge = args.Viewport.WorldToLocal(blast.Position + new Vector2(heatWorld, 0f));
                    heatRadiusUv = (heatEdge - localCenter).Length() / vpSize.Y * heatDecay;
                }

                if (distortion > 0.0005f || heatRadiusUv > 0.004f)
                {
                    var data = new Vector4(ringRadiusUv, ringWidthUv, distortion, heatRadiusUv);
                    if (slot == 0) { pos0 = centerUv; data0 = data; }
                    else if (slot == 1) { pos1 = centerUv; data1 = data; }
                    else { pos2 = centerUv; data2 = data; }
                    slot++;
                }
            }
        }

        if (slot == 0 && totalFlash <= 0.004f && totalExposure <= 0.004f && totalConcussion <= 0.004f)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("aspectRatio", aspect);
        _shader.SetParameter("blastPos0", pos0);
        _shader.SetParameter("blastData0", data0);
        _shader.SetParameter("blastPos1", pos1);
        _shader.SetParameter("blastData1", data1);
        _shader.SetParameter("blastPos2", pos2);
        _shader.SetParameter("blastData2", data2);
        _shader.SetParameter("screenFx", new Vector4(
            Math.Clamp(totalFlash, 0f, 0.96f),
            Math.Clamp(totalExposure, 0f, 0.95f),
            Math.Clamp(totalChroma, 0f, 0.9f),
            Math.Clamp(totalConcussion, 0f, 0.95f)));
        _shader.SetParameter("shakeOffset", shake);

        args.WorldHandle.UseShader(_shader);
        args.WorldHandle.DrawRect(args.WorldBounds, Color.White);
        args.WorldHandle.UseShader(null);
    }
}