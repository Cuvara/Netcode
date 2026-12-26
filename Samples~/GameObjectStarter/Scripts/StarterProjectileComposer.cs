using System;
using Cuvara.Netcode.Prediction;
using Cuvara.Netcode.Presentation;
using Cuvara.Netcode.Protocol.Messages;
using Shared.GameLogic.Components;
using UnityEngine;

namespace Samples.GameObjectStarter
{
    /// <summary>
    /// The sample's <see cref="IInputComposer"/>: when the cast key was pressed, it starts a
    /// predicted projectile and puts the ability, the aim point and the projectile's
    /// <c>spawn_seq</c> on the input that is about to be sent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One input, one prediction.</b> <see cref="ProjectilePredictor.Fire"/> returns the
    /// <c>spawn_seq</c>; the same number goes on <see cref="InputMessage.SpawnSeq"/>. The server
    /// echoes it on the projectile entity it spawns (to this client only), and the predictor
    /// hands the drawn shot over to that entity.
    /// </para>
    /// <para>
    /// <b>Same launch rule as the server.</b> The server launches from the caster's feet plus a
    /// launch height and aims at the aim point plus the same height. The sample mirrors that, so
    /// the predicted path and the server's path agree except for the origin: the server uses its
    /// authoritative position and the client its predicted one.
    /// </para>
    /// <para>
    /// The ability id, speed, radius and range must match the server's content
    /// (<c>backend/content/abilities.json</c>). The defaults are that file's placeholder
    /// "Fire Bolt" (id 4). A cast the server refuses (cooldown, wrong id) gets no entity, and the
    /// prediction ends as Unconfirmed after one second.
    /// </para>
    /// </remarks>
    public sealed class StarterProjectileComposer : IInputComposer
    {
        /// <summary>Height above the feet a projectile launches from. Mirrors the server's placeholder constant.</summary>
        public const float LaunchHeight = 1f;

        private readonly Func<ProjectilePredictor> _projectiles;
        private readonly Func<Vec3?> _origin;
        private readonly Func<Vector2> _aimDirection;

        /// <param name="projectiles">The current session's projectile predictor, or null before a session.</param>
        /// <param name="origin">The local player's feet position in wire space, or null when unknown.</param>
        /// <param name="aimDirection">Unit direction to fire in, in wire axes.</param>
        public StarterProjectileComposer(Func<ProjectilePredictor> projectiles, Func<Vec3?> origin, Func<Vector2> aimDirection)
        {
            _projectiles = projectiles ?? throw new ArgumentNullException(nameof(projectiles));
            _origin = origin ?? throw new ArgumentNullException(nameof(origin));
            _aimDirection = aimDirection ?? throw new ArgumentNullException(nameof(aimDirection));
        }

        /// <summary>Content id of the projectile ability.</summary>
        public uint AbilityId { get; set; } = 4;

        /// <summary>Projectile speed in units per second.</summary>
        public float Speed { get; set; } = 20f;

        /// <summary>Projectile sphere radius.</summary>
        public float Radius { get; set; } = 0.3f;

        /// <summary>Projectile range in units.</summary>
        public float Range { get; set; } = 25f;

        /// <summary>Casts sent so far.</summary>
        public int CastsSent { get; private set; }

        /// <inheritdoc />
        public void Compose(InputMessage message, bool castPressed)
        {
            if (!castPressed || AbilityId == 0)
            {
                return;
            }

            var projectiles = _projectiles();
            var feet = _origin();
            if (projectiles == null || !feet.HasValue)
            {
                return;
            }

            var direction = _aimDirection();
            var f = feet.Value;
            var aimX = f.X + direction.x * Range;
            var aimY = f.Y + direction.y * Range;

            // Launch and aim heights as the server computes them (feet + LaunchHeight); the aim
            // point on the wire is the surface point, without the height.
            var origin = new Vec3(f.X, f.Y, f.Z + LaunchHeight);
            var aimPoint = new Vec3(aimX, aimY, f.Z + LaunchHeight);
            var spawnSeq = projectiles.Fire(origin, aimPoint, Speed, Radius, Range);
            if (spawnSeq == 0u)
            {
                return;
            }

            message.AbilityId = AbilityId;
            message.AimX = aimX;
            message.AimY = aimY;
            message.AimZ = f.Z;
            message.SpawnSeq = spawnSeq;
            CastsSent++;
        }
    }
}
