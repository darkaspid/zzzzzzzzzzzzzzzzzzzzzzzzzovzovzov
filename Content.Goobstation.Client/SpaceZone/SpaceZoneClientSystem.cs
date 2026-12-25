// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Robust.Client.Audio;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared;

namespace Content.Goobstation.Client.SpaceZone;

/// <summary>
/// Клиентская часть: камера, привязанная к углу тела (качка СКА, иллюзия переворота),
/// абсолютная тишина в вакууме/при баротравме, оверлей тумана и перегрузки.
/// </summary>
public sealed partial class SpaceZoneClientSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IAudioManager _audio = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedEyeSystem _eye = default!;

    /// <summary>
    /// Знак поворота камеры относительно угла тела.
    /// Если камера вращается в сторону, противоположную вращению тела — поменять на -1.
    /// </summary>
    private const float CameraSign = 1f;

    private float _localAngle;
    private bool _muted;
    private float _wobbleTime;

    public override void Initialize()
    {
        SubscribeLocalEvent<SpaceStatusComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<SpaceStatusComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    private void OnAttached(Entity<SpaceStatusComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        if (!_overlay.HasOverlay<SpaceZoneOverlay>())
            _overlay.AddOverlay(new SpaceZoneOverlay());
        _localAngle = ent.Comp.Angle;
    }

    private void OnDetached(Entity<SpaceStatusComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        _overlay.RemoveOverlay<SpaceZoneOverlay>();
        SetMuted(false);
        _eye.SetRotation(ent, Angle.Zero);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_player.LocalEntity is not { } uid || !TryComp<SpaceStatusComponent>(uid, out var s))
            return;

        // тишина: вакуум или баротравма
        SetMuted(s.Silenced || _timing.CurTime < s.DeafUntil);

        // локальная экстраполяция угла между сетевыми обновлениями
        _localAngle += s.Omega * frameTime;
        var diff = (float) Angle.ShortestDistance(_localAngle, s.Angle).Theta;
        _localAngle += diff * Math.Min(1f, 10f * frameTime);

        var rot = _localAngle;

        // СКА: качка и иллюзия переворота
        _wobbleTime += frameTime;
        if (s.Wobble)
            rot += 0.25f * MathF.Sin(_wobbleTime * 1.3f);
        if (_timing.CurTime < s.FlipUntil)
            rot += MathF.PI;

        if (rot == 0f && s.Angle == 0f && !s.Wobble)
            return;

        _eye.SetRotation(uid, new Angle(CameraSign * rot));
    }

    private void SetMuted(bool muted)
    {
        if (muted == _muted)
            return;
        _muted = muted;
        // CVars.AudioMasterVolume — громкость из настроек игрока
        _audio.SetMasterGain(muted ? 0f : _cfg.GetCVar(CVars.AudioMasterVolume));
    }
}
