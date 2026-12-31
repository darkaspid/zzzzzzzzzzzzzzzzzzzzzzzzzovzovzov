using Content.Shared._Rim.Medical;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;

namespace Content.Client._Rim.Medical;

public sealed partial class RimClientSystem : EntitySystem
{
    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IPlayerManager _player = default!;

    private float _muffle = 1f;
    private RimHealthWindow? _window;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<RimHealthStateEvent>(OnState);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _window?.Close();
        Muffle(1f);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var target = 1f;
        if (_player.LocalEntity is { } uid && TryComp<RimBodyComponent>(uid, out var body))
        {
            var earFactor = Math.Clamp(0.08f + body.Hearing * 0.92f, 0.08f, 1f);
            var c = Math.Clamp(body.Consciousness, 0f, 1f);
            var consciousFactor = c >= 0.65f ? 1f : Math.Clamp(0.16f + (c / 0.65f) * 0.84f, 0.16f, 1f);

            if (TryComp<MobStateComponent>(uid, out var ms))
            {
                if (ms.CurrentState == MobState.Critical)
                    consciousFactor = MathF.Min(consciousFactor, body.DownedByPain ? 0.40f : 0.18f);
                else if (ms.CurrentState == MobState.Dead)
                    consciousFactor = 0.16f;
            }

            if (body.Arrest)
                consciousFactor = MathF.Min(consciousFactor, 0.14f);

            // Всплеск адреналина временно возвращает остроту восприятия
            if (body.Adrenaline > 0.35f && consciousFactor > 0.20f)
                consciousFactor = Math.Clamp(consciousFactor + body.Adrenaline * 0.20f, 0.14f, 1f);

            target = earFactor * consciousFactor;
        }

        var dt = Math.Clamp(frameTime, 0.001f, 0.1f);
        var rate = target < _muffle ? 4.5f : 2.2f;
        var next = _muffle + (target - _muffle) * (1f - MathF.Exp(-rate * dt));

        if (MathF.Abs(next - _muffle) > 0.004f || (MathF.Abs(target - 1f) < 0.001f && MathF.Abs(_muffle - 1f) > 0.001f))
            Muffle(MathF.Abs(next - target) < 0.004f ? target : next);
    }

    private void Muffle(float factor)
    {
        _muffle = factor;
        _audioManager.SetMasterGain(_config.GetCVar(CVars.AudioMasterVolume) * factor);
    }

    private void OnState(RimHealthStateEvent msg)
    {
        if (_window == null)
        {
            if (!msg.Open)
                return;

            var window = new RimHealthWindow();
            window.OnPriority += (patient, id) => RaiseNetworkEvent(new RimPriorityEvent { Patient = patient, Injury = id });
            window.OnPlan += (patient, id, procedure) =>
                RaiseNetworkEvent(new RimPlanEvent { Patient = patient, Injury = id, Procedure = procedure });
            window.OnTourniquetOff += (patient, region) =>
                RaiseNetworkEvent(new RimTourniquetOffEvent { Patient = patient, Region = region });
            window.OnClose += () =>
            {
                RaiseNetworkEvent(new RimCloseEvent { Patient = window.Patient });
                _window = null;
            };
            _window = window;
            window.OpenCentered();
        }

        _window.Update(msg);
    }
}