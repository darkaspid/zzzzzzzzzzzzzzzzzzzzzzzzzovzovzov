// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Shuttles.BUIStates;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared._Goobstation.StrategicLaunchers;

[Serializable, NetSerializable]
public enum KuvUiKey : byte
{
    Rubilnik,
    Shakhtar,
    Arsenal1,
    ArsenalVrreb,
    ArsenalStealth,
    ArsenalPro,
    BastionStandard,
    BastionPro,
    ManualPost,
}

[Serializable, NetSerializable]
public struct KuvLauncherEntry
{
    public NetEntity NetEntity;
    public string Name;
    public string AmmoName;
    public int AmmoCount;
    public int MaxSlots;
    public float CooldownRemaining;
    public bool Selected;
    public bool Powered;
    public string ClassName;
    public bool HasWaypointAmmo;

    public KuvLauncherEntry(NetEntity netEntity, string name, string ammoName, int ammoCount, int maxSlots,
        float cooldownRemaining, bool selected, bool powered, string className, bool hasWaypointAmmo)
    {
        NetEntity = netEntity;
        Name = name;
        AmmoName = ammoName;
        AmmoCount = ammoCount;
        MaxSlots = maxSlots;
        CooldownRemaining = cooldownRemaining;
        Selected = selected;
        Powered = powered;
        ClassName = className;
        HasWaypointAmmo = hasWaypointAmmo;
    }
}

[Serializable, NetSerializable]
public sealed class KuvConsoleState : BoundUserInterfaceState
{
    public string Title = "";
    public string ServerName = "";
    public string StatusText = "";
    public bool Connected;
    public bool Powered;
    public bool Overheated;
    public bool Blinded;
    public bool EmpDisabled;
    public bool RequiresCooling;
    public bool CoolingOk;
    public float Heat;
    public float MaxHeat;
    public float SpreadMultiplier = 1f;
    public float TraverseMultiplier = 1f;
    public float CooldownMultiplier = 1f;
    public KuvFireMode Mode;
    public int MaxGroups;
    public int MaxTargets;
    public bool SupportsWaypoints;
    public bool SupportsTwoKey;
    public bool AuthReady;
    public bool SupportsFocus;
    public bool SupportsBeacon;
    public bool SupportsPvo;
    public bool SupportsIndirect;
    public bool CanControlStrategic = true;
    public bool SupportsMirage;
    public bool MirageReady;
    public string WaypointsText = "";
    public string FeatureText = "";
    public float RadarRange;
    public NavInterfaceState? NavState;
    public KuvLauncherEntry[] Launchers = Array.Empty<KuvLauncherEntry>();
}

[Serializable, NetSerializable]
public sealed class KuvSelectLauncherMessage : BoundUserInterfaceMessage
{
    public NetEntity Launcher;
    public bool Selected;

    public KuvSelectLauncherMessage(NetEntity launcher, bool selected)
    {
        Launcher = launcher;
        Selected = selected;
    }
}

[Serializable, NetSerializable]
public sealed class KuvSelectAllMessage : BoundUserInterfaceMessage
{
    public bool Selected;

    public KuvSelectAllMessage(bool selected)
    {
        Selected = selected;
    }
}

[Serializable, NetSerializable]
public sealed class KuvSetModeMessage : BoundUserInterfaceMessage
{
    public KuvFireMode Mode;

    public KuvSetModeMessage(KuvFireMode mode)
    {
        Mode = mode;
    }
}

[Serializable, NetSerializable]
public sealed class KuvFireMessage : BoundUserInterfaceMessage
{
    public NetCoordinates Coordinates;
    public bool CursorOnly;

    public KuvFireMessage(NetCoordinates coordinates, bool cursorOnly)
    {
        Coordinates = coordinates;
        CursorOnly = cursorOnly;
    }
}

[Serializable, NetSerializable]
public sealed class KuvCursorMessage : BoundUserInterfaceMessage
{
    public NetCoordinates Coordinates;

    public KuvCursorMessage(NetCoordinates coordinates)
    {
        Coordinates = coordinates;
    }
}

[Serializable, NetSerializable]
public sealed class KuvWaypointMessage : BoundUserInterfaceMessage
{
    public KuvWaypointAction Action;
    public NetCoordinates? Coordinates;

    public KuvWaypointMessage(KuvWaypointAction action, NetCoordinates? coordinates)
    {
        Action = action;
        Coordinates = coordinates;
    }
}

[Serializable, NetSerializable]
public sealed class KuvAuthMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class KuvRefreshMessage : BoundUserInterfaceMessage
{
}

[Serializable, NetSerializable]
public sealed class KuvMirageMessage : BoundUserInterfaceMessage
{
}
