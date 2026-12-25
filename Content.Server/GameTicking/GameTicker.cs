// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Server.Chat.Systems;
using Content.Server.Database;
using Content.Server.Ghost;
using Content.Server.Maps;
using Content.Server.Players.PlayTimeTracking;
using Content.Server.Preferences.Managers;
using Content.Server.ServerUpdates;
using Content.Server.Station.Systems;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Robust.Server;
using Robust.Server.GameObjects;
using Robust.Server.GameStates;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Console;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
#if EXCEPTION_TOLERANCE
using Robust.Shared.Exceptions;
#endif

namespace Content.Server.GameTicking
{
    public sealed partial class GameTicker : SharedGameTicker
    {
        [Dependency] IAdminLogManager _adminLogger = default!;
        [Dependency] IBanManager _banManager = default!;
        [Dependency] IBaseServer _baseServer = default!;
        [Dependency] IChatManager _chatManager = default!;
        [Dependency] IConsoleHost _consoleHost = default!;
        [Dependency] IGameMapManager _gameMapManager = default!;
        [Dependency] IGameTiming _gameTiming = default!;
        [Dependency] ILogManager _logManager = default!;
        [Dependency] IPrototypeManager _prototypeManager = default!;
        [Dependency] IRobustRandom _robustRandom = default!;
#if EXCEPTION_TOLERANCE
        [Dependency] IRuntimeLog _runtimeLog = default!;
#endif
        [Dependency] IServerPreferencesManager _prefsManager = default!;
        [Dependency] IServerDbManager _db = default!;
        [Dependency] ChatSystem _chatSystem = default!;
        [Dependency] MapLoaderSystem _loader = default!;
        [Dependency] SharedMapSystem _map = default!;
        [Dependency] GhostSystem _ghost = default!;
        [Dependency] SharedMindSystem _mind = default!;
        [Dependency] PlayTimeTrackingSystem _playTimeTrackings = default!;
        [Dependency] PvsOverrideSystem _pvsOverride = default!;
        [Dependency] ServerUpdateManager _serverUpdates = default!;
        [Dependency] SharedAudioSystem _audio = default!;
        [Dependency] StationJobsSystem _stationJobs = default!;
        [Dependency] StationSpawningSystem _stationSpawning = default!;
        [Dependency] SharedTransformSystem _transform = default!;
        [Dependency] UserDbDataManager _userDb = default!;
        [Dependency] MetaDataSystem _metaData = default!;
        [Dependency] SharedRoleSystem _roles = default!;
        [Dependency] ServerDbEntryManager _dbEntryManager = default!;

        [ViewVariables] private bool _initialized;
        [ViewVariables] private bool _postInitialized;

        [ViewVariables] public MapId DefaultMap { get; private set; }

        private ISawmill _sawmill = default!;

        private bool _randomizeCharacters;

        public override void Initialize()
        {
            base.Initialize();

            DebugTools.Assert(!_initialized);
            DebugTools.Assert(!_postInitialized);

            _sawmill = _logManager.GetSawmill("ticker");
            _sawmillReplays = _logManager.GetSawmill("ticker.replays");

            Subs.CVar(_cfg, CCVars.ICRandomCharacters, e => _randomizeCharacters = e, true);

            // Initialize the other parts of the game ticker.
            InitializeStatusShell();
            InitializeCVars();
            InitializePlayer();
            InitializeLobbyBackground();
            InitializeGamePreset();
            DebugTools.Assert(_prototypeManager.Index(FallbackOverflowJob).Name == FallbackOverflowJobName,
                "Overflow role does not have the correct name!");
            InitializeGameRules();
            InitializeReplays();
            _initialized = true;
        }

        public void PostInitialize()
        {
            DebugTools.Assert(_initialized);
            DebugTools.Assert(!_postInitialized);

            // We restart the round now that entities are initialized and prototypes have been loaded.
            if (!DummyTicker)
                RestartRound();

            _postInitialized = true;
        }

        public override void Shutdown()
        {
            base.Shutdown();

            ShutdownGameRules();
        }

        private void SendServerMessage(string message)
        {
            var wrappedMessage = Loc.GetString("chat-manager-server-wrap-message", ("message", message));
            _chatManager.ChatMessageToAll(ChatChannel.Server, message, wrappedMessage, default, false, true);
        }

        public override void Update(float frameTime)
        {
            if (DummyTicker)
                return;
            base.Update(frameTime);
            UpdateRoundFlow(frameTime);
            UpdateGameRules();
        }
    }
}