using System;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.StatusEffect;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Effects;

public sealed partial class VitalsOverlay : Overlay
{
    [Dependency] IEntityManager _ent = default!;
    [Dependency] IPlayerManager _player = default!;
    [Dependency] IPrototypeManager _proto = default!;
    [Dependency] IGameTiming _timing = default!;

    private readonly ShaderInstance _shader;
    private MobThresholdSystem? _thresholds;
    private SharedFlashSystem? _flashSys;
    private StatusEffectsSystem? _statusSys;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    // Smoothed state
    private float _pain, _oxy, _crit, _dead, _hit;
    private float _heartPhase;
    private float _lastTotal = -1f;
    private EntityUid? _lastEnt;
    private TimeSpan _lastUpdate;

    // Flash
    private float _flashT = 999f, _flashDur = 1f;

    // Shader values
    private float _pulse, _breath, _flash;

    public VitalsOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index<ShaderPrototype>("VitalsEffect").InstanceUnique();
        ZIndex = 200;
        ClientEffects.FlashRequested += OnFlash;
    }

    public void Detach() => ClientEffects.FlashRequested -= OnFlash;

    private void OnFlash(float seconds)
    {
        // seconds <= 0 means "duration unknown" (ReceiveFlash had no argument)
        _flashDur = seconds <= 0f ? 4f : MathF.Max(0.25f, seconds);
        _flashT = 0f;
    }

    private static float Smooth(float cur, float target, float rate, float dt)
        => cur + (target - cur) * (1f - MathF.Exp(-rate * dt));

    private static float Sat(float v) => Math.Clamp(v, 0f, 1f);

    /// <summary>Flash envelope over progress 0..1: full white-out, hold, smooth decay.</summary>
    private static float FlashEnvelope(float p)
    {
        if (p >= 1f)
            return 0f;
        var k = Sat((p - 0.30f) / 0.70f);
        return p < 0.30f ? 1f : 1f - k * k * (3f - 2f * k);
    }

    /// <summary>Lub-dub waveform, phase in 0..1.</summary>
    private static float Heartbeat(float phase)
    {
        var a = (phase - 0.00f) * 12f;
        var b = (phase - 0.22f) * 14f;
        return MathF.Min(1f, MathF.Exp(-a * a) + 0.6f * MathF.Exp(-b * b));
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (!ClientEffects.Enabled)
            return false;

        var uid = _player.LocalEntity;

        if (!ClientEffects.DebugActive)
        {
            if (uid == null || !_ent.TryGetComponent(uid.Value, out EyeComponent? eye))
                return false;
            if (args.Viewport.Eye != eye.Eye)
                return false;
        }

        var now = _timing.RealTime;
        var dt = _lastUpdate == TimeSpan.Zero ? 0.016f : (float)(now - _lastUpdate).TotalSeconds;
        _lastUpdate = now;
        dt = Math.Clamp(dt, 0.0001f, 0.1f);

        // ---- read targets -------------------------------------------------
        float painT = 0f, oxyT = 0f, critT = 0f, deadT = 0f;

        if (ClientEffects.DebugActive)
        {
            painT = ClientEffects.DbgPain;
            oxyT = ClientEffects.DbgOxygen;
            critT = ClientEffects.DbgCrit;
            deadT = ClientEffects.DbgDead;
        }
        else if (uid != null)
        {
            if (_lastEnt != uid)
            {
                _lastEnt = uid;
                _lastTotal = -1f;
                _pain = _oxy = _crit = _dead = _hit = 0f;
            }

            if (_ent.TryGetComponent(uid.Value, out MobStateComponent? ms))
            {
                critT = ms.CurrentState == MobState.Critical ? 1f : 0f;
                deadT = ms.CurrentState == MobState.Dead ? 1f : 0f;
            }

            if (_ent.TryGetComponent(uid.Value, out DamageableComponent? dmg))
            {
                _thresholds ??= _ent.System<MobThresholdSystem>();
                var critLimit = 100f;
                if (_thresholds.TryGetThresholdForState(uid.Value, MobState.Critical, out var th) && th != null)
                    critLimit = MathF.Max(1f, th.Value.Float());

                var total = dmg.TotalDamage.Float();
                var asp = 0f;
                if (dmg.Damage.DamageDict.TryGetValue("Asphyxiation", out var a))
                    asp = a.Float();

                painT = Sat(MathF.Max(0f, total - asp) / critLimit);
                oxyT = Sat(asp / (critLimit * 0.6f));

                if (_lastTotal >= 0f && total > _lastTotal + 0.5f)
                    _hit = MathF.Min(1f, _hit + (total - _lastTotal) / 25f + 0.25f);
                _lastTotal = total;
            }
        }

        // ---- animate ------------------------------------------------------
        _pain = Smooth(_pain, painT, 3.0f, dt);
        _oxy = Smooth(_oxy, oxyT, 1.5f, dt);
        _crit = Smooth(_crit, critT, 1.2f, dt);
        _dead = Smooth(_dead, deadT, 0.8f, dt);
        _hit = MathF.Max(0f, _hit - dt * 2.2f);

        // Heartbeat: faster with pain/asphyxia, slow and heavy in crit, stops when dead.
        var bpm = 62f + _pain * 70f + _oxy * 35f;
        bpm = MathHelperLerp(bpm, 38f, _crit);
        bpm *= 1f - _dead;
        _heartPhase = (_heartPhase + bpm / 60f * dt) % 1f;
        _pulse = Heartbeat(_heartPhase) * (1f - _dead);

        var t = (float)(now.TotalSeconds % 3600.0);
        _breath = 0.5f + 0.5f * MathF.Sin(t * (1.2f + _oxy * 1.8f));

        // Flash, source 1: manual (fx_flash / ClientEffects.Flash).
        _flashT += dt;
        var manual = FlashEnvelope(_flashT / _flashDur) * MathF.Min(1f, _flashT / 0.04f);

        // Flash, source 2: the real flashed status effect on the local player
        // (same data the vanilla FlashOverlay reads).
        var statusFlash = 0f;
        if (!ClientEffects.DebugActive && uid != null
            && _ent.HasComponent<FlashedComponent>(uid.Value)
            && _ent.TryGetComponent(uid.Value, out StatusEffectsComponent? status))
        {
            _flashSys ??= _ent.System<SharedFlashSystem>();
            _statusSys ??= _ent.System<StatusEffectsSystem>();

            if (_statusSys.TryGetTime(uid.Value, _flashSys.FlashedKey, out var time, status))
            {
                var lasts = (float)(time.Value.Item2 - time.Value.Item1).TotalSeconds;
                var done = (float)(_timing.CurTime - time.Value.Item1).TotalSeconds;
                if (lasts > 0f)
                    statusFlash = FlashEnvelope(done / lasts) * MathF.Min(1f, MathF.Max(0f, done) / 0.04f + 0.0001f);
            }
        }

        _flash = MathF.Max(manual, statusFlash);

        var i = ClientEffects.Intensity;
        var active = _pain + _oxy + _crit + _dead + _hit + _flash;
        if (active < 0.003f)
            return false;

        _shader.SetParameter("FxTime", t);
        _shader.SetParameter("Pain", Sat(_pain * i));
        _shader.SetParameter("Oxygen", Sat(_oxy * i));
        _shader.SetParameter("Crit", Sat(_crit * i));
        _shader.SetParameter("Dead", Sat(_dead * i));
        _shader.SetParameter("Pulse", _pulse);
        _shader.SetParameter("Breath", _breath);
        _shader.SetParameter("Hit", Sat(_hit * i));
        _shader.SetParameter("Flash", Sat(_flash)); // flash is never weakened: it is gameplay
        return true;
    }

    private static float MathHelperLerp(float a, float b, float t) => a + (b - a) * t;

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        var h = args.WorldHandle;
        h.UseShader(_shader);
        h.DrawRect(args.WorldBounds, Color.White);
        h.UseShader(null);
    }
}