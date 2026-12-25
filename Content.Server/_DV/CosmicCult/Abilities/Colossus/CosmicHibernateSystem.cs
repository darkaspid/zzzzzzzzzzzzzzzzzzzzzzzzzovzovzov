using Content.Server.Popups;
using Content.Shared._DV.CosmicCult;
using Content.Shared._DV.CosmicCult.Components;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Timing;

namespace Content.Server._DV.CosmicCult.Abilities;

public sealed partial class CosmicHibernateSystem : EntitySystem
{
    [Dependency] PopupSystem _popup = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CosmicColossusComponent, EventCosmicColossusHibernate>(OnColossusHibernate);
    }

    private void OnColossusHibernate(Entity<CosmicColossusComponent> ent, ref EventCosmicColossusHibernate args)
    {
        if (ent.Comp.Attacking || ent.Comp.Hibernating || !_transform.AnchorEntity(ent))
            return;
        args.Handled = true;
        var comp = ent.Comp;

        comp.Hibernating = true;
        comp.HibernationTimer = comp.HibernationWait + _timing.CurTime;
        _appearance.SetData(ent, ColossusVisuals.Status, ColossusStatus.Action);
        _appearance.SetData(ent, ColossusVisuals.Hibernation, ColossusAction.Running);
        _stun.TryUpdateStunDuration(ent, comp.HibernationWait);
        _popup.PopupCoordinates(
            Loc.GetString("ghost-role-colossus-hibernate"),
            Transform(ent).Coordinates,
            PopupType.LargeCaution);
    }
}
