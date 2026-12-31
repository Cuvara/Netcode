using System;
using System.Collections.Generic;
using Cuvara.Netcode.View;
using Shared.GameLogic.Components;

namespace Cuvara.Netcode.Presentation.Overlay
{
    /// <summary>
    /// Computes where each entity's name plate and health bar belong on the screen. It learns
    /// pose and health by sitting on both presentation seams, so it needs no second transform
    /// writer and no second source of truth.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A decorator on both seams.</b> It implements <see cref="ITransformSink"/> to record the
    /// last wire position of each id, and <see cref="IEntityView"/> to record the id, its type,
    /// whether it is local, and its health. Every call is then forwarded unchanged to an optional
    /// inner sink and inner view, so the real transform write path and the real view stay exactly
    /// what they were. Wire it by handing the real ones to the constructor and the provider to the
    /// view that routes them:
    /// <c>new TransformSinkView(provider, provider)</c>.
    /// </para>
    /// <para>
    /// <b>Pose passes through.</b> It also implements <see cref="IEntityPoseView"/>, so a
    /// <see cref="TransformSinkView"/> that holds the provider as its inner view still delivers the
    /// action and its retrigger counter to the real view behind it. <see cref="SetPose"/> tracks
    /// nothing: it forwards unchanged to the inner view when that view implements
    /// <see cref="IEntityPoseView"/>, and is a no-op otherwise. The facing reaches the inner sink
    /// through <see cref="SetFacing"/>.
    /// </para>
    /// <para>
    /// <b>Position comes from the sink only.</b> The planar
    /// <see cref="IEntityView.SetState"/> carries a position too, but the sink is the one path
    /// that carries the height, and the one the entity is actually drawn at, so the provider
    /// records health from the view and position from the sink. An id with no position yet gets no
    /// anchor.
    /// </para>
    /// <para>
    /// <b>Per frame, after the camera moved.</b> <see cref="Refresh"/> projects each tracked
    /// entity once and fills <see cref="Anchors"/>. Calling it before the camera is positioned
    /// gives anchors one frame behind the picture. After the first frames it allocates nothing.
    /// </para>
    /// <para>
    /// Not thread-safe: the seams and <see cref="Refresh"/> are all driven from the main thread.
    /// </para>
    /// </remarks>
    public sealed class OverlayAnchorProvider : ITransformSink, IEntityView, IEntityPoseView
    {
        private sealed class Entry
        {
            public string Type = string.Empty;
            public bool IsLocal;
            public bool HasPosition;
            public float X;
            public float Y;
            public float Z;
            public int Hp;
            public int MaxHp;
        }

        private readonly IWorldToScreen _projector;
        private readonly OverlayAnchorSettings _settings;
        private readonly ITransformSink _innerSink;
        private readonly IEntityView _innerView;
        private readonly IEntityPoseView _innerPose;
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly List<OverlayAnchor> _anchors = new List<OverlayAnchor>();

        /// <summary>Creates a provider.</summary>
        /// <param name="projector">The world-to-screen seam over the camera; required.</param>
        /// <param name="settings">Placement and culling; use <see cref="OverlayAnchorSettings.Default"/> for the defaults.</param>
        /// <param name="innerSink">The real transform sink every sink call is forwarded to, or null for none.</param>
        /// <param name="innerView">The real view every view call is forwarded to, or null for none.</param>
        /// <exception cref="ArgumentNullException"><paramref name="projector"/> is null.</exception>
        public OverlayAnchorProvider(
            IWorldToScreen projector,
            OverlayAnchorSettings settings,
            ITransformSink innerSink = null,
            IEntityView innerView = null)
        {
            _projector = projector ?? throw new ArgumentNullException(nameof(projector));
            _settings = settings;
            _innerSink = innerSink;
            _innerView = innerView;

            // Resolved once, like TransformSinkView resolves its optional pose companion.
            _innerPose = innerView as IEntityPoseView;
        }

        /// <summary>
        /// The anchors computed by the last <see cref="Refresh"/>: one per entity that is
        /// projectable. The list is reused and rewritten by the next <see cref="Refresh"/>; read it
        /// within the frame and do not keep it.
        /// </summary>
        public IReadOnlyList<OverlayAnchor> Anchors => _anchors;

        /// <summary>The number of entities currently tracked, with or without a position.</summary>
        public int TrackedCount => _entries.Count;

