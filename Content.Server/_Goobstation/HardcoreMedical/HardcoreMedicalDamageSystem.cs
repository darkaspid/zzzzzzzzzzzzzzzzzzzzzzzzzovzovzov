using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;

namespace Content.Server._Goobstation.HardcoreMedical;

/// <summary>
/// The event bus allows only ONE subscription per (component, event) pair, so all three
/// medical systems can't subscribe to DamageableComponent+DamageChangedEvent themselves.
/// This listener subscribes once and fans the event out to them.
/// </summary>
public sealed partial class HardcoreMedicalDamageSystem : EntitySystem
{
    [Dependency] PneumothoraxSystem _pneumo = default!;
    [Dependency] FractureSystem _frac = default!;
    [Dependency] SepsisSystem _sepsis = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<DamageableComponent, DamageChangedEvent>(OnDamage);
    }

    private void OnDamage(EntityUid uid, DamageableComponent comp, DamageChangedEvent args)
    {
        _pneumo.OnDamageDealt(uid, args);
        _frac.OnDamageDealt(uid, args);
        _sepsis.OnDamageDealt(uid, args);
    }
}
