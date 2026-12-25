using System;
using System.Collections.Generic;
using Cuvara.Netcode.Interpolation;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Cuvara.Netcode.Snapshot;
using Cuvara.Netcode.View;
using Cuvara.Netcode.World;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Tests.Headless.Presentation
{
    /// <summary>
    /// A real <see cref="WorldPresenter"/> over a real <see cref="WorldViewBinder"/>, a real
    /// <see cref="LocalMovePredictor"/> and a real <see cref="WorldState"/>, with a scripted
    /// session, a recording view, a manual clock and a scripted input source. Every observable
    /// call (predictor and steering traces, view calls, sends, <c>SessionBegan</c>) lands in one
    /// shared <see cref="Log"/>, so order assertions compare positions in one sequence.
    /// </summary>
    internal sealed class PresenterRig
    {
        public const string LocalId = "local-user";
        public const string RemoteId = "remote-mob";

        /// <summary>Exactly representable, so a logged delta compares exactly.</summary>
        public const float FrameSeconds = 1f / 64f;

        public const int SendHz = 20;

        public PresenterRig(bool withPredictor = true)
        {
            Session = new FakePresentationSession(Log);
            View = new RecordingEntityView(Log);
            // Starts at zero, as the production stopwatch does when the binder is built.
            Clock = new ManualViewClock { NowMs = 0.0 };

            if (withPredictor)
            {
                // Built with the client's composition-root guess (the 15 Hz default); the
                // session's advertised rate replaces it at every join.
                Predictor = new LocalMovePredictor(new PredictionSettings(
                    GameConstants.DefaultTickRate, 6f, MapBounds.Default));
                Predictor.Trace = OnPredictorTrace;
            }

            // Remotes spawn on their first snapshot, so a test can see every entity despawned.
            var interpolation = InterpolationConfig.Default;
            interpolation.DeferUntilBracketed = false;
            Binder = new WorldViewBinder(View, Predictor, Clock, interpolation);
            Binder.ClockSteering.Trace = OnSteeringTrace;

            Presenter = new WorldPresenter(Session, Binder, Predictor);
            Presenter.SessionBegan += () => Log.Add("SessionBegan");
        }

        public List<string> Log { get; } = new List<string>();

        public FakePresentationSession Session { get; }

        public RecordingEntityView View { get; }

        public ManualViewClock Clock { get; }

        public LocalMovePredictor Predictor { get; }

        public WorldViewBinder Binder { get; }

        public WorldPresenter Presenter { get; }

        public ScriptedGameplayInput Input { get; } = new ScriptedGameplayInput();

        /// <summary>Turns input on through the presenter, sampled on this rig's clock.</summary>
        public InputEgress EnableInput() =>
            Presenter.EnableInput(Input, () => Clock.NowMs / 1000.0, composer: null, sendHz: SendHz);

        /// <summary>
        /// Starts a new session the way <c>NetworkClient</c> does: a new session object, a reset
        /// world, the join's protocol and tick rate, and in the world.
        /// </summary>
        public object Join(uint protocol, uint tickRate, long roundTripMs = 80)
        {
            var session = new object();
            Session.Session = session;
            Session.World.Reset();
            Session.ServerProtocolVersion = protocol;
            Session.TickRate = tickRate;
            Session.RoundTripMs = roundTripMs;
            Session.InWorld = true;
            return session;
        }

        /// <summary>Merges a keyframe with the local player and one remote at <paramref name="tick"/>.</summary>
        public void Snapshot(long tick, float localX = 0f)
        {
            var entities = new[]
            {
                new ResolvedEntity(LocalId, "player", localX, 0f, 100, 100),
                new ResolvedEntity(RemoteId, "mob", 5f, 5f, 50, 50),
            };
            Session.World.Apply(new ResolvedSnapshot(tick, 0L, true, entities, Array.Empty<string>()));
        }

        /// <summary>One frame: the clock advances, then the presenter runs.</summary>
        public void Frame()
        {
            Clock.NowMs += FrameSeconds * 1000.0;
            Presenter.Frame(FrameSeconds);
        }

        public void Frames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Frame();
            }
        }

        public int Count(string entry)
        {
            var n = 0;
            foreach (var e in Log)
            {
                if (e == entry)
                {
                    n++;
                }
            }

            return n;
        }

        private void OnPredictorTrace(in PredictorTraceEvent e)
        {
            switch (e.Call)
            {
                case PredictorCall.Reset:
                    Log.Add("p.Reset");
                    break;
                case PredictorCall.UseServerProtocol:
                    Log.Add("p.UseServerProtocol:" + e.A);
                    break;
                case PredictorCall.UseServerTickRate:
                    Log.Add("p.UseServerTickRate:" + e.A);
                    break;
                case PredictorCall.RecordInput:
                    Log.Add("p.RecordInput:" + e.A);
                    break;
                case PredictorCall.Reconcile:
                    Log.Add("p.Reconcile");
                    break;
                case PredictorCall.Advance:
                    Log.Add("p.Advance:" + e.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }
        }

        private void OnSteeringTrace(in PredictorTraceEvent e)
        {
            switch (e.Call)
            {
                case PredictorCall.SteeringReset:
                    Log.Add("s.Reset");
                    break;
                case PredictorCall.SteeringNoteInputSent:
                    Log.Add("s.NoteInputSent:" + e.A);
                    break;
                case PredictorCall.SteeringRoundTripMs:
                    Log.Add("s.RoundTripMs:" + e.A);
                    break;
                case PredictorCall.SteeringOnSnapshotBegin:
                    Log.Add("s.OnSnapshot:" + e.A);
                    break;
            }
        }
    }

    /// <summary>A scripted <see cref="IPresentationSession"/> over a real <see cref="WorldState"/>.</summary>
    internal sealed class FakePresentationSession : IPresentationSession
    {
        private readonly List<string> _log;
        private Action _reconnected;

        public FakePresentationSession(List<string> log)
        {
            _log = log;
        }

        public bool InWorld { get; set; }

        public object Session { get; set; }

        public WorldState World { get; } = new WorldState();

        public string UserId { get; set; } = PresenterRig.LocalId;

        public uint ServerProtocolVersion { get; set; }

        public uint TickRate { get; set; }

        public long RoundTripMs { get; set; }

        public List<InputMessage> Sent { get; } = new List<InputMessage>();

        /// <summary>Handlers currently subscribed to <see cref="Reconnected"/>.</summary>
        public int ReconnectedSubscribers { get; private set; }

        public event Action Reconnected
        {
            add
            {
                _reconnected += value;
                ReconnectedSubscribers++;
            }

            remove
            {
                _reconnected -= value;
                ReconnectedSubscribers--;
            }
        }

        public void SendInput(InputMessage input)
        {
            Sent.Add(input);
            _log.Add("send:" + input.Tick);
        }

        public void RaiseReconnected() => _reconnected?.Invoke();
    }

    /// <summary>An <see cref="IEntityView"/> and <see cref="IEntityStateView"/> that records every call.</summary>
    internal sealed class RecordingEntityView : IEntityView, IEntityStateView
    {
        private readonly List<string> _log;

        public RecordingEntityView(List<string> log)
        {
            _log = log;
        }

        /// <summary>Ids spawned and not yet despawned.</summary>
        public HashSet<string> Live { get; } = new HashSet<string>();

        public List<string> Despawned { get; } = new List<string>();

        public void Spawn(string id, bool isLocal, string type)
        {
            Live.Add(id);
            _log.Add("view.Spawn:" + id);
        }

        public void Despawn(string id)
        {
            Live.Remove(id);
            Despawned.Add(id);
            _log.Add("view.Despawn:" + id);
        }

        public void SetState(string id, float x, float y, int hp, int maxHp) =>
            _log.Add("view.SetState2:" + id);

        public void SetState(string id, float x, float y, float z, int hp, int maxHp) =>
            _log.Add("view.SetState3:" + id);
    }

    /// <summary>A view clock the test sets.</summary>
    internal sealed class ManualViewClock : IViewClock
    {
        public double NowMs { get; set; }
    }

    /// <summary>A held stick and nothing pressed.</summary>
    internal sealed class ScriptedGameplayInput : IGameplayInput
    {
        public float MoveX { get; set; } = 1f;

        public float MoveY { get; set; }

        public void ReadMove(out float moveX, out float moveY)
        {
            moveX = MoveX;
            moveY = MoveY;
        }

        public bool JumpPressed() => false;

        public bool CastPressed() => false;
    }
}