        /// <summary>
        /// Projects every tracked entity that has a position and rebuilds <see cref="Anchors"/>.
        /// Call once per frame, after the camera moved.
        /// </summary>
        /// <remarks>
        /// An entity behind the camera, or that the projector cannot project, gets no anchor. An
        /// entity outside the screen rectangle, grown by the settings' margin, gets one with
        /// <see cref="OverlayAnchor.OnScreen"/> false. The local player is skipped when the
        /// settings exclude it.
        /// </remarks>
        public void Refresh()
        {
            _anchors.Clear();

            float margin = _settings.ScreenMargin;
            float width = _projector.ScreenWidth;
            float height = _projector.ScreenHeight;

            foreach (KeyValuePair<string, Entry> pair in _entries)
            {
                Entry entry = pair.Value;
                if (!entry.HasPosition || (entry.IsLocal && !_settings.IncludeLocal))
                {
                    continue;
                }

                if (!_projector.TryProject(entry.X, entry.Y, entry.Z + _settings.HeightOffset, out float sx, out float sy))
                {
                    continue;
                }

                bool onScreen = sx >= -margin && sx <= width + margin && sy >= -margin && sy <= height + margin;
                _anchors.Add(new OverlayAnchor(pair.Key, entry.Type, entry.IsLocal, sx, sy, onScreen, entry.Hp, entry.MaxHp));
            }
        }

        /// <summary>
        /// Finds the anchor of one entity from the last <see cref="Refresh"/>.
        /// </summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="anchor">The anchor, or the default value when none was found.</param>
        /// <returns>False when the id has no anchor: unknown, no position, excluded, or not projectable.</returns>
        public bool TryGetAnchor(string id, out OverlayAnchor anchor)
        {
            for (int i = 0; i < _anchors.Count; i++)
            {
                if (string.Equals(_anchors[i].Id, id, StringComparison.Ordinal))
                {
                    anchor = _anchors[i];
                    return true;
                }
            }

            anchor = default;
            return false;
        }

        /// <summary>
        /// Forgets every entity and every anchor, for a session reset. Does not touch the inner
        /// sink or view: they are reset by whoever owns them.
        /// </summary>
        public void Reset()
        {
            _entries.Clear();
            _anchors.Clear();
        }

        /// <summary>Records the id, its kind and whether it is local, then forwards to the inner view.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="isLocal">Whether this is the local player.</param>
        /// <param name="type">The server's entity kind; null is treated as empty.</param>
        public void Spawn(string id, bool isLocal, string type)
        {
            if (id != null)
            {
                if (!_entries.TryGetValue(id, out Entry entry))
                {
                    entry = new Entry();
                    _entries[id] = entry;
                }

                entry.IsLocal = isLocal;
                entry.Type = type ?? string.Empty;
            }

            _innerView?.Spawn(id, isLocal, type);
        }

        /// <summary>Forgets the id, then forwards to the inner view.</summary>
        /// <param name="id">The server entity id.</param>
        public void Despawn(string id)
        {
            if (id != null)
            {
                _entries.Remove(id);
            }

            _innerView?.Despawn(id);
        }

        /// <summary>Records the health of a spawned id, then forwards to the inner view.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="x">Wire X; not recorded, the sink carries the position.</param>
        /// <param name="y">Wire Y; not recorded, the sink carries the position.</param>
        /// <param name="hp">Current health.</param>
        /// <param name="maxHp">Maximum health.</param>
        void IEntityView.SetState(string id, float x, float y, int hp, int maxHp)
        {
            if (id != null && _entries.TryGetValue(id, out Entry entry))
            {
                entry.Hp = hp;
                entry.MaxHp = maxHp;
            }

            _innerView?.SetState(id, x, y, hp, maxHp);
        }

        /// <summary>Records the position of a spawned id, then forwards to the inner sink.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="x">Wire X (ground plane).</param>
        /// <param name="y">Wire Y (ground plane).</param>
        /// <param name="z">Wire Z: the height of the entity's feet.</param>
        public void SetPosition(string id, float x, float y, float z)
        {
            if (id != null && _entries.TryGetValue(id, out Entry entry))
            {
                entry.X = x;
                entry.Y = y;
                entry.Z = z;
                entry.HasPosition = true;
            }

            _innerSink?.SetPosition(id, x, y, z);
        }

        /// <summary>Forwards the facing to the inner sink; the overlay does not use it.</summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="facingBrad">Wire facing in biased binary radians.</param>
        public void SetFacing(string id, uint facingBrad) => _innerSink?.SetFacing(id, facingBrad);

        /// <summary>
        /// Forwards the pose to the inner view when it implements <see cref="IEntityPoseView"/>;
        /// the overlay tracks nothing from it.
        /// </summary>
        /// <param name="id">The server entity id.</param>
        /// <param name="facingBrad">Wire facing; zero means not sent.</param>
        /// <param name="action">The entity's action; <see cref="EntityAction.Unspecified"/> means not sent.</param>
        /// <param name="actionSeq">The action's retrigger counter; zero means not sent.</param>
        public void SetPose(string id, uint facingBrad, EntityAction action, uint actionSeq) =>
            _innerPose?.SetPose(id, facingBrad, action, actionSeq);

        /// <summary>Forgets the id, then forwards to the inner sink.</summary>
        /// <param name="id">The server entity id.</param>
        public void Remove(string id)
        {
            if (id != null)
            {
                _entries.Remove(id);
            }

            _innerSink?.Remove(id);
        }
    }
}
