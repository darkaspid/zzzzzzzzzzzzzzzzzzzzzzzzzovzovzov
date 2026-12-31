using System;
using System.Numerics;
using Content.Shared._Rim.Medical;
using Content.Shared.Damage.Components;
using Content.Shared.Flash;
using Content.Shared.Flash.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.StatusEffect;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Effects;

public sealed partial class VitalsOverlay : Overlay
{
    [Dependency] private readonly IEntityManager _ent = default!;
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly ShaderInstance _shader;
    private MobThresholdSystem? _thresholds;
    private SharedFlashSystem? _flashSys;
    private StatusEffectsSystem? _statusSys;

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    // Плавно интерполируемые параметры состояния тела
    private float _pain, _hypoxia, _crit, _dead, _hit;
    private float _consciousness = 1f;
    private float _eyelidClose, _sightLoss, _arrest;
    private float _adrenaline, _collapseSnap, _surgeFlash, _sway;
    private float _heartPhase;
    private float _lastTotal = -1f;
    private int _lastCollapseCount;
    private int _lastSurgeCount;
    private bool _wasCrit;
    private EntityUid? _lastEnt;
    private TimeSpan _lastUpdate;

    // Flashbang
    private float _flashT = 999f, _flashDur = 1f;
    private float _pulse, _breath, _flash;

    public VitalsOverlay()
    {
        IoCManager.InjectDependencies(this);

        if (_proto.TryIndex<ShaderPrototype>("RimVitalsCinematic", out var cinematicProto))
            _shader = cinematicProto.InstanceUnique();
        else
            _shader = _proto.Index<ShaderPrototype>("VitalsEffect").InstanceUnique();

        ZIndex = 200;
        ClientEffects.FlashRequested += OnFlash;
    }

    public void Detach() => ClientEffects.FlashRequested -= OnFlash;

    private void OnFlash(float seconds)
    {
        _flashDur = seconds <= 0f ? 4f : MathF.Max(0.25f, seconds);
        _flashT = 0f;
    }

    private static float Smooth(float cur, float target, float rate, float dt)
        => cur + (target - cur) * (1f - MathF.Exp(-rate * dt));

    private static float Sat(float v) => Math.Clamp(v, 0f, 1f);

    private static float FlashEnvelope(float p)
    {
        if (p >= 1f)
            return 0f;
        var k = Sat((p - 0.30f) / 0.70f);
        return p < 0.30f ? 1f : 1f - k * k * (3f - 2f * k);
    }

