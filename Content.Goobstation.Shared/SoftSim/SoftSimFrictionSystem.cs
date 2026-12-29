// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Goobstation.Common.SoftSim;
using Content.Shared.Movement.Events;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Components;

namespace Content.Goobstation.Shared.SoftSim;

/// <summary>
/// Heavy things dig in and stop sooner, light things skid a bit further. Shared, so pulling stays predicted.
/// </summary>
public sealed partial class SoftSimFrictionSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;

    private bool _enabled;

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, SoftSimCVars.MassFriction, v => _enabled = v, true);
        SubscribeLocalEvent<SoftSimBodyComponent, TileFrictionEvent>(OnFriction);
    }

    private void OnFriction(Entity<SoftSimBodyComponent> ent, ref TileFrictionEvent args)
    {
        if (!_enabled || !TryComp<PhysicsComponent>(ent, out var body) || body.Mass <= 0f)
            return;

        args.Modifier *= Math.Clamp(MathF.Pow(body.Mass / 15f, 0.15f), 0.75f, 1.35f);
    }
}
