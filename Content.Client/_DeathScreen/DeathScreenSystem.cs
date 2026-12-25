using Content.Shared._DeathScreen;
using Content.Shared.Ghost;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Client.Console;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._DeathScreen;

public sealed partial class DeathScreenSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private IClientConsoleHost _console = default!;
    [Dependency] private IResourceCache _cache = default!;
    [Dependency] private IAudioManager _audio = default!;

    private const int MessageCount = 5;

    private DeathScreenControl? _screen;
    private EntityUid? _tracked;
    private bool _wasAlive;
    private float _savedMasterGain;
    private bool _audioMuted;
    private float _openDelay;

    private const float OpenDelaySeconds = 0.09f;

    public override void Shutdown()
    {
        base.Shutdown();
        Close();
    }

    public override void FrameUpdate(float frameTime)
    {
        var local = _player.LocalEntity;
        MobState? state = TryComp<MobStateComponent>(local, out var mob) ? mob.CurrentState : null;

        if (_openDelay > 0f)
        {
            _openDelay -= frameTime;
            if (_openDelay <= 0f)
                Open();
        }

        if (local != _tracked)
        {
            // Гиб: тело уничтожено, а игрок уже стал призраком.
            var gibbed = _wasAlive
                         && _tracked is { } old
                         && Deleted(old)
                         && HasComp<GhostComponent>(local);

            if (gibbed)
                ScheduleOpen();
            else if (!HasComp<GhostComponent>(local))
                Close(); // лобби, отключение или новое тело
        }
        else if (state == MobState.Dead && _wasAlive)
        {
            ScheduleOpen();
        }
        else if (state != null && state != MobState.Dead)
        {
            Close(); // реанимировали
        }

        _tracked = local;
        _wasAlive = state != null && state != MobState.Dead;
    }

    private void ScheduleOpen()
    {
        if (_screen != null)
            return;
        _openDelay = OpenDelaySeconds;
    }

    private void Open()
    {
        if (_screen != null)
            return;

        if (!_audioMuted)
        {
            _savedMasterGain = _audio.BaseGain;
            _audio.SetMasterGain(0f);
            _audioMuted = true;
        }

        var message = Loc.GetString($"death-screen-message-{Random.Shared.Next(1, MessageCount + 1)}");
        _screen = new DeathScreenControl(_cache, message);

        _screen.GhostPressed += () =>
        {
            if (!HasComp<GhostComponent>(_player.LocalEntity))
                _console.ExecuteCommand("ghost");
            Close();
        };
        _screen.LobbyPressed += () =>
        {
            RaiseNetworkEvent(new DeathScreenReturnToLobbyRequest());
            Close();
        };
        _screen.QuitPressed += () => _console.ExecuteCommand("quit");

        _ui.PopupRoot.AddChild(_screen);
        LayoutContainer.SetAnchorPreset(_screen, LayoutContainer.LayoutPreset.Wide);
    }

    private void Close()
    {
        _openDelay = 0f;
        _screen?.Orphan();
        _screen = null;

        if (_audioMuted)
        {
            _audio.SetMasterGain(_savedMasterGain);
            _audioMuted = false;
        }
    }
}
