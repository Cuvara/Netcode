using Cuvara.Netcode.GameObjects.Pooling;
using Cuvara.Netcode.Presentation.Overlay;
using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// A name plate and health bar for one entity, drawn at the screen point the
    /// <see cref="OverlayAnchorProvider"/> computed for it. The component on the Nameplate prefab;
    /// <see cref="StarterWorldView"/> takes one from the view pool per spawned entity and returns it
    /// on despawn.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It never projects anything itself. <c>OverlayAnchorDriver</c> refreshes the provider in
    /// <c>LateUpdate</c>, after <c>CameraFollowRig</c> moved the camera, and this draws in
    /// <c>OnGUI</c>, which runs after both.
    /// </para>
    /// <para>
    /// Anchor coordinates are Unity screen space (origin bottom left); IMGUI's origin is top left,
    /// so the y axis is flipped here. A real game would draw these with UI Toolkit or a canvas.
    /// </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class StarterNameplate : MonoBehaviour, IPooledViewReset
    {
        [SerializeField]
        private float width = 90f;

        [SerializeField]
        private float barHeight = 6f;

        [SerializeField]
        private int fontSize = 12;

        [SerializeField]
        private Color barColor = new Color(0.85f, 0.2f, 0.2f);

        [SerializeField]
        private Color localBarColor = new Color(0.3f, 0.9f, 0.4f);

        private OverlayAnchorProvider _provider;
        private string _id;
        private string _label = string.Empty;
        private GUIStyle _style;

        /// <summary>The server entity id this plate follows; null while pooled.</summary>
        public string EntityId => _id;

        /// <summary>Starts following <paramref name="id"/>'s anchor in <paramref name="provider"/>.</summary>
        public void Bind(OverlayAnchorProvider provider, string id, string label)
        {
            _provider = provider;
            _id = id;
            _label = label ?? string.Empty;
        }

        /// <inheritdoc />
        public void OnAcquiredFromPool()
        {
        }

        /// <inheritdoc />
        public void OnReturnedToPool()
        {
            _provider = null;
            _id = null;
            _label = string.Empty;
        }

        private void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || _provider == null || _id == null)
            {
                return;
            }

            if (!_provider.TryGetAnchor(_id, out var anchor) || !anchor.OnScreen)
            {
                return;
            }

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = fontSize,
                    alignment = TextAnchor.LowerCenter,
                    wordWrap = false,
                };
                _style.normal.textColor = Color.white;
            }

            var x = anchor.ScreenX - width * 0.5f;
            var y = Screen.height - anchor.ScreenY;

            GUI.Label(new Rect(x, y - barHeight - 20f, width, 18f), _label, _style);

            var previous = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(x, y - barHeight, width, barHeight), Texture2D.whiteTexture);
            GUI.color = anchor.IsLocal ? localBarColor : barColor;
            GUI.DrawTexture(new Rect(x, y - barHeight, width * anchor.HealthFraction, barHeight), Texture2D.whiteTexture);
            GUI.color = previous;
        }
    }
}
