using Content.Shared._Shitmed.Medical.Surgery.Consciousness.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared.Alert;
using Content.Shared.Body.Systems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;

public sealed partial class TraumaSystem : EntitySystem
{
    public static readonly ProtoId<TraumaTypePrototype> BoneDamage = "BoneDamage";
    public static readonly ProtoId<TraumaTypePrototype> OrganDamage = "OrganDamage";
    public static readonly ProtoId<TraumaTypePrototype> NerveDamage = "NerveDamage";
    public static readonly ProtoId<TraumaTypePrototype> Dismemberment = "Dismemberment";
    public static readonly ProtoId<TraumaTypePrototype> VeinsDamage = "VeinsDamage";
    public static readonly ProtoId<TraumaTypePrototype> Braindeath = "Braindeath";

    [Dependency] IPrototypeManager _prototype = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] IGameTiming _timing = default!;
    [Dependency] INetManager _net = default!;
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] SharedStunSystem _stun = default!;
    [Dependency] MovementModStatusSystem _movementMod = default!;
    [Dependency] InventorySystem _inventory = default!;
    [Dependency] SharedContainerSystem _container = default!;
    [Dependency] WoundSystem _wound = default!;
    [Dependency] PainSystem _pain = default!;
    [Dependency] ConsciousnessSystem _consciousness = default!;
    [Dependency] MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] StandingStateSystem _standing = default!;
    [Dependency] SharedBodySystem _body = default!;
    [Dependency] SharedVirtualItemSystem _virtual = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] MobStateSystem _mobState = default!;
    [Dependency] SharedPopupSystem _popup = default!;
    [Dependency] AlertsSystem _alert = default!;

    private string _brokenBonesAlertId = "BrokenBones";
    public override void Initialize()
    {
        base.Initialize();
        InitProcess();
        InitBones();
        InitOrgans();
    }
}
