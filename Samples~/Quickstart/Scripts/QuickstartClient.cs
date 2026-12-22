using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Cuvara.Netcode.Client;
using Cuvara.Netcode.Codec;
using Cuvara.Netcode.Connection;
using Cuvara.Netcode.Diagnostics;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Transport;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Samples.Quickstart
{
    /// <summary>
    /// The smallest useful client: log in, connect, walk with WASD, and see yourself and
    /// the other players as capsules. Start two copies (Editor plus a player build, or two
    /// players) against the same stack and they see each other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Every endpoint comes from the <see cref="ConnectionProfile"/> assigned in the scene.
    /// With no profile assigned the sample falls back to loopback defaults and says so, in
    /// yellow, on screen.
    /// </para>
    /// <para>
    /// Flow: <see cref="QuickstartAuth"/> (Nakama device login plus the
    /// <c>gateway_token</c> RPC) gives a gateway JWT, <see cref="NetworkClient.ConnectAsync(string, string, CancellationToken)"/>
    /// takes it to a game server, and <see cref="WorldViewBinder"/> turns the replicated
    /// world into capsules. No secret is logged or stored: the Nakama server key is
    /// resolved by reference name at runtime and only its source is shown.
    /// </para>
    /// </remarks>
    public sealed class QuickstartClient : MonoBehaviour
    {
        // Nakama's public local-dev default. It is not a secret: every stock Nakama
        // install ships with it. A real stack sets its own key and the profile names it.
        private const string LocalDevNakamaKey = "defaultkey";
        private const float CameraHeight = 40f;

        [Tooltip("Connection endpoints. Leave empty to use loopback defaults (127.0.0.1) with an on-screen warning.")]
        [SerializeField] private ConnectionProfile profile;

        [SerializeField] private string mapId = "map_01";

        private readonly HashSet<KeyCode> _held = new HashSet<KeyCode>();
        private readonly List<string> _lines = new List<string>();

        private ConnectionProfileData _data;
        private NetworkClient _client;
        private WorldViewBinder _binder;
        private GameObjectEntityView _view;
        private CancellationTokenSource _cts;
        private Camera _camera;
        private bool _cameraSnapped;
        private GUIStyle _style;

        private string _warning = string.Empty;
        private string _error = string.Empty;
        private string _phase = "Starting";
        private string _keyNote = string.Empty;
        private string _userId = string.Empty;
        private bool _destroyed;

        private void Start()
        {
            Application.runInBackground = true;

            if (profile == null)
            {
                _data = new ConnectionProfileData();
                _warning = "No ConnectionProfile assigned - using loopback defaults 127.0.0.1";
                Debug.LogWarning("[Quickstart] " + _warning);
            }
            else
            {
                _data = profile.Data;
            }

            SetUpCamera();

            if (!_data.IsSchemaSupported)
            {
                _error = $"unsupported profile schema version {_data.schemaVersion} " +
                         $"(this package supports up to {ConnectionProfileData.CurrentSchemaVersion})";
                _phase = "Error: " + _error;
                Debug.LogError("[Quickstart] " + _error);
                return;
            }

            _view = new GameObjectEntityView();
            _binder = new WorldViewBinder(_view);

            _cts = new CancellationTokenSource();
            RunAsync(_cts.Token).Forget();
        }

        /// <summary>
        /// Top-down camera so the server's 2D plane is what the screen shows. Built in code
        /// so the sample scene needs nothing configured by hand.
        /// </summary>
        private void SetUpCamera()
        {
            _camera = Camera.main;
            if (_camera == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                _camera = go.AddComponent<Camera>();
            }

            _camera.transform.position = new Vector3(0f, CameraHeight, 0f);
            _camera.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            _camera.orthographic = true;
            _camera.orthographicSize = 14f;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.09f, 0.11f, 0.15f);
        }

        private async UniTaskVoid RunAsync(CancellationToken ct)
        {
            try
            {
                // Resolve the Nakama key by reference name. The value is never printed or
                // stored; with no reference (or no value) fall back to the public dev key.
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

                // A fresh device id per run, so an Editor and a player (or two players, or
                // Multiplayer Play Mode clones) are distinct users and see each other.
                var kind = Application.isEditor ? "editor" : "player";
                var deviceId = $"quickstart-{kind}-{Guid.NewGuid():N}";

                _phase = "Authenticating";
                // Package-local auth over plain HTTP: no Nakama SDK. A real app implements
                // Cuvara.Netcode.Auth.IAuthProvider instead.
                var auth = new QuickstartAuth(_data.nakamaScheme, _data.nakamaHost, _data.nakamaPort, key);
                var jwt = await auth.GetGatewayTokenAsync(deviceId, ct);
                _userId = auth.UserId;

                _phase = "Connecting";
                var settings = NetworkSettings.FromProfile(_data);
                // TLS options come from the profile (gatewayUseTls, pinned certificate, target
                // host), so a TLS gateway works; the KCP transport key is not a profile field.
                _client = new NetworkClient(
                    settings,
                    new DefaultTransportFactory(
                        Environment.GetEnvironmentVariable("CUVARA_TRANSPORT_KEY"),
                        settings.BuildGatewayTlsOptions()),
                    new ProtobufWireCodec(),
                    new UnityNetLog());

                _client.StateChanged += OnStateChanged;
                _client.SessionClosed += OnSessionClosed;
                // Lets the binder attribute a despawn to an explicit `removed` id.
                _client.SnapshotReceived += s => _binder.NoteRemovedIds(s.Removed);

                await _client.ConnectAsync(jwt, mapId, ct);
                _phase = "In world";

                await SendInputLoopAsync(ct);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _error = ex.Message;
                _phase = "Error: " + ex.Message;
                Debug.LogError($"[Quickstart] {ex.GetType().Name}: {ex.Message}");
            }
        }

        /// <summary>Sends the held movement at the recommended input rate until cancelled.</summary>
        private async UniTask SendInputLoopAsync(CancellationToken ct)
        {
            var hz = InputCadence.RecommendedSendHz(GameConstants.DefaultTickRate);
            var interval = TimeSpan.FromSeconds(1.0 / Math.Max(1, hz));
            long tick = 0;

            while (!ct.IsCancellationRequested)
            {
                if (_client.State == NetworkClientState.InWorld)
                {
                    ReadMove(out var moveX, out var moveY);
                    tick++;
                    // Server plane (x, y): +y is up on screen with the top-down camera.
                    _client.Session?.SendInput(tick, moveX, moveY);
                }

                try
                {
                    await UniTask.Delay(interval, DelayType.Realtime, PlayerLoopTiming.Update, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private void OnStateChanged(NetworkClientState state)
        {
            if (_destroyed || _error.Length > 0)
            {
                return;
            }

            switch (state)
            {
                case NetworkClientState.Authenticating:
                case NetworkClientState.Assigning:
                case NetworkClientState.Joining:
                case NetworkClientState.Transferring:
                    _phase = "Connecting";
                    break;
                case NetworkClientState.InWorld:
                    _phase = "In world";
                    break;
                case NetworkClientState.Reconnecting:
                    _phase = "Connecting (reconnecting)";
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
            if (_destroyed)
            {
                return;
            }

            _phase = string.IsNullOrEmpty(info.Reason)
                ? $"Disconnected: {info.Cause}"
                : $"Disconnected: {info.Cause} ({info.Reason})";
        }

        // ───────────────────────────── input ─────────────────────────────

        /// <summary>
        /// Held keys are tracked from IMGUI key events, which work whether the project's
        /// Active Input Handling is the legacy Input Manager, the Input System package or
        /// both, without this sample referencing the Input System.
        /// </summary>
        private void OnGUI()
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode != KeyCode.None)
            {
                _held.Add(e.keyCode);
            }
            else if (e.type == EventType.KeyUp && e.keyCode != KeyCode.None)
            {
                _held.Remove(e.keyCode);
            }

            DrawStatus();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // A KeyUp that happens while unfocused is never delivered; drop stale keys.
            if (!hasFocus)
            {
                _held.Clear();
            }
        }

        private bool IsHeld(KeyCode a, KeyCode b)
        {
            var held = _held.Contains(a) || _held.Contains(b);
#if ENABLE_LEGACY_INPUT_MANAGER
            held |= Input.GetKey(a) || Input.GetKey(b);
#endif
            return held;
        }

        private void ReadMove(out float moveX, out float moveY)
        {
            moveX = (IsHeld(KeyCode.D, KeyCode.RightArrow) ? 1f : 0f) - (IsHeld(KeyCode.A, KeyCode.LeftArrow) ? 1f : 0f);
            moveY = (IsHeld(KeyCode.W, KeyCode.UpArrow) ? 1f : 0f) - (IsHeld(KeyCode.S, KeyCode.DownArrow) ? 1f : 0f);

            // Normalise so a diagonal is not faster than a straight line.
            var magnitude = Mathf.Sqrt(moveX * moveX + moveY * moveY);
            if (magnitude > 1f)
            {
                moveX /= magnitude;
                moveY /= magnitude;
            }
        }

        // ───────────────────────────── frame ─────────────────────────────

        private void Update()
        {
            if (_client != null && _binder != null)
            {
                _binder.Tick(_client.World, _client.UserId);
                FollowLocalEntity();
            }

            BuildStatus();
        }

        /// <summary>Keeps the camera over the local player, using the replicated position.</summary>
        private void FollowLocalEntity()
        {
            if (_camera == null || !_client.World.Entities.TryGetValue(_client.UserId, out var entity))
            {
                return;
            }

            // Server 2D (x, y) maps to Unity (x, z), as in GameObjectEntityView.
            var target = new Vector3(entity.X, CameraHeight, entity.Y);
            if (!_cameraSnapped)
            {
                _cameraSnapped = true;
                _camera.transform.position = target;
                return;
            }

            var k = 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime);
            _camera.transform.position = Vector3.Lerp(_camera.transform.position, target, k);
        }

        // ───────────────────────────── status ─────────────────────────────

        private void BuildStatus()
        {
            _lines.Clear();
            _lines.Add(profile != null
                ? "Profile: " + profile.name
                : "Profile: loopback defaults (no profile assigned)");

            if (!string.IsNullOrEmpty(_data.stackId) || !string.IsNullOrEmpty(_data.tenantId))
            {
                _lines.Add($"Stack: {_data.stackId}  Tenant: {_data.tenantId}");
            }

            _lines.Add($"Nakama: {_data.nakamaScheme}://{_data.nakamaHost}:{_data.nakamaPort}");
            _lines.Add($"Gateway: {_data.gatewayHost}:{_data.gatewayPort}  TLS {(_data.gatewayUseTls ? "on" : "off")}");

            if (_keyNote.Length > 0)
            {
                _lines.Add(_keyNote);
            }

            _lines.Add("Phase: " + _phase);
            _lines.Add("User: " + (string.IsNullOrEmpty(_userId) ? "-" : _userId));
            CountEntities(out var players, out var others);
            _lines.Add("Players: " + players);
            _lines.Add("Other entities: " + others);
            _lines.Add("WASD / arrow keys to move");
        }

        /// <summary>
        /// Splits the visible world into players and everything else (mobs from the enemy
        /// spawner, NPCs, items). Enumerates the concrete dictionary, so no allocation.
        /// </summary>
        private void CountEntities(out int players, out int others)
        {
            players = 0;
            others = 0;
            if (_client == null)
            {
                return;
            }

            // The codec resolves the wire enum to the lowercase string "player".
            foreach (var pair in _client.World.EntityMap)
            {
                if (string.Equals(pair.Value.Type, "player", StringComparison.Ordinal))
                {
                    players++;
                }
                else
                {
                    others++;
                }
            }
        }

        private void DrawStatus()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = false };
            }

            const float x = 8f;
            const float lineHeight = 20f;
            const float width = 560f;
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

        private void OnDestroy()
        {
            _destroyed = true;
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            if (_client != null)
            {
                _client.StateChanged -= OnStateChanged;
                _client.SessionClosed -= OnSessionClosed;
            }

            _binder?.Reset();
            _view?.Clear();
            _client?.Disconnect();
            _client?.Dispose();
            _client = null;
        }
    }
}
