using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared._CrewLog;

[Serializable, NetSerializable]
public enum CrewLogUiKey { Key }

[Serializable, NetSerializable]
public sealed class CrewLogScannerState : BoundUserInterfaceState
{
    public string Name;
    public List<string> Lines;
    public CrewLogScannerState(string name, List<string> lines) { Name = name; Lines = lines; }
}

/// <summary>Серверный журнал действий моба. Не синхронизируется с клиентами.</summary>
[RegisterComponent]
public sealed partial class ActionLogComponent : Component
{
    public const int MaxEntries = 3000;
    public List<string> Entries = new();
}

/// <summary>Админский сканер журнала экипажа.</summary>
[RegisterComponent]
public sealed partial class CrewLogScannerComponent : Component { }
