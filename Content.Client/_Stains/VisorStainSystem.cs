using System.Linq;
using System.Numerics;
using Content.Shared._Gore;
using Content.Shared._Stains;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Stains;

public sealed class VisorLayerState
{
    public string? ReagentKey;
    public Color Color = Color.Transparent;
    public Color TargetColor = Color.Transparent;
    public float Amount;
    public float TargetAmount;
    public float Wetness;
    public float TargetWetness;
    public float SplashAnim = 1f;
    public float Drip;
}

/// <summary>
/// Tracks persistent dirt/blood on the local player's worn helmet/glasses/mask
/// plus transient screen-space blood splatters from nearby GoreSprayEvents with smooth animations.
/// </summary>
public sealed partial class VisorStainSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly TransformSystem _transform = default!;

    /// <summary>Transient blood burst hitting the screen/camera from nearby gore.</summary>
    public Color SplatterColor = Color.FromHex("#800000");
    private Color _splatterTargetColor = Color.FromHex("#800000");
    public float SplatterStrength;
    private float _splatterTarget;
    public float SplatterImpact = 1f;
    public float SplatterDrip;
    public Vector2 ImpactDir = new(0f, -1f);

    public bool HasVisor;
    public float VisorFade;
    public float Seed = 17f;

    public readonly VisorLayerState[] Layers =
    {
        new(),
        new(),
        new(),
    };

    private EntityUid? _lastLocalEntity;
    private readonly List<StainEntry> _stainBuffer = new(16);

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<GoreSprayEvent>(OnGoreSpray);
        _overlays.AddOverlay(new VisorStainOverlay(this, _proto, _timing));
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<VisorStainOverlay>();
    }

    private void ResetAll()
    {
        SplatterStrength = 0f;
        _splatterTarget = 0f;
        SplatterImpact = 1f;
        SplatterDrip = 0f;
        HasVisor = false;
        VisorFade = 0f;

        for (var i = 0; i < Layers.Length; i++)
        {
            var l = Layers[i];
            l.ReagentKey = null;
            l.Color = Color.Transparent;
            l.TargetColor = Color.Transparent;
            l.Amount = 0f;
            l.TargetAmount = 0f;
            l.Wetness = 0f;
            l.TargetWetness = 0f;
            l.SplashAnim = 1f;
            l.Drip = 0f;
        }
    }

    private void OnGoreSpray(GoreSprayEvent ev)
    {
        if (_player.LocalEntity is not { } local || TerminatingOrDeleted(local))
            return;

        var origin = GetCoordinates(ev.Origin);
        if (!origin.IsValid(EntityManager))
            return;

        var sprayMap = _transform.ToMapCoordinates(origin);
        var localMap = _transform.GetMapCoordinates(local);
        if (sprayMap.MapId != localMap.MapId)
            return;

        var delta = sprayMap.Position - localMap.Position;
        var dist = delta.Length();
        if (dist > 4.5f)
            return;

        var proximity = Math.Clamp(1f - dist / 4.5f, 0f, 1f);
        var intensity = Math.Clamp(ev.Count / 65f, 0.25f, 1.2f) * proximity * (ev.Pulses > 0 ? 0.5f : 1f);
        if (intensity < 0.08f)
            return;

        // Направление удара брызг в экранных координатах (world +Y вверх -> screen +Y вниз).
        if (dist > 0.08f)
        {
            var wDir = delta / dist;
            ImpactDir = Vector2.Normalize(new Vector2(wDir.X, -wDir.Y));
        }
        else
        {
            ImpactDir = new Vector2(0f, -1f);
        }

        if (SplatterStrength < 0.04f)
        {
            SplatterColor = ev.Color;
            _splatterTargetColor = ev.Color;
            SplatterDrip = 0f;
            SplatterImpact = 0f;
        }
        else
        {
            _splatterTargetColor = Color.InterpolateBetween(_splatterTargetColor, ev.Color, 0.65f);
            SplatterImpact = MathF.Min(SplatterImpact, 0.22f);
            SplatterDrip *= 0.55f;
        }

        _splatterTarget = MathF.Min(1f, _splatterTarget + intensity * 0.85f);
    }

    private static float Smooth(float cur, float target, float rate, float dt)
        => cur + (target - cur) * (1f - MathF.Exp(-rate * dt));

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var dt = Math.Clamp(frameTime, 0.0001f, 0.05f);
        var local = _player.LocalEntity;

        if (local != _lastLocalEntity)
        {
            _lastLocalEntity = local;
            ResetAll();
        }

        // 1. Плавная анимация свежего брызга (быстрый шлепок на стекло -> стекание -> исчезновение).
        if (_splatterTarget > 0f || SplatterStrength > 0.002f)
        {
            var rampRate = _splatterTarget > SplatterStrength ? 12.5f : 4.2f;
            SplatterStrength = Smooth(SplatterStrength, _splatterTarget, rampRate, dt);
            SplatterColor = Color.InterpolateBetween(SplatterColor, _splatterTargetColor, 1f - MathF.Exp(-8f * dt));

            if (SplatterImpact < 1f)
                SplatterImpact = MathF.Min(1f, SplatterImpact + dt * 3.4f);

            var decay = HasVisor ? 0.075f : 0.22f;
            _splatterTarget = MathF.Max(0f, _splatterTarget - decay * dt);

            if (SplatterStrength > 0.015f)
            {
                // Свежие капли активно стекают вниз по стеклу.
                SplatterDrip = MathF.Min(0.32f, SplatterDrip + (0.045f + SplatterStrength * 0.075f) * dt);
            }
            else if (_splatterTarget <= 0.001f)
            {
                SplatterStrength = 0f;
                SplatterDrip = 0f;
                SplatterImpact = 1f;
            }
        }

        // 2. Сбор пятен со шлема, очков и маски.
        HasVisor = false;
        _stainBuffer.Clear();
        var seed = 0;

        if (local is { } uid && !TerminatingOrDeleted(uid))
        {
            if (_inventory.TryGetSlotEntity(uid, "head", out var headItem))
            {
                HasVisor = true;
                if (TryComp<StainableComponent>(headItem, out var headStain))
                {
                    _stainBuffer.AddRange(headStain.Stains);
                    seed += headStain.Seed;
                }
            }

            if (_inventory.TryGetSlotEntity(uid, "eyes", out var eyesItem))
            {
                HasVisor = true;
                if (TryComp<StainableComponent>(eyesItem, out var eyesStain))
                {
                    _stainBuffer.AddRange(eyesStain.Stains);
                    seed += eyesStain.Seed;
                }
            }

            if (_inventory.TryGetSlotEntity(uid, "mask", out var maskItem)
                && TryComp<StainableComponent>(maskItem, out var maskStain))
            {
                HasVisor = true;
                _stainBuffer.AddRange(maskStain.Stains);
                seed += maskStain.Seed;
            }
        }

        // Плавное появление/исчезновение слоя при надевании или снятии визора.
        var visorTarget = HasVisor ? 1f : 0f;
        VisorFade = Smooth(VisorFade, visorTarget, HasVisor ? 8.5f : 7.0f, dt);

        if (!HasVisor)
        {
            // При снятии шлема/очков просто доигрываем мягкий fade-out, не сбрасывая узор.
            if (VisorFade < 0.005f)
            {
                VisorFade = 0f;
                for (var i = 0; i < Layers.Length; i++)
                {
                    Layers[i].ReagentKey = null;
                    Layers[i].Amount = 0f;
                    Layers[i].TargetAmount = 0f;
                    Layers[i].Drip = 0f;
                    Layers[i].SplashAnim = 1f;
                }
            }
            return;
        }

        if (seed > 0)
            Seed = seed;

        // 3. Обновляем цели слоёв с привязкой к реагенту (чтобы узор не прыгал при смене порядка!).
        for (var i = 0; i < Layers.Length; i++)
            Layers[i].TargetAmount = 0f;

        if (_stainBuffer.Count > 0)
        {
            var now = _timing.CurTime;
            var merged = _stainBuffer
                .GroupBy(s => s.Reagent)
                .Select(g =>
                {
                    var sample = g.First();
                    var total = g.Sum(s => s.Amount);
                    var dried = g.All(s => now >= s.DriesAt);
                    var shade = dried ? 0.56f : 1f;
                    var col = new Color(
                        sample.Color.R * shade,
                        sample.Color.G * shade,
                        sample.Color.B * shade,
                        dried ? 0.86f : 0.96f);
                    var cover = Math.Clamp(total / StainableComponent.Capacity, 0f, 1f);
                    return (
                        Key: sample.Reagent.ToString() ?? string.Empty,
                        Color: col,
                        Amount: cover,
                        Wetness: dried ? 0f : 1f);
                })
                .OrderByDescending(x => x.Amount)
                .Take(Layers.Length)
                .ToList();

            var usedSlots = new bool[Layers.Length];

            // Сначала матчим уже существующие слоты по ключу реагента.
            for (var m = 0; m < merged.Count; m++)
            {
                var item = merged[m];
                var slot = -1;
                for (var i = 0; i < Layers.Length; i++)
                {
                    if (!usedSlots[i] && Layers[i].ReagentKey == item.Key)
                    {
                        slot = i;
                        break;
                    }
                }

                if (slot < 0)
                    continue;

                usedSlots[slot] = true;
                ApplyTargetToSlot(Layers[slot], item.Key, item.Color, item.Amount, item.Wetness, isNew: false);
            }

            // Новые реагенты кладём в свободные или самые слабые слоты.
            for (var m = 0; m < merged.Count; m++)
            {
                var item = merged[m];
                var alreadyMapped = false;
                for (var i = 0; i < Layers.Length; i++)
                {
                    if (usedSlots[i] && Layers[i].ReagentKey == item.Key)
                    {
                        alreadyMapped = true;
                        break;
                    }
                }

                if (alreadyMapped)
                    continue;

                var bestSlot = -1;
                var lowest = float.MaxValue;
                for (var i = 0; i < Layers.Length; i++)
                {
                    if (usedSlots[i])
                        continue;
                    if (Layers[i].Amount < lowest)
                    {
                        lowest = Layers[i].Amount;
                        bestSlot = i;
                    }
                }

                if (bestSlot < 0)
                    continue;

                usedSlots[bestSlot] = true;
                ApplyTargetToSlot(Layers[bestSlot], item.Key, item.Color, item.Amount, item.Wetness, isNew: true);
            }
        }

        // 4. Плавная интерполяция количества, цвета, влажности, разлёта и стекания.
        for (var i = 0; i < Layers.Length; i++)
        {
            var l = Layers[i];
            var rate = l.TargetAmount > l.Amount ? 6.2f : 7.5f;
            l.Amount = Smooth(l.Amount, l.TargetAmount, rate, dt);

            if (l.TargetAmount > 0.005f)
            {
                l.Color = Color.InterpolateBetween(l.Color, l.TargetColor, 1f - MathF.Exp(-3.5f * dt));
                l.Wetness = Smooth(l.Wetness, l.TargetWetness, l.TargetWetness > l.Wetness ? 7.0f : 0.85f, dt);

                if (l.SplashAnim < 1f)
                    l.SplashAnim = MathF.Min(1f, l.SplashAnim + dt * 3.1f);

                // Пока пятно свежее/влажное — потёки медленно ползут вниз и застывают при высыхании.
                if (l.Wetness > 0.06f && l.Amount > 0.04f)
                    l.Drip = MathF.Min(0.20f, l.Drip + l.Wetness * (0.014f + l.Amount * 0.026f) * dt);
            }
            else if (l.Amount < 0.004f)
            {
                l.Amount = 0f;
                l.ReagentKey = null;
                l.Wetness = 0f;
                l.Drip = 0f;
                l.SplashAnim = 1f;
            }
        }
    }

    private static void ApplyTargetToSlot(
        VisorLayerState slot,
        string key,
        Color color,
        float amount,
        float wetness,
        bool isNew)
    {
        if (isNew || slot.Amount < 0.015f)
        {
            slot.ReagentKey = key;
            slot.Color = color;
            slot.TargetColor = color;
            slot.TargetAmount = amount;
            slot.Wetness = wetness;
            slot.TargetWetness = wetness;
            slot.SplashAnim = 0f;
            slot.Drip = 0f;
            return;
        }

        // Если на уже грязный визор прилетела новая порция — запускаем короткую волну свежего разлёта.
        if (amount > slot.Amount + 0.06f)
        {
            slot.SplashAnim = MathF.Min(slot.SplashAnim, 0.30f);
            slot.Wetness = MathF.Max(slot.Wetness, wetness);
        }

        slot.ReagentKey = key;
        slot.TargetColor = color;
        slot.TargetAmount = amount;
        slot.TargetWetness = wetness;
    }
}

