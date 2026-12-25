// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Radio.EntitySystems;
using Content.Shared._DV.Salvage.Systems; // DeltaV
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Salvage;
using Robust.Server.GameObjects;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Content.Server.Chat.Managers;
using Content.Server.Gravity;
using Content.Server.Parallax;
using Content.Server.Procedural;
using Content.Server.Shuttles.Systems;
using Content.Server.Station.Systems;
using Content.Shared.Construction.EntitySystems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using Content.Shared.Labels.EntitySystems;
using Robust.Shared.EntitySerialization.Systems;

namespace Content.Server.Salvage
{
    public sealed partial class SalvageSystem : SharedSalvageSystem
    {
        [Dependency] IChatManager _chat = default!;
        [Dependency] IConfigurationManager _configurationManager = default!;
        [Dependency] IGameTiming _timing = default!;
        [Dependency] ILogManager _logManager = default!;
        [Dependency] IPrototypeManager _prototypeManager = default!;
        [Dependency] IRobustRandom _random = default!;
        [Dependency] AnchorableSystem _anchorable = default!;
        [Dependency] BiomeSystem _biome = default!;
        [Dependency] DungeonSystem _dungeon = default!;
        [Dependency] GravitySystem _gravity = default!;
        [Dependency] LabelSystem _labelSystem = default!;
        [Dependency] MapLoaderSystem _loader = default!;
        [Dependency] MetaDataSystem _metaData = default!;
        [Dependency] MiningPointsSystem _points = default!; // DeltaV
        [Dependency] RadioSystem _radioSystem = default!;
        [Dependency] SharedAudioSystem _audio = default!;
        [Dependency] SharedTransformSystem _transform = default!;
        [Dependency] SharedMapSystem _mapSystem = default!;
        [Dependency] ShuttleSystem _shuttle = default!;
        [Dependency] ShuttleConsoleSystem _shuttleConsoles = default!;
        [Dependency] StationSystem _station = default!;
        [Dependency] UserInterfaceSystem _ui = default!;

        private EntityQuery<MapGridComponent> _gridQuery;
        private EntityQuery<TransformComponent> _xformQuery;

        public override void Initialize()
        {
            base.Initialize();

            _gridQuery = GetEntityQuery<MapGridComponent>();
            _xformQuery = GetEntityQuery<TransformComponent>();

            InitializeExpeditions();
            InitializeMagnet();
            InitializeRunner();
        }

        private void Report(EntityUid source, string channelName, string messageKey, params (string, object)[] args)
        {
            var message = args.Length == 0 ? Loc.GetString(messageKey) : Loc.GetString(messageKey, args);
            var channel = _prototypeManager.Index<RadioChannelPrototype>(channelName);
            _radioSystem.SendRadioMessage(source, message, channel, source);
        }

        public override void Update(float frameTime)
        {
            UpdateExpeditions();
            UpdateMagnet();
            UpdateRunner();
        }
    }
}
