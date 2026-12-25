// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;

namespace Content.Shared._OSOU.Negotiator;

// События способностей (action bar) экипировки ОСОУ.
// Рейзятся на носителе (performer), поэтому обработчики подписаны на OsouMemberComponent
// и ищут соответствующий предмет в слоте.

public sealed partial class OsouCloakActionEvent : InstantActionEvent;
public sealed partial class OsouTeleportShuttleActionEvent : InstantActionEvent;
public sealed partial class OsouTeleportFarActionEvent : InstantActionEvent;
public sealed partial class OsouFlashlightActionEvent : InstantActionEvent;
public sealed partial class OsouFlashActionEvent : InstantActionEvent;
public sealed partial class OsouSuitStatusActionEvent : InstantActionEvent;

public sealed partial class OsouJetpackActionEvent : InstantActionEvent;
public sealed partial class OsouWallGripActionEvent : InstantActionEvent;
public sealed partial class OsouAutoMagnetActionEvent : InstantActionEvent;

public sealed partial class OsouVisionCycleActionEvent : InstantActionEvent;

public sealed partial class OsouReadLogActionEvent : InstantActionEvent;
public sealed partial class OsouToggleRecordingActionEvent : InstantActionEvent;
public sealed partial class OsouToggleStressActionEvent : InstantActionEvent;
