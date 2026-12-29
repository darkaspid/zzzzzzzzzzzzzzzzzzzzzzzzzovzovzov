// SPDX-FileCopyrightText: 2026 SoftSim contributors
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Goobstation.Common.SoftSim.Core;
using Content.Goobstation.Shared.SoftSim;
using Robust.Client.GameObjects;
using Robust.Shared.Containers;

namespace Content.Goobstation.Client.SoftSim;

/// <summary>Posts where the wire ends or turns, and a miniature of whatever is rigged to it.</summary>
public sealed partial class SoftSimTripwireVisualSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private float _timer;

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        _timer -= frameTime;
        if (_timer > 0f)
            return;

        _timer = 0.2f;

        var query = EntityQueryEnumerator<SoftSimTripwireComponent, SpriteComponent>();
        while (query.MoveNext(out var uid, out _, out var sprite))
        {
            Entity<SpriteComponent?> ent = (uid, sprite);
            _sprite.LayerSetVisible(ent, "post", CableNetwork.NeedsPost(Mask(sprite)));

            if (!_container.TryGetContainer(uid, SoftSimTripwireComponent.ContainerId, out var slot)
                || slot.ContainedEntities.Count == 0
                || !TryComp<SpriteComponent>(slot.ContainedEntities[0], out var device)
                || !TryCopy(ent, device))
            {
                _sprite.LayerSetVisible(ent, "device", false);
            }
        }
    }

    private static int Mask(SpriteComponent sprite)
    {
        foreach (var layer in sprite.AllLayers)
        {
            if (layer.RsiState.Name is { } name && name.StartsWith("tripcable_", StringComparison.Ordinal))
                return int.TryParse(name.Substring("tripcable_".Length), out var mask) ? mask : 0;
        }

        return 0;
    }

    private bool TryCopy(Entity<SpriteComponent?> wire, SpriteComponent device)
    {
        foreach (var layer in device.AllLayers)
        {
            if (!layer.Visible || layer.ActualRsi is not { } rsi || layer.RsiState.Name == null)
                continue;

            _sprite.LayerSetRsi(wire, "device", rsi, layer.RsiState);
            _sprite.LayerSetScale(wire, "device", new Vector2(0.5f, 0.5f));
            _sprite.LayerSetVisible(wire, "device", true);
            return true;
        }

        return false;
    }
}
