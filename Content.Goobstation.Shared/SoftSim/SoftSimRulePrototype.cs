// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using Content.Goobstation.Common.SoftSim.Core;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Shared.SoftSim;

/// <summary>
/// Picks soft-simulated entities by prototype ID, so no upstream YAML has to be edited.
/// </summary>
[Prototype]
public sealed partial class SoftSimRulePrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public SoftSimKind Kind;

    [DataField]
    public HashSet<string> Ids = new();

    [DataField]
    public List<string> Prefixes = new();

    /// <summary>Substrings that veto a prefix match.</summary>
    [DataField]
    public List<string> Exclude = new();

    public bool Matches(string id)
    {
        if (Ids.Contains(id))
            return true;

        foreach (var excluded in Exclude)
        {
            if (id.Contains(excluded, StringComparison.Ordinal))
                return false;
        }

        foreach (var prefix in Prefixes)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    public static SoftSimKind? Find(IPrototypeManager prototypes, string? id)
    {
        if (id == null)
            return null;

        foreach (var rule in prototypes.EnumeratePrototypes<SoftSimRulePrototype>())
        {
            if (rule.Matches(id))
                return rule.Kind;
        }

        return null;
    }
}
