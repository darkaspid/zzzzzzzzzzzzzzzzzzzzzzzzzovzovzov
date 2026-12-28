// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Configuration;

namespace Content.Shared._Goobstation.RoundEndReport;

[CVarDefs]
public sealed class RoundEndReportCVars
{
    /// <summary>Collect and send the extended round-end report.</summary>
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("goob.round_end_report.enabled", true, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>Reveal killers, weapons and victim lists.</summary>
    public static readonly CVarDef<bool> ShowKillers =
        CVarDef.Create("goob.round_end_report.show_killers", true, CVar.SERVERONLY | CVar.ARCHIVE);
}
