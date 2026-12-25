using Robust.Shared.Serialization;

namespace Content.Shared._DeathScreen;

/// <summary>
/// Клиент просит вернуть его в лобби с экрана смерти.
/// </summary>
[Serializable, NetSerializable]
public sealed class DeathScreenReturnToLobbyRequest : EntityEventArgs;
