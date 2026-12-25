using Content.Server.GameTicking;
using Content.Shared._DeathScreen;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;

namespace Content.Server._DeathScreen;

public sealed partial class DeathScreenSystem : EntitySystem
{
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<DeathScreenReturnToLobbyRequest>(OnReturnToLobby);
    }

    private void OnReturnToLobby(DeathScreenReturnToLobbyRequest msg, EntitySessionEventArgs args)
    {
        // Клиенту не верим: в лобби пускаем только мёртвых и призраков.
        if (args.SenderSession.AttachedEntity is not { } body)
            return;

        if (!_mobState.IsDead(body) && !HasComp<GhostComponent>(body))
            return;

        _ticker.Respawn(args.SenderSession);
    }
}
