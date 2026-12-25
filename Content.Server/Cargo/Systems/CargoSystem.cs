// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Popups;
using Content.Server.Shuttles.Systems;
using Content.Server.Stack;
using Content.Server.Station.Systems;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Server.Radio.EntitySystems;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.CCVar;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Mobs.Components;
using Content.Shared.Paper;
using JetBrains.Annotations;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem : SharedCargoSystem
{
    [Dependency] IConfigurationManager _cfg = default!;
    [Dependency] IPrototypeManager _protoMan = default!;
    [Dependency] IRobustRandom _random = default!;
    [Dependency] ISharedAdminLogManager _adminLogger = default!;
    [Dependency] AccessReaderSystem _accessReaderSystem = default!;
    [Dependency] DeviceLinkSystem _linker = default!;
    [Dependency] EntityLookupSystem _lookup = default!;
    [Dependency] ItemSlotsSystem _slots = default!;
    [Dependency] PaperSystem _paperSystem = default!;
    [Dependency] PopupSystem _popup = default!;
    [Dependency] PricingSystem _pricing = default!;
    [Dependency] SharedAppearanceSystem _appearance = default!;
    [Dependency] SharedAudioSystem _audio = default!;
    [Dependency] StackSystem _stack = default!;
    [Dependency] StationSystem _station = default!;
    [Dependency] UserInterfaceSystem _uiSystem = default!;
    [Dependency] MetaDataSystem _metaSystem = default!;
    [Dependency] RadioSystem _radio = default!;

    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<CargoSellBlacklistComponent> _blacklistQuery;
    private EntityQuery<MobStateComponent> _mobQuery;
    private EntityQuery<TradeStationComponent> _tradeQuery;

    private HashSet<EntityUid> _setEnts = new();
    private List<EntityUid> _listEnts = new();
    private List<(EntityUid, CargoPalletComponent, TransformComponent)> _pads = new();

    public override void Initialize()
    {
        base.Initialize();

        _xformQuery = GetEntityQuery<TransformComponent>();
        _blacklistQuery = GetEntityQuery<CargoSellBlacklistComponent>();
        _mobQuery = GetEntityQuery<MobStateComponent>();
        _tradeQuery = GetEntityQuery<TradeStationComponent>();

        InitializeConsole();
        InitializeShuttle();
        InitializeTelepad();
        InitializeBounty();
        InitializeFunds();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        UpdateConsole();
        UpdateTelepad(frameTime);
        UpdateBounty();
    }
}
