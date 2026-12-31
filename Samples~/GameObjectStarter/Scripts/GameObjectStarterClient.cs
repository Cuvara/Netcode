using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Connection;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.GameObjects;
using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.GameObjects.Overlay;
using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.GameObjects.Projectiles;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation.Projectiles;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.Transport;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;
using UnityEngine;
using GameEventType = Cuvara.Netcode.Protocol.Messages.GameEventType;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// The smallest complete GameObject-first client on <c>com.cuvara.netcode</c>, with no Unity
    /// Entities: log in, join a map, walk with a predicted local player, watch interpolated remote
    /// players and mobs, fire a predicted projectile, see damage numbers and name plates, and
    /// survive a reconnect.
    /// </summary>
    /// <remarks>
    /// <para><b>What is wired here, once, in <c>Start</c>:</b></para>
    /// <list type="number">
    /// <item><description>
    /// <see cref="GameObjectViewPool"/> over the <see cref="NetworkPrefabLibrary"/> asset: one
    /// prefab per entity type, prewarmed so a spawn reuses a parked instance.
    /// </description></item>
    /// <item><description>
    /// <see cref="NetworkEntityViews"/> (spawn a pooled prefab per entity, write its transform
    /// through <see cref="GameObjectTransformSink"/>), behind the sample's
    /// <see cref="StarterWorldView"/>, which also feeds the overlay provider and adds name plates.
    /// </description></item>
    /// <item><description>
    /// <see cref="WorldViewBinder"/> with a <see cref="LocalMovePredictor"/>: the local player is
    /// predicted and reconciled, every other entity is interpolated between snapshots.
    /// </description></item>
    /// <item><description>
    /// <see cref="NetworkWorldPresenter"/> runs the frame order (session reset, input send, binder
    /// tick, frame advance) and <see cref="NetworkInputSender"/> sends <see cref="StarterInput"/>,
    /// with <see cref="StarterProjectileComposer"/> adding a projectile cast to it.
    /// </description></item>
    /// <item><description>
    /// <see cref="NetworkGameEventRouter"/> delivers each snapshot's game events to the entity they
    /// name; damage and heal events become pooled <see cref="StarterDamageNumber"/> views.
    /// </description></item>
    /// <item><description>
    /// <see cref="PredictedProjectileViews"/> draws the local player's own shots from the key press
    /// until the server's projectile entity takes over; that entity is then moved by
    /// <see cref="ExtrapolatedProjectileView"/> from its replicated position and velocity.
    /// </description></item>
    /// <item><description>
    /// <see cref="OverlayAnchorDriver"/> projects name plates through <see cref="CameraWorldToScreen"/>
    /// and <see cref="CameraFollowRig"/> follows the local player.
    /// </description></item>
    /// </list>
    /// <para>
    /// <b>Reconnect.</b> The <see cref="NetworkClient"/> gets an auth provider
    /// (<see cref="StarterAuth"/>), so it reconnects by itself when the game-server connection
    /// drops. The presenter begins a new session on the <c>Reconnected</c> event: the binder and
    /// the predictor reset, every view despawns and respawns from the next snapshot, the event
    /// router drops pending events, and <see cref="OnSessionBegan"/> resets the projectile
    /// predictor. The status panel shows each retry round.
    /// </para>
    /// <para>
    /// Identity is the server entity id string everywhere. Nothing here keys on a Unity object id.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class GameObjectStarterClient : MonoBehaviour
    {
        // Nakama's public local-dev default. It is not a secret: every stock Nakama install ships
        // with it. A real stack sets its own key and the profile names it.
        private const string LocalDevNakamaKey = "defaultkey";

        // Fallback movement speed until the first snapshot carries the server's own value. Matches
        // the server's spawn default (ServerDefaults.DefaultPlayerSpeed).
        private const float FallbackPlayerSpeed = 5f;

        /// <summary>Pool key of the predicted projectile view.</summary>
        public static readonly ViewPrefabKey PredictedProjectileKey = new ViewPrefabKey("predicted_projectile");

        /// <summary>Pool key of the damage number view.</summary>
        public static readonly ViewPrefabKey DamageNumberKey = new ViewPrefabKey("damage_number");

        /// <summary>Pool key of the name plate view.</summary>
        public static readonly ViewPrefabKey NameplateKey = new ViewPrefabKey("nameplate");

        [Header("Connection")]
        [Tooltip("Connection endpoints. Leave empty to use loopback defaults (127.0.0.1) with an on-screen warning.")]
        [SerializeField] private ConnectionProfile profile;

        [SerializeField] private string mapId = "map_01";

        [Header("Presentation")]
        [Tooltip("Maps each entity type (player, mob, projectile) and each sample view (damage number, name plate) to a prefab.")]
        [SerializeField] private NetworkPrefabLibrary prefabLibrary;

        [SerializeField] private NetworkWorldPresenter presenter;
        [SerializeField] private NetworkInputSender inputSender;
        [SerializeField] private NetworkGameEventRouter eventRouter;
        [SerializeField] private OverlayAnchorDriver overlay;
        [SerializeField] private CameraFollowRig cameraRig;

        [Header("Projectile ability (must match the server content)")]
        [SerializeField] private int projectileAbilityId = 4;
        [SerializeField] private float projectileSpeed = 20f;
        [SerializeField] private float projectileRadius = 0.3f;
        [SerializeField] private float projectileRange = 25f;

        [Header("Damage numbers")]
        [SerializeField] private float damageNumberHeight = 1.2f;
        [SerializeField] private Color damageColor = new Color(1f, 0.85f, 0.3f);
        [SerializeField] private Color criticalColor = new Color(1f, 0.35f, 0.2f);
        [SerializeField] private Color healColor = new Color(0.4f, 1f, 0.5f);

        private readonly StarterInput _input = new StarterInput();
        private readonly List<string> _lines = new List<string>();
        private readonly Dictionary<string, ProjectileSample> _projectileSamples =
            new Dictionary<string, ProjectileSample>(StringComparer.Ordinal);
        private readonly List<string> _scratchIds = new List<string>();

        private ConnectionProfileData _data;
        private StarterAuth _auth;
        private NetworkClient _client;
        private GameObjectViewPool _pool;
        private GameObjectTransformSink _sink;
        private NetworkEntityViews _entityViews;
        private StarterWorldView _worldView;
        private LocalMovePredictor _predictor;
        private WorldViewBinder _binder;
        private GameEventRouter _router;
        private StarterProjectileComposer _composer;
        private ProjectilePredictor _projectilePredictor;
        private PredictedProjectileViews _projectileViews;
        private int _projectileTickRate;
        private Transform _worldRoot;
        private Camera _camera;
        private CancellationTokenSource _cts;
        private Action<GameObject> _releaseView;
        private GUIStyle _style;

        private string _warning = string.Empty;
        private string _phase = "Starting";
        private string _keyNote = string.Empty;
        private string _reconnect = "none";
        private int _reconnectsSeen;
        private int _damageNumbersShown;
        private int _handedOver;
        private int _unconfirmed;
        private bool _failed;
        private bool _destroyed;

        private struct ProjectileSample
        {
            public float X;
            public float Y;
            public float Z;
            public float Since;
        }

        // ───────────────────────────── setup ─────────────────────────────

        private void Start()
        {
            Application.runInBackground = true;

            if (profile == null)
            {
                _data = new ConnectionProfileData();
                _warning = "No ConnectionProfile assigned - using loopback defaults 127.0.0.1";
                Debug.LogWarning("[GameObjectStarter] " + _warning);
            }
            else
            {
                _data = profile.Data;
            }

            if (!_data.IsSchemaSupported)
            {
                Fail($"unsupported profile schema version {_data.schemaVersion} " +
                     $"(this package supports up to {ConnectionProfileData.CurrentSchemaVersion})");
                return;
            }

            if (prefabLibrary == null)
            {
                Fail("no NetworkPrefabLibrary assigned");
                return;
            }

            ResolveComponents();
            BuildGround();
            BuildPresentation();
            BuildClient();

            _cts = new CancellationTokenSource();
            RunAsync(_cts.Token).Forget();
        }

        /// <summary>
        /// Uses the components the scene wired, and adds any that are missing, so the sample still
        /// runs when it is dropped into another scene.
        /// </summary>
        private void ResolveComponents()
        {
            presenter = GetOrAdd(presenter);
            inputSender = GetOrAdd(inputSender);
            eventRouter = GetOrAdd(eventRouter);
            overlay = GetOrAdd(overlay);

            if (cameraRig != null)
            {
                _camera = cameraRig.GetComponent<Camera>();
            }

            if (_camera == null)
            {
                _camera = Camera.main;
            }

            if (_camera == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                _camera = go.AddComponent<Camera>();
            }

            if (cameraRig == null && !_camera.TryGetComponent(out cameraRig))
            {
                cameraRig = _camera.gameObject.AddComponent<CameraFollowRig>();
                cameraRig.Offset = new Vector3(0f, 14f, -10f);
            }

            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.09f, 0.11f, 0.15f);
            overlay.TargetCamera = _camera;
            presenter.InputSender = inputSender;
        }

        private T GetOrAdd<T>(T assigned) where T : Component
        {
            if (assigned != null)
            {
                return assigned;
            }

            return TryGetComponent(out T found) ? found : gameObject.AddComponent<T>();
        }

        /// <summary>A flat floor so movement can be seen. Built in code: the scene file stays minimal.</summary>
        private void BuildGround()
        {
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            var collider = ground.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            ground.transform.localScale = new Vector3(20f, 1f, 20f);
            ground.GetComponent<Renderer>().material.color = new Color(0.18f, 0.22f, 0.2f);

            _worldRoot = new GameObject("Network World").transform;
        }

        private void BuildPresentation()
        {
            _releaseView = ReleaseView;

            // One pool for every view the sample shows: entity views, the predicted projectile,
            // damage numbers and name plates. Prewarm creates each entry's prewarm count now, so
            // the first spawns make no Object.Instantiate call.
            _pool = new GameObjectViewPool(prefabLibrary, poolRoot: null, maxPoolSize: 64);
            _pool.Prewarm(prefabLibrary);

            // The pivot of every sample prefab is 1 unit above the feet (the centre of a default
            // capsule), which is the sink's default.
            _sink = new GameObjectTransformSink();
            _entityViews = new NetworkEntityViews(_pool, new NetworkEntityRegistry(), _sink, _worldRoot);
            _worldView = new StarterWorldView(_entityViews, overlay.Provider, _pool, NameplateKey, OnEntityGameEvent);

            // Prediction refuses to run without a tick rate, a speed and bounds. The tick rate here
            // is only the fallback: the presenter applies the server's advertised rate at every
            // session start, and the first snapshot supplies the server's speed.
            _predictor = new LocalMovePredictor(PredictionSettings.FromServer(
                0u, GameConstants.DefaultTickRate, FallbackPlayerSpeed, MapBounds.Default));
            _binder = new WorldViewBinder(_worldView, _predictor);

            // Events wait up to one extra flush for an entity that spawns in the same frame.
            _router = new GameEventRouter(_entityViews.Registry);

            _composer = new StarterProjectileComposer(() => _projectilePredictor, LocalFeet, () => _input.LastMoveDirection)
            {
                AbilityId = (uint)Mathf.Max(0, projectileAbilityId),
                Speed = projectileSpeed,
                Radius = projectileRadius,
                Range = projectileRange,
            };
            inputSender.Source = _input;
            inputSender.Composer = _composer;
        }

        private void BuildClient()
        {
            // Resolve the Nakama key by reference name. The value is never printed or stored; with
            // no reference (or no value) fall back to the public dev key.
            var key = _data.ResolveNakamaServerKey(new CompositeServerKeySource(
                new CommandLineServerKeySource(), new EnvironmentServerKeySource()));
            if (key == null)
            {
                key = LocalDevNakamaKey;
                _keyNote = "Nakama key: public local-dev default (none resolved from the profile)";
            }
            else
            {
                _keyNote = "Nakama key: resolved from '" + _data.nakamaServerKeyRef + "'";
            }

            // A fresh device id per run, so an Editor and a player are distinct users and see each
            // other. The same id is reused for every reconnect of this run.
            var kind = Application.isEditor ? "editor" : "player";
            _auth = new StarterAuth(_data.nakamaScheme, _data.nakamaHost, _data.nakamaPort, key,
                $"gameobject-starter-{kind}-{Guid.NewGuid():N}");

            var settings = NetworkSettings.FromProfile(_data);
            _client = new NetworkClient(
                settings,
                new DefaultTransportFactory(
                    Environment.GetEnvironmentVariable("CUVARA_TRANSPORT_KEY"),
                    settings.BuildGatewayTlsOptions()),
                new ProtobufWireCodec(),
                new UnityNetLog(),
                _auth);

            _client.StateChanged += OnStateChanged;
            _client.SessionClosed += OnSessionClosed;
            _client.SnapshotReceived += OnSnapshot;
            _client.ReconnectProgress += OnReconnectProgress;
            _client.ReconnectAttemptStarted += OnReconnectAttemptStarted;
            _client.Reconnected += OnReconnected;
            _client.ReconnectFailed += OnReconnectFailed;

            // The presenter is initialised before the connect: it does nothing until the client is
            // in the world, then begins the session on the first in-world frame.
            presenter.Initialize(_client, _binder, _predictor);
            presenter.Core.SessionBegan += OnSessionBegan;
            eventRouter.Initialize(_client, _router, presenter.Core);
        }

        private async UniTaskVoid RunAsync(CancellationToken ct)
        {
            try
            {
                _phase = "Connecting";
                // With an auth provider the client fetches the gateway token itself, and fetches a
                // fresh one for every automatic reconnect.
                await _client.ConnectAsync(mapId, ct);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
                Debug.LogError($"[GameObjectStarter] {ex.GetType().Name}: {ex.Message}");
            }
        }

        private void Fail(string message)
        {
            _failed = true;
            _phase = "Error: " + message;
        }

        // ───────────────────────────── session ─────────────────────────────

        /// <summary>
        /// Runs at every session start, after the binder and the movement predictor were reset and
        /// before the session's first feed. The projectile predictor restarts its spawn_seq at 1,
        /// so its views end now rather than be mistaken for the new session's shots.
        /// </summary>
        private void OnSessionBegan()
        {
            var rate = _client.TickRate > 0u ? (int)_client.TickRate : GameConstants.DefaultTickRate;
            if (_projectilePredictor == null || rate != _projectileTickRate)
            {
                DisposeProjectiles();
                _projectileTickRate = rate;
                _projectilePredictor = new ProjectilePredictor(rate);
                _projectileViews = new PredictedProjectileViews(_pool, PredictedProjectileKey, _projectilePredictor, _worldRoot);
                _projectileViews.Ended += OnPredictedProjectileEnded;
                _projectileViews.Prewarm(4);
            }
            else
            {
                _projectilePredictor.Reset();
                _projectileViews.Clear();
            }

            _projectileSamples.Clear();
        }

        private void OnSnapshot(ResolvedSnapshot snapshot)
        {
            // Lets the binder attribute a despawn to an explicit `removed` id (diagnostics only).
            _binder?.NoteRemovedIds(snapshot.Removed);

            // The server echoes this client's spawn_seq on the projectile entity it spawned; that
            // hands the drawn prediction over to the entity.
            _projectilePredictor?.ApplySnapshot(snapshot);
        }

        private void OnPredictedProjectileEnded(PredictedProjectileEnd end)
        {
            if (end.Reason == PredictedProjectileEndReason.HandedOver)
            {
                _handedOver++;
            }
            else if (end.Reason == PredictedProjectileEndReason.Unconfirmed)
            {
                _unconfirmed++;
            }
        }

        private void OnEntityGameEvent(NetworkEntity entity, ResolvedGameEvent gameEvent, GameEventRole role)
        {
            // One number per event, on the entity that took it.
            if (role != GameEventRole.Target || entity == null || _pool == null)
            {
                return;
            }

            var heal = gameEvent.Type == GameEventType.Heal;
            if (!heal && gameEvent.Type != GameEventType.Damage)
            {
                return;
            }

            var position = entity.transform.position + Vector3.up * damageNumberHeight;
            var view = _pool.Acquire(DamageNumberKey, position, Quaternion.identity, _worldRoot);
            if (view == null)
            {
                return;
            }

            if (!view.TryGetComponent(out StarterDamageNumber number))
            {
                _pool.Release(view);
                return;
            }

            var text = heal ? "+" + gameEvent.Amount : gameEvent.Amount.ToString();
            var color = heal ? healColor : (gameEvent.IsCritical ? criticalColor : damageColor);
            if (gameEvent.IsCritical)
            {
                text += "!";
            }

            number.Show(_camera, text, color, _releaseView);
            _damageNumbersShown++;
        }

        private void ReleaseView(GameObject view)
        {
            if (_pool != null && !_pool.IsDisposed)
            {
                _pool.Release(view);
            }
        }

        /// <summary>The local player's feet in wire space: predicted when prediction runs, else replicated.</summary>
        private Vec3? LocalFeet()
        {
            if (_client == null)
            {
                return null;
            }

            if (_binder != null && _binder.IsPredicting)
            {
                return _predictor.Position3;
            }

            if (_client.World.TryGet(_client.UserId, out var entity))
            {
                return new Vec3(entity.X, entity.Y, entity.Z);
            }

            return null;
        }

        // ───────────────────────────── client events ─────────────────────────────

        private void OnStateChanged(NetworkClientState state)
        {
            if (_destroyed || _failed)
            {
                return;
            }

            switch (state)
            {
                case NetworkClientState.Authenticating:
                    _phase = "Authenticating";
                    break;
                case NetworkClientState.Assigning:
                case NetworkClientState.Joining:
                case NetworkClientState.Transferring:
                    _phase = "Connecting";
                    break;
                case NetworkClientState.InWorld:
                    _phase = "In world";
                    break;
                case NetworkClientState.Reconnecting:
                    _phase = "Reconnecting";
                    break;
                case NetworkClientState.Disconnected:
                case NetworkClientState.Ended:
                    if (!_phase.StartsWith("Disconnected", StringComparison.Ordinal))
                    {
                        _phase = "Disconnected";
                    }

                    break;
            }
        }

        private void OnSessionClosed(DisconnectInfo info)
        {
            if (_destroyed || _failed)
            {
                return;
            }

            _phase = string.IsNullOrEmpty(info.Reason)
                ? $"Disconnected: {info.Cause}"
                : $"Disconnected: {info.Cause} ({info.Reason})";
        }

        private void OnReconnectProgress(ReconnectionProgress progress) =>
            _reconnect = $"retry {progress.Attempt}/{progress.MaxAttempts} in {progress.DelaySeconds:0.0} s";

        private void OnReconnectAttemptStarted(int attempt) => _reconnect = $"attempt {attempt} running";

        private void OnReconnected()
        {
            _reconnectsSeen++;
            _reconnect = $"reconnected ({_reconnectsSeen} so far)";
        }

        private void OnReconnectFailed(Exception error) => _reconnect = "gave up: " + error.Message;

        // ───────────────────────────── frame ─────────────────────────────

        // Runs after NetworkWorldPresenter.Update (the binder wrote this frame's poses) and before
        // CameraFollowRig (order 100) and OverlayAnchorDriver (order 200).
        private void LateUpdate()
        {
            if (_client == null)
            {
                return;
            }

            var dt = Time.unscaledDeltaTime;
            if (_projectilePredictor != null)
            {
                _projectilePredictor.Advance(dt);
                _projectileViews.Sync();
            }

            ExtrapolateProjectiles();
            FollowLocalPlayer();
        }

        /// <summary>
        /// Moves every authoritative projectile from its replicated position and velocity, so it is
        /// drawn where it is now rather than an interpolation delay behind.
        /// </summary>
        /// <remarks>
        /// The age is the time since this client saw the replicated position change, which is the
        /// arrival of the snapshot that moved it.
        /// </remarks>
        private void ExtrapolateProjectiles()
        {
            var ids = _worldView.ProjectileIds;
            var now = Time.realtimeSinceStartup;
            for (var i = 0; i < ids.Count; i++)
            {
                var id = ids[i];
                if (!_client.World.TryGet(id, out var e)
                    || !_entityViews.Registry.TryGet(id, out var entity)
                    || entity == null
                    || !entity.TryGetComponent(out ExtrapolatedProjectileView view))
                {
                    continue;
                }

                if (!_projectileSamples.TryGetValue(id, out var sample) || sample.X != e.X || sample.Y != e.Y || sample.Z != e.Z)
                {
                    sample = new ProjectileSample { X = e.X, Y = e.Y, Z = e.Z, Since = now };
                    _projectileSamples[id] = sample;
                }

                view.Apply(_sink, id, new Vec3(e.X, e.Y, e.Z), new Vec3(e.VelX, e.VelY, e.VelZ), now - sample.Since);
            }

            if (_projectileSamples.Count > ids.Count)
            {
                _scratchIds.Clear();
                foreach (var pair in _projectileSamples)
                {
                    if (!Contains(ids, pair.Key))
                    {
                        _scratchIds.Add(pair.Key);
                    }
                }

                for (var i = 0; i < _scratchIds.Count; i++)
                {
                    _projectileSamples.Remove(_scratchIds[i]);
                }
            }
        }

        private static bool Contains(IReadOnlyList<string> ids, string id)
        {
            for (var i = 0; i < ids.Count; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private void FollowLocalPlayer()
        {
            // The local entity's id is the user id. The setter snaps the rig only when the target
            // changes, for example after a reconnect respawned the player on another pooled view.
            if (cameraRig != null && _entityViews.Registry.TryGet(_client.UserId, out var local) && local != null)
            {
                cameraRig.Target = local.transform;
            }
        }

        // ───────────────────────────── input and status ─────────────────────────────

        private void OnGUI()
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown)
            {
                _input.KeyDown(e.keyCode);
            }
            else if (e.type == EventType.KeyUp)
            {
                _input.KeyUp(e.keyCode);
            }

            if (e.type == EventType.Repaint)
            {
                BuildStatus();
                DrawStatus();
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // A KeyUp that happens while unfocused is never delivered; drop stale keys.
            if (!hasFocus)
            {
                _input.Clear();
            }
        }

        private void BuildStatus()
        {
            _lines.Clear();
            _lines.Add(profile != null ? "Profile: " + profile.name : "Profile: loopback defaults (no profile assigned)");
            if (_data != null)
            {
                _lines.Add($"Nakama: {_data.nakamaScheme}://{_data.nakamaHost}:{_data.nakamaPort}   Gateway: {_data.gatewayHost}:{_data.gatewayPort}  TLS {(_data.gatewayUseTls ? "on" : "off")}");
            }

            if (_keyNote.Length > 0)
            {
                _lines.Add(_keyNote);
            }

            _lines.Add("Phase: " + _phase);
            if (_client == null)
            {
                return;
            }

            _lines.Add("User: " + (string.IsNullOrEmpty(_client.UserId) ? "-" : _client.UserId));
            _lines.Add($"Views: {_worldView.Count} live, unresolved {_entityViews.UnresolvedSpawns}   Pool: {_pool.ActiveCount} active, {_pool.PooledCount} parked, {_pool.InstantiateCount} instantiated");
            _lines.Add(_binder.IsPredicting
                ? $"Local prediction: on, speed {_predictor.EffectiveSpeed:0.0}"
                : "Local prediction: off (the predictor refused the settings)");
            _lines.Add($"Remote interpolation: rendering tick {_binder.RenderTick:0.0}, newest {_binder.LastServerTick}");
            _lines.Add($"Game events: {_router.DeliveredCount} delivered, {_router.DroppedCount} dropped, {_damageNumbersShown} damage numbers");
            _lines.Add($"Projectiles: {(_projectileViews != null ? _projectileViews.LiveCount : 0)} predicted, {_worldView.ProjectileIds.Count} authoritative, {_handedOver} handed over, {_unconfirmed} unconfirmed, {_composer.CastsSent} cast");

            var core = presenter != null ? presenter.Core : null;
            _lines.Add(core != null
                ? $"Reconnect: {_reconnect}   sessions begun {core.SessionsBegun}, tokens {_auth.TokensIssued}"
                : $"Reconnect: {_reconnect}");
            _lines.Add("WASD / arrows move, Space jumps, F fires along the last move direction");
        }

        private void DrawStatus()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = false };
            }

            const float x = 8f;
            const float lineHeight = 19f;
            const float width = 720f;
            var warningLines = _warning.Length > 0 ? 1 : 0;
            var count = _lines.Count + warningLines;
            GUI.Box(new Rect(x, x, width, count * lineHeight + 10f), GUIContent.none);

            var y = x + 5f;
            if (warningLines > 0)
            {
                _style.normal.textColor = Color.yellow;
                GUI.Label(new Rect(x + 6f, y, width - 12f, lineHeight), _warning, _style);
                y += lineHeight;
            }

            for (var i = 0; i < _lines.Count; i++)
            {
                var line = _lines[i];
                _style.normal.textColor = line.StartsWith("Phase: Error", StringComparison.Ordinal)
                    ? new Color(1f, 0.4f, 0.4f)
                    : Color.white;
                GUI.Label(new Rect(x + 6f, y, width - 12f, lineHeight), line, _style);
                y += lineHeight;
            }
        }

        // ───────────────────────────── teardown ─────────────────────────────

        private void DisposeProjectiles()
        {
            if (_projectileViews != null)
            {
                _projectileViews.Ended -= OnPredictedProjectileEnded;
                _projectileViews.Dispose();
                _projectileViews = null;
            }

            _projectilePredictor = null;
        }

        private void OnDestroy()
        {
            _destroyed = true;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            if (presenter != null && presenter.Core != null)
            {
                presenter.Core.SessionBegan -= OnSessionBegan;
            }

            if (_client != null)
            {
                _client.StateChanged -= OnStateChanged;
                _client.SessionClosed -= OnSessionClosed;
                _client.SnapshotReceived -= OnSnapshot;
                _client.ReconnectProgress -= OnReconnectProgress;
                _client.ReconnectAttemptStarted -= OnReconnectAttemptStarted;
                _client.Reconnected -= OnReconnected;
                _client.ReconnectFailed -= OnReconnectFailed;
            }

            // Views go back to the pool before the pool is disposed.
            _binder?.Reset();
            _entityViews?.Dispose();
            DisposeProjectiles();

            _client?.Disconnect();
            _client?.Dispose();
            _client = null;

            _pool?.Dispose();
            _pool = null;
        }
    }
}