/// <summary>Pure alpha-blended screen-space visor stain overlay (never shifts or crops the viewport).</summary>
public sealed class VisorStainOverlay : Overlay
{
    private readonly VisorStainSystem _system;
    private readonly IGameTiming _timing;
    private readonly ShaderInstance _shader;

    public override OverlaySpace Space => OverlaySpace.ScreenSpace;

    public VisorStainOverlay(VisorStainSystem system, IPrototypeManager proto, IGameTiming timing)
    {
        _system = system;
        _timing = timing;
        _shader = proto.Index<ShaderPrototype>("VisorStainOverlay").InstanceUnique();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var visorCover = (_system.Layers[0].Amount + _system.Layers[1].Amount + _system.Layers[2].Amount) * _system.VisorFade;
        return visorCover > 0.005f || _system.SplatterStrength > 0.005f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var bounds = args.ViewportBounds;
        var aspect = bounds.Height > 0 ? (float) bounds.Width / bounds.Height : 16f / 9f;

        var l0 = _system.Layers[0];
        var l1 = _system.Layers[1];
        var l2 = _system.Layers[2];

        _shader.SetParameter("color0", l0.Color);
        _shader.SetParameter("color1", l1.Color);
        _shader.SetParameter("color2", l2.Color);
        _shader.SetParameter("amounts", new Vector3(
            l0.Amount * _system.VisorFade,
            l1.Amount * _system.VisorFade,
            l2.Amount * _system.VisorFade));
        _shader.SetParameter("anims", new Vector3(l0.SplashAnim, l1.SplashAnim, l2.SplashAnim));
        _shader.SetParameter("drips", new Vector3(l0.Drip, l1.Drip, l2.Drip));
        _shader.SetParameter("wetness", new Vector3(l0.Wetness, l1.Wetness, l2.Wetness));

        _shader.SetParameter("splatterColor", _system.SplatterColor);
        _shader.SetParameter("splatterFx", new Vector4(
            _system.SplatterStrength,
            _system.SplatterImpact,
            _system.SplatterDrip,
            _system.VisorFade));
        _shader.SetParameter("impactDir", _system.ImpactDir);
        _shader.SetParameter("hasVisor", _system.HasVisor ? 1f : 0f);
        _shader.SetParameter("seed", _system.Seed);
        _shader.SetParameter("time", (float) _timing.RealTime.TotalSeconds);
        _shader.SetParameter("aspect", aspect);

        var handle = args.ScreenHandle;
        handle.UseShader(_shader);
        handle.DrawTextureRect(Texture.White, bounds);
        handle.UseShader(null);
    }
}