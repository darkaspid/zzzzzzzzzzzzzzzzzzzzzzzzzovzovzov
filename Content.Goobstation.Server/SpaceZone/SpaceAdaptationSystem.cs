// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.SpaceZone;
using Content.Server.Medical;
using Content.Shared.Body.Components;
using Content.Shared.Gravity;
using Content.Shared.Medical;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Goobstation.Server.SpaceZone;

/// <summary>
/// Синдром космической адаптации: первые 15 мин невесомости — рвота, качка и иллюзия переворота.
/// Противорвотные снимают симптомы, но замедляют реакцию.
/// </summary>
public sealed partial class SpaceAdaptationSystem : EntitySystem
{
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private VomitSystem _vomit = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;

    private float _acc;

    public override void Initialize()
    {
        SubscribeLocalEvent<SpaceAdaptationComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnRefreshSpeed(Entity<SpaceAdaptationComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.OnAntiEmetic)
            args.ModifySpeed(0.85f); // "плывёт реакция"
    }

    public override void Update(float frameTime)
    {
        _acc += frameTime;
        if (_acc < 1f)
            return;
        var dt = _acc;
        _acc = 0f;

        var query = EntityQueryEnumerator<SpaceAdaptationComponent, SpaceStatusComponent, MobStateComponent>();
        while (query.MoveNext(out var uid, out var ad, out var status, out var mob))
        {
            var drugged = HasAntiEmetic(uid, ad);
            if (drugged != ad.OnAntiEmetic)
            {
                ad.OnAntiEmetic = drugged;
                _speed.RefreshMovementSpeedModifiers(uid);
            }

            if (!_gravity.IsWeightless(uid) || !_mobState.IsAlive(uid, mob))
            {
                SetWobble(uid, status, false);
                continue;
            }

            ad.WeightlessSeconds += dt;
            var sick = ad.WeightlessSeconds < ad.AdaptSeconds && !drugged;
            SetWobble(uid, status, sick);
            if (!sick)
                continue;

            if (ad.WeightlessSeconds >= ad.NextVomitAt)
            {
                ad.NextVomitAt = ad.WeightlessSeconds + _random.NextFloat(25f, 50f);
                _popup.PopupEntity("Вас жутко тошнит от невесомости!", uid, uid, PopupType.MediumCaution);
                _vomit.Vomit(uid);
            }

            if (ad.WeightlessSeconds >= ad.NextFlipAt)
            {
                ad.NextFlipAt = ad.WeightlessSeconds + _random.NextFloat(40f, 90f);
                status.FlipUntil = _timing.CurTime + TimeSpan.FromSeconds(3);
                Dirty(uid, status);
            }
        }
    }

    private void SetWobble(EntityUid uid, SpaceStatusComponent status, bool value)
    {
        if (status.Wobble == value)
            return;
        status.Wobble = value;
        Dirty(uid, status);
    }

    private bool HasAntiEmetic(EntityUid uid, SpaceAdaptationComponent ad)
    {
        if (!TryComp<BloodstreamComponent>(uid, out var bs)
            || !_solutions.ResolveSolution(uid, bs.BloodSolutionName, ref bs.BloodSolution, out var sol))
            return false;
        foreach (var reagent in sol.Contents)
        {
            if (ad.AntiEmetics.Contains(reagent.Reagent.Prototype))
                return true;
        }
        return false;
    }
}
