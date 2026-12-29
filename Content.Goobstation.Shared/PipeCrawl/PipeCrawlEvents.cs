// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Goobstation.Shared.PipeCrawl;

[Serializable, NetSerializable]
public sealed partial class PipeBreachDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class PipeSealDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class PipeEnterDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class PipePullOutDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum PipeCrawlVisuals : byte
{
    Breached,
}
