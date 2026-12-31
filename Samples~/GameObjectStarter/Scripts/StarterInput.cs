using System.Collections.Generic;
using Cuvara.Netcode.Presentation;
using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// The sample's <see cref="IGameplayInput"/>: WASD or the arrow keys move, Space jumps and F
    /// fires a projectile. <c>NetworkInputSender</c> hands it to the presenter, which samples
    /// it inside the frame order, so this class only reports keys.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Keys come from IMGUI key events, which <see cref="GameObjectStarterClient"/> forwards from
    /// its <c>OnGUI</c>. That works whether the project's Active Input Handling is the legacy Input
    /// Manager, the Input System package or both, without this sample referencing the Input
    /// System. The legacy API is read only where it is compiled in.
    /// </para>
    /// <para>
    /// A press is latched until it is read once, so a tap shorter than the input send interval is
    /// not lost. Operating-system key repeat does not latch a second press, because a key that is
    /// already held is not a new press.
    /// </para>
    /// </remarks>
    public sealed class StarterInput : IGameplayInput
    {
        private readonly HashSet<KeyCode> _held = new HashSet<KeyCode>();
        private bool _jumpLatched;
        private bool _castLatched;

        /// <summary>The last non-zero move direction, in wire axes (x right, y up the screen). Starts at +y.</summary>
        public Vector2 LastMoveDirection { get; private set; } = Vector2.up;

        /// <summary>Records a key press from an IMGUI <c>KeyDown</c> event.</summary>
        public void KeyDown(KeyCode key)
        {
            if (key == KeyCode.None || !_held.Add(key))
            {
                return;
            }

            if (key == KeyCode.Space)
            {
                _jumpLatched = true;
            }
            else if (key == KeyCode.F)
            {
                _castLatched = true;
            }
        }

        /// <summary>Records a key release from an IMGUI <c>KeyUp</c> event.</summary>
        public void KeyUp(KeyCode key) => _held.Remove(key);

        /// <summary>Drops every held key, for example when the window loses focus.</summary>
        public void Clear()
        {
            _held.Clear();
            _jumpLatched = false;
            _castLatched = false;
        }

        /// <inheritdoc />
        public void ReadMove(out float moveX, out float moveY)
        {
            moveX = (IsHeld(KeyCode.D, KeyCode.RightArrow) ? 1f : 0f) - (IsHeld(KeyCode.A, KeyCode.LeftArrow) ? 1f : 0f);
            moveY = (IsHeld(KeyCode.W, KeyCode.UpArrow) ? 1f : 0f) - (IsHeld(KeyCode.S, KeyCode.DownArrow) ? 1f : 0f);

            // Normalise so a diagonal is not faster than a straight line.
            var magnitude = Mathf.Sqrt(moveX * moveX + moveY * moveY);
            if (magnitude > 1f)
            {
                moveX /= magnitude;
                moveY /= magnitude;
                magnitude = 1f;
            }

            if (magnitude > 0f)
            {
                LastMoveDirection = new Vector2(moveX / magnitude, moveY / magnitude);
            }
        }

        /// <inheritdoc />
        public bool JumpPressed()
        {
            var pressed = _jumpLatched;
#if ENABLE_LEGACY_INPUT_MANAGER
            pressed |= Input.GetKeyDown(KeyCode.Space);
#endif
            _jumpLatched = false;
            return pressed;
        }

        /// <inheritdoc />
        public bool CastPressed()
        {
            var pressed = _castLatched;
#if ENABLE_LEGACY_INPUT_MANAGER
            pressed |= Input.GetKeyDown(KeyCode.F);
#endif
            _castLatched = false;
            return pressed;
        }

        private bool IsHeld(KeyCode a, KeyCode b)
        {
            var held = _held.Contains(a) || _held.Contains(b);
#if ENABLE_LEGACY_INPUT_MANAGER
            held |= Input.GetKey(a) || Input.GetKey(b);
#endif
            return held;
        }
    }
}
