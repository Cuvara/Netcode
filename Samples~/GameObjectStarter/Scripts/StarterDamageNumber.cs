using System;
using Cuvara.Netcode.GameObjects.Pooling;
using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// One floating damage or heal number. The component on the DamageNumber prefab:
    /// <see cref="StarterWorldView"/> takes one from the view pool for each damage or heal event a
    /// spawned entity receives, and the number hands itself back when its lifetime ends.
    /// </summary>
    /// <remarks>
    /// A number is an occurrence, not state: it comes from a game event
    /// (<c>GameEventRouter</c>), never from an HP difference between two snapshots. A hit and a heal
    /// in the same tick net out in HP, but they are still two numbers.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class StarterDamageNumber : MonoBehaviour, IPooledViewReset
    {
        [SerializeField]
        private float lifetime = 1.0f;

        [SerializeField]
        private float riseSpeed = 1.5f;

        [SerializeField]
        private int fontSize = 18;

        private Camera _camera;
        private Action<GameObject> _finished;
        private string _text = string.Empty;
        private Color _color = Color.white;
        private float _age;
        private bool _running;
        private GUIStyle _style;

        /// <summary>
        /// Starts the number. <paramref name="finished"/> is called once, with this object, when
        /// the lifetime ends; the caller returns the object to its pool there.
        /// </summary>
        public void Show(Camera targetCamera, string text, Color color, Action<GameObject> finished)
        {
            _camera = targetCamera;
            _text = text ?? string.Empty;
            _color = color;
            _finished = finished;
            _age = 0f;
            _running = true;
        }

        /// <inheritdoc />
        public void OnAcquiredFromPool()
        {
        }

        /// <inheritdoc />
        public void OnReturnedToPool()
        {
            _running = false;
            _finished = null;
            _camera = null;
            _text = string.Empty;
        }

        private void Update()
        {
            if (!_running)
            {
                return;
            }

            var dt = Time.unscaledDeltaTime;
            _age += dt;
            transform.position += Vector3.up * (riseSpeed * dt);

            if (_age >= lifetime)
            {
                _running = false;
                var finished = _finished;
                _finished = null;
                finished?.Invoke(gameObject);
            }
        }

        private void OnGUI()
        {
            if (!_running || Event.current.type != EventType.Repaint)
            {
                return;
            }

            var cam = _camera != null ? _camera : Camera.main;
            if (cam == null)
            {
                return;
            }

            var screen = cam.WorldToScreenPoint(transform.position);
            if (screen.z <= 0f)
            {
                return;
            }

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = fontSize,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = false,
                };
            }

            // Fade out over the second half of the lifetime.
            var fade = Mathf.Clamp01(2f - 2f * _age / Mathf.Max(0.01f, lifetime));
            _style.normal.textColor = new Color(_color.r, _color.g, _color.b, _color.a * fade);
            GUI.Label(new Rect(screen.x - 40f, Screen.height - screen.y - 12f, 80f, 24f), _text, _style);
        }
    }
}