    /// <summary>Двухтактный сердечный ритм lub-dub (phase 0..1).</summary>
    private static float Heartbeat(float phase)
    {
        var a = (phase - 0.00f) * 13f;
        var b = (phase - 0.21f) * 15f;
        return MathF.Min(1f, MathF.Exp(-a * a) + 0.62f * MathF.Exp(-b * b));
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
        var dt = _lastUpdate == TimeSpan.Zero ? 0.016f : (float) (now - _lastUpdate).TotalSeconds;
        _lastUpdate = now;
        dt = Math.Clamp(dt, 0.0001f, 0.1f);
        var t = (float) (now.TotalSeconds % 3600.0);

        float painT = 0f, hypoxiaT = 0f, critT = 0f, deadT = 0f;
        float consT = 1f, sightLossT = 0f, arrestT = 0f, adrT = 0f;
        float bpm = 70f;
        var downedByPain = false;

        if (ClientEffects.DebugActive)
        {
            painT = ClientEffects.DbgPain;
            hypoxiaT = ClientEffects.DbgOxygen;
            critT = ClientEffects.DbgCrit;
            deadT = ClientEffects.DbgDead;
            consT = deadT > 0.5f ? 0f : (critT > 0.5f ? 0.18f : 1f - painT * 0.45f);
            bpm = 65f + painT * 75f;
        }
        else if (uid != null)
        {
            var hasRim = _ent.TryGetComponent(uid.Value, out RimBodyComponent? rim);
            var hasMs = _ent.TryGetComponent(uid.Value, out MobStateComponent? ms);

            if (_lastEnt != uid)
            {
                _lastEnt = uid;
                _lastTotal = -1f;
                _pain = _hypoxia = _crit = _dead = _hit = 0f;
                _consciousness = hasRim ? rim!.Consciousness : 1f;
                _eyelidClose = _sightLoss = _arrest = _adrenaline = 0f;
                _collapseSnap = _surgeFlash = _sway = 0f;
                _lastCollapseCount = hasRim ? rim!.CollapseCount : 0;
                _lastSurgeCount = hasRim ? rim!.SurgeCount : 0;
                _wasCrit = hasMs && ms!.CurrentState == MobState.Critical;
            }

            if (hasMs)
            {
                critT = ms!.CurrentState == MobState.Critical ? 1f : 0f;
                deadT = ms.CurrentState == MobState.Dead ? 1f : 0f;
            }

            if (hasRim)
            {
                painT = Sat(rim!.Pain);
                consT = Sat(rim.Consciousness);
                sightLossT = Sat(1f - rim.Sight);
                arrestT = rim.Arrest ? 1f : 0f;
                adrT = Sat(rim.Adrenaline);
                downedByPain = rim.DownedByPain;

                var bloodLoss = Sat((0.92f - rim.Blood) / 0.55f);
                var spo2Loss = Sat((0.94f - rim.SpO2) / 0.42f);
                hypoxiaT = Sat(MathF.Max(bloodLoss, spo2Loss));
                bpm = rim.Arrest ? 0f : Math.Clamp(rim.HeartRate, 32f, 185f);

                // Резкий «хлопок» век и головокружение в момент падения
                if (rim.CollapseCount > _lastCollapseCount)
                {
                    _lastCollapseCount = rim.CollapseCount;
                    _collapseSnap = 1f;
                    _eyelidClose = MathF.Max(_eyelidClose, 0.78f);
                }

                // Вспышка ясности при выбросе адреналина или «Волевом рывке»
                if (rim.SurgeCount > _lastSurgeCount)
                {
                    _lastSurgeCount = rim.SurgeCount;
                    _surgeFlash = 1f;
                    _eyelidClose *= 0.2f;
                }
            }

            if (_ent.TryGetComponent(uid.Value, out DamageableComponent? dmg))
            {
                var total = dmg.TotalDamage.Float();

                if (!hasRim)
                {
                    _thresholds ??= _ent.System<MobThresholdSystem>();
                    var critLimit = 100f;
                    if (_thresholds.TryGetThresholdForState(uid.Value, MobState.Critical, out var th) && th != null)
                        critLimit = MathF.Max(1f, th.Value.Float());

                    var asp = 0f;
                    if (dmg.Damage.DamageDict.TryGetValue("Asphyxiation", out var a))
                        asp = a.Float();

                    painT = Sat(MathF.Max(0f, total - asp) / critLimit);
                    hypoxiaT = Sat(asp / (critLimit * 0.6f));
                    consT = deadT > 0.5f ? 0f : (critT > 0.5f ? 0.2f : Sat(1f - painT * 0.55f));
                    bpm = MathHelperLerp(64f + painT * 72f + hypoxiaT * 30f, 40f, critT);

                    if (critT > 0.5f && !_wasCrit)
                    {
                        _collapseSnap = 1f;
                        _eyelidClose = MathF.Max(_eyelidClose, 0.72f);
                    }
                }

                if (_lastTotal >= 0f && total > _lastTotal + 0.5f)
                    _hit = MathF.Min(1f, _hit + (total - _lastTotal) / 28f + 0.22f);
                _lastTotal = total;
            }

            _wasCrit = critT > 0.5f;
        }

        // ---- Сглаживание и физиологическая анимация ------------------------
        _pain = Smooth(_pain, painT, 3.8f, dt);
        _hypoxia = Smooth(_hypoxia, hypoxiaT, 2.0f, dt);
        _crit = Smooth(_crit, critT, 2.4f, dt);
        _dead = Smooth(_dead, deadT, 1.1f, dt);
        _consciousness = Smooth(_consciousness, consT, 2.6f, dt);
        _sightLoss = Smooth(_sightLoss, sightLossT, 3.0f, dt);
        _arrest = Smooth(_arrest, arrestT, 2.5f, dt);
        _adrenaline = Smooth(_adrenaline, adrT, 2.5f, dt);

        _hit = MathF.Max(0f, _hit - dt * 2.6f);
        _collapseSnap = MathF.Max(0f, _collapseSnap - dt * 0.85f);
        _surgeFlash = MathF.Max(0f, _surgeFlash - dt * 1.15f);

        // Тяжёлые веки: слегка прищуриваются при сильной боли/слабости, почти закрываются и судорожно моргают в крите
        var lidTarget = 0f;
        if (_dead > 0.5f)
        {
            lidTarget = 0.42f;
        }
        else if (_crit > 0.2f || _consciousness < 0.55f)
        {
            var consDrop = Sat((0.58f - _consciousness) / 0.52f);
            // Периодическая попытка приоткрыть глаза в крите (живой ритм борьбы за сознание)
            var flutter = MathF.Pow(0.5f + 0.5f * MathF.Sin(t * 1.35f + MathF.Sin(t * 0.55f) * 2.0f), 3.0f);
            var baseLid = downedByPain
                ? 0.34f + _pain * 0.22f - flutter * 0.14f
                : 0.46f + consDrop * 0.42f - flutter * (0.24f * (1f - _arrest));
            lidTarget = Sat(baseLid * MathF.Max(_crit, consDrop));
        }

        lidTarget = Sat(lidTarget + _collapseSnap * 0.55f - _surgeFlash * 0.75f);
        _eyelidClose = Smooth(_eyelidClose, lidTarget, lidTarget > _eyelidClose ? 5.5f : 2.1f, dt);

        var swayTarget = Sat(_crit * 0.85f + (1f - _consciousness) * 0.65f + _hypoxia * 0.35f) * (1f - _dead) * (1f - _surgeFlash * 0.7f);
        _sway = Smooth(_sway, swayTarget, 2.2f, dt);

        // Сердцебиение
        var effectiveBpm = bpm * (1f - _dead) * (1f - _arrest);
        if (effectiveBpm > 5f)
        {
            _heartPhase = (_heartPhase + effectiveBpm / 60f * dt) % 1f;
            _pulse = Heartbeat(_heartPhase);
        }
        else
        {
            _pulse = Smooth(_pulse, 0f, 4f, dt);
        }

        _breath = 0.5f + 0.5f * MathF.Sin(t * (1.3f + _hypoxia * 1.9f + _pain * 0.8f));

        // Flashbang (ручной и игровой)
        _flashT += dt;
        var manual = FlashEnvelope(_flashT / _flashDur) * MathF.Min(1f, _flashT / 0.04f);
        var statusFlash = 0f;
        if (!ClientEffects.DebugActive && uid != null
            && _ent.HasComponent<FlashedComponent>(uid.Value)
            && _ent.TryGetComponent(uid.Value, out StatusEffectsComponent? status))
        {
            _flashSys ??= _ent.System<SharedFlashSystem>();
            _statusSys ??= _ent.System<StatusEffectsSystem>();

            if (_statusSys.TryGetTime(uid.Value, _flashSys.FlashedKey, out var time, status))
            {
                var lasts = (float) (time.Value.Item2 - time.Value.Item1).TotalSeconds;
                var done = (float) (_timing.CurTime - time.Value.Item1).TotalSeconds;
                if (lasts > 0f)
                    statusFlash = FlashEnvelope(done / lasts) * MathF.Min(1f, MathF.Max(0f, done) / 0.04f + 0.0001f);
            }
        }

        _flash = MathF.Max(manual, statusFlash);

        var i = ClientEffects.Intensity;
        var active = _pain + _hypoxia + _crit + _dead + _hit + _flash + _eyelidClose + _sightLoss + _collapseSnap + _surgeFlash + _adrenaline * 0.25f;
        if (active < 0.003f)
            return false;

        _shader.SetParameter("FxTime", t);
        _shader.SetParameter("VitalsA", new Vector4(Sat(_pain * i), Sat(_hypoxia * i), Sat(_crit * i), Sat(_dead * i)));
        _shader.SetParameter("VitalsB", new Vector4(Sat(_consciousness), Sat(_eyelidClose * i), Sat(_sightLoss), Sat(_arrest * i)));
        _shader.SetParameter("PulseFx", new Vector4(_pulse, _breath, Sat(_hit * i), Sat(_collapseSnap * i)));
        _shader.SetParameter("SurgeFx", new Vector4(Sat(_adrenaline * i), Sat(_surgeFlash * i), Sat(_flash), Sat(_sway * i)));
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