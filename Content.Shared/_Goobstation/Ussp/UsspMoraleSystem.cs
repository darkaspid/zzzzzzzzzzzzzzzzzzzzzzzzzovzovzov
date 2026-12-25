using Content.Shared.Movement.Systems;

namespace Content.Shared._Goobstation.Ussp;

/// <summary>Общая часть (клиент и сервер), чтобы ускорение предсказывалось без рывков.</summary>
public sealed partial class UsspMoraleSystem : EntitySystem
{
    [Dependency] MovementSpeedModifierSystem _speed = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<UsspMoraleComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<UsspMoraleComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<UsspMoraleComponent, RefreshMovementSpeedModifiersEvent>(OnRefresh);
    }

    private void OnStartup(Entity<UsspMoraleComponent> ent, ref ComponentStartup args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnShutdown(Entity<UsspMoraleComponent> ent, ref ComponentShutdown args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRefresh(Entity<UsspMoraleComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        // во время удаления компонента бонус уже не применяется
        if (ent.Comp.LifeStage <= ComponentLifeStage.Running)
            args.ModifySpeed(UsspMoraleComponent.SpeedModifier);
    }
}
