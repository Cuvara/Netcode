using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// Fails when the pinned Shared.GameLogic ships a golden vector file that no Netcode test
    /// accounts for, so a future sgl tag that adds a file turns CI red instead of going unreplayed.
    /// </summary>
    /// <remarks>
    /// Every <c>*.json</c> in the vector directory must be either in <see cref="Replayed"/> (a Netcode
    /// test replays it) or in <see cref="ServerOnly"/> (with the reason the client has nothing to
    /// replay). The lists are explicit on purpose: adding a file to one of them is the decision this
    /// test forces. The inverse is checked too: a listed file that the pin no longer ships fails,
    /// so the lists cannot rot. The vector directory is the one <see cref="ClientExecutedGoldenVectorTests"/>
    /// resolves (the package manager in the Editor, the <c>SglGoldenVectors</c> assembly metadata
    /// headless). The lists describe the whole suite, so they are the same in both runners even
    /// where a given runner compiles only some of the replaying fixtures.
    /// </remarks>
    [TestFixture]
    public sealed class GoldenVectorInventoryTests
    {
        /// <summary>Vector file to the Netcode fixture that replays it.</summary>
        private static readonly Dictionary<string, string> Replayed = new Dictionary<string, string>
        {
            { "vec2.json", "GoldenVectorTests" },
            { "movement.json", "GoldenVectorTests" },
            { "combat.json", "GoldenVectorTests" },
            { "validation.json", "GoldenVectorTests" },
            { "motor3d.json", "ClientExecutedGoldenVectorTests" },
            { "projectile.json", "ClientExecutedGoldenVectorTests" },
            { "snapshot_merger.json", "ClientExecutedGoldenVectorTests" },
            { "command_opcodes.json", "CommandOpcodeGoldenVectorTests" },
        };

        /// <summary>Vector file to the reason the client does not replay it.</summary>
        private static readonly Dictionary<string, string> ServerOnly = new Dictionary<string, string>
        {
            { "aoi.json", "interest management runs on the server only" },
            { "hitbox_rewind.json", "lag-compensated hit tests run on the server only" },
            { "custom_fields.json", "server content validation; the client never validates content" },
        };

        private static string[] Shipped() =>
            Directory.GetFiles(ClientExecutedGoldenVectorTests.VectorDirectory(), "*.json")
                .Select(Path.GetFileName)
                .OrderBy(f => f, System.StringComparer.Ordinal)
                .ToArray();

        [Test]
        public void EveryShippedVectorFileIsReplayedOrServerOnly()
        {
            var unaccounted = Shipped()
                .Where(f => !Replayed.ContainsKey(f) && !ServerOnly.ContainsKey(f))
                .ToArray();

            Assert.IsEmpty(
                unaccounted,
                "golden vector file(s) shipped by the pinned Shared.GameLogic that no Netcode test replays: "
                + string.Join(", ", unaccounted)
                + ". Add a replay and list the file in Replayed, or list it in ServerOnly with the reason.");
        }

        [Test]
        public void EveryListedVectorFileIsShipped()
        {
            var shipped = new HashSet<string>(Shipped());
            var missing = Replayed.Keys.Concat(ServerOnly.Keys).Where(f => !shipped.Contains(f)).ToArray();

            Assert.IsEmpty(
                missing,
                "file(s) listed in the inventory but absent from the pinned Shared.GameLogic GoldenVectors: "
                + string.Join(", ", missing));
        }

        [Test]
        public void NoFileIsBothReplayedAndServerOnly()
        {
            Assert.IsEmpty(Replayed.Keys.Intersect(ServerOnly.Keys).ToArray());
        }

        [Test]
        public void EveryServerOnlyFileStatesItsReason()
        {
            foreach (var entry in ServerOnly)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(entry.Value), entry.Key + " is server-only without a reason");
            }
        }
    }
}
