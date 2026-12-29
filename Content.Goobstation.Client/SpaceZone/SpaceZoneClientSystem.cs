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
/// Клиентская часть: тишина в вакууме/при баротравме и оверлей тумана.
/// </summary>
public sealed partial class SpaceZoneClientSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IAudioManager _audio = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    private bool _muted;

    public override void Initialize()
    {
        SubscribeLocalEvent<SpaceStatusComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<SpaceStatusComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    private void OnAttached(Entity<SpaceStatusComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        if (!_overlay.HasOverlay<SpaceZoneOverlay>())
            _overlay.AddOverlay(new SpaceZoneOverlay());
    }

    private void OnDetached(Entity<SpaceStatusComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        _overlay.RemoveOverlay<SpaceZoneOverlay>();
        SetMuted(false);
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_player.LocalEntity is not { } uid || !TryComp<SpaceStatusComponent>(uid, out var s))
            return;

        // тишина: вакуум или баротравма
        SetMuted(s.Silenced || _timing.CurTime < s.DeafUntil);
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
