// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Goobstation.Common.CCVar;

public sealed partial class GoobCVars
{
    /// <summary>Ragdoll physics for stunned, critical and dead humanoids.</summary>
    public static readonly CVarDef<bool> RagdollEnabled =
        CVarDef.Create("goob.ragdoll.enabled", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Floor dust and soft contact shadow.</summary>
    public static readonly CVarDef<bool> RagdollEffects =
        CVarDef.Create("goob.ragdoll.effects", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Most ragdolls simulated at once. The rest use the normal lying sprite.</summary>
    public static readonly CVarDef<int> RagdollLimit =
        CVarDef.Create("goob.ragdoll.limit", 40, CVar.CLIENTONLY | CVar.ARCHIVE);
}
