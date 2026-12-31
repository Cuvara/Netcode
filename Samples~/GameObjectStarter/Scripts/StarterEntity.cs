using Cuvara.Netcode.GameObjects.Entities;
using Cuvara.Netcode.Snapshot;
using UnityEngine;
using GameEventType = Cuvara.Netcode.Protocol.Messages.GameEventType;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// The sample's <see cref="NetworkEntity"/>: the component on every player and mob prefab. It
    /// shows the two ways a game reacts to the network on its own view: override a hook, or read
    /// the replicated state.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="OnSpawned"/> tints the local player. <see cref="OnGameEvent"/> flashes the view
    /// when it is the target of damage or healing. <c>NetworkEntityViews</c> calls these hooks; the
    /// sample never looks the entity up by a Unity object id. Identity is <see cref="NetworkEntity.Id"/>,
    /// the server entity id.
    /// </para>
    /// <para>
    /// The floating damage numbers are not drawn here. <see cref="StarterWorldView"/> subscribes to
    /// <see cref="NetworkEntity.GameEventReceived"/> for every spawned entity, which is the
    /// event-based alternative to this override.
    /// </para>
    /// </remarks>
    public sealed class StarterEntity : NetworkEntity
    {
        private const float FlashSeconds = 0.15f;

        [SerializeField]
        private Color localColor = new Color(0.3f, 0.9f, 0.4f);

        [SerializeField]
        private Color hitColor = Color.white;

        [SerializeField]
        private Color healColor = new Color(0.4f, 1f, 0.6f);

        private StarterPrimitiveVisual _visual;
        private float _flashUntil;
        private bool _flashing;

        private StarterPrimitiveVisual Visual
        {
            get
            {
                if (_visual == null)
                {
                    TryGetComponent(out _visual);
                }

                return _visual;
            }
        }

        /// <inheritdoc />
        protected override void OnSpawned()
        {
            _flashing = false;
            ApplyRestingColor();
        }

        /// <inheritdoc />
        protected override void OnGameEvent(ResolvedGameEvent gameEvent, GameEventRole role)
        {
            if (role != GameEventRole.Target || Visual == null)
            {
                return;
            }

            if (gameEvent.Type == GameEventType.Damage)
            {
                Flash(hitColor);
            }
            else if (gameEvent.Type == GameEventType.Heal)
            {
                Flash(healColor);
            }
        }

        /// <inheritdoc />
        protected override void OnDespawned() => _flashing = false;

        private void Update()
        {
            if (_flashing && Time.unscaledTime >= _flashUntil)
            {
                _flashing = false;
                ApplyRestingColor();
            }
        }

        private void Flash(Color color)
        {
            _flashing = true;
            _flashUntil = Time.unscaledTime + FlashSeconds;
            Visual.SetColor(color);
        }

        private void ApplyRestingColor()
        {
            var visual = Visual;
            if (visual != null)
            {
                visual.SetColor(IsLocal ? localColor : visual.BaseColor);
            }
        }
    }
}
