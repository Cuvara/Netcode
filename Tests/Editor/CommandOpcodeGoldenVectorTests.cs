using System.Collections.Generic;
using System.IO;
using Cuvara.Netcode.Commands;
using Cuvara.Netcode.Json;
using NUnit.Framework;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// Conformance gate for <c>command_opcodes.json</c> (added in sgl-v0.13.0): the customer opcode
    /// ranges of ADR-36, replayed against <see cref="CustomCommandRange"/>, the client's local mirror
    /// of the <c>GameplayOpcodes</c> customer ranges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Replayed here: every <c>kind = "range"</c> case, asserting <c>expectedIsCustomerRequest</c>
    /// against <see cref="CustomCommandRange.IsCustomerRequest"/> and <c>expectedIsCustomerPush</c>
    /// against <see cref="CustomCommandRange.IsCustomerPush"/>. The ranges are mirrored as local
    /// constants on purpose (the package does not depend on an sgl version that has them), so this
    /// file is what turns a drift between the two copies into a red test.
    /// </para>
    /// <para>
    /// Server-only, on purpose: <c>kind = "push"</c> cases (the <c>CommandReply</c> push buffer guard:
    /// <c>pushBufferLength</c>, <c>maxPushes</c>, <c>priorPushes</c>, <c>priorPayloadLength</c>,
    /// <c>pushOpcode</c>, <c>payloadLength</c>, <c>expectedAccepted</c>, <c>expectedPushCount</c>)
    /// and the <c>expectedIsKnownRequest</c> / <c>expectedIsKnownPush</c> fields of range cases
    /// (the platform's own opcode table). The client builds no <c>CommandReply</c> and does not
    /// validate platform opcodes, so a client-side replay would test nothing the client ships.
    /// </para>
    /// <para>
    /// Unity-free, like <see cref="ClientExecutedGoldenVectorTests"/>, so the headless project compiles
    /// it too; it reads the file with the package's own <see cref="JsonParser"/> and finds the vector
    /// directory the same way.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class CommandOpcodeGoldenVectorTests
    {
        private const string VectorFile = "command_opcodes.json";
        private const string RangeKind = "range";
        private const string PushKind = "push";

        private static IReadOnlyList<JsonValue> Load()
        {
            var path = Path.Combine(ClientExecutedGoldenVectorTests.VectorDirectory(), VectorFile);
            var cases = JsonParser.Parse(File.ReadAllText(path)).GetArray("cases");
            if (cases.Count == 0)
            {
                throw new InvalidDataException(VectorFile + " produced no cases");
            }

            return cases;
        }

        private static IEnumerable<TestCaseData> RangeCases()
        {
            foreach (var c in Load())
            {
                // An unknown kind is not filtered here: KindsAreRangeOrPush fails on it, and a
                // case that is silently skipped would be a replay that quietly stops covering it.
                if (c.GetString("kind") == RangeKind)
                {
                    yield return new TestCaseData(c).SetName("command_opcodes." + c.GetString("name"));
                }
            }
        }

        [TestCaseSource(nameof(RangeCases))]
        public void Range(JsonValue c)
        {
            var name = c.GetString("name");
            Assert.IsTrue(c.TryGetMember("opcode", out _), name + ": opcode is missing");
            Assert.IsTrue(c.TryGetMember("expectedIsCustomerRequest", out _), name + ": expectedIsCustomerRequest is missing");
            Assert.IsTrue(c.TryGetMember("expectedIsCustomerPush", out _), name + ": expectedIsCustomerPush is missing");

            // opcode is a uint32 on the wire; the case with 4294967295 is the top of that range.
            var opcode = c.GetUInt("opcode");

            Assert.AreEqual(
                c.GetBool("expectedIsCustomerRequest"), CustomCommandRange.IsCustomerRequest(opcode),
                $"{name}: IsCustomerRequest({opcode})");
            Assert.AreEqual(
                c.GetBool("expectedIsCustomerPush"), CustomCommandRange.IsCustomerPush(opcode),
                $"{name}: IsCustomerPush({opcode})");
        }

        [Test]
        public void FileHasAtLeastOneRangeCase()
        {
            var ranges = 0;
            foreach (var c in Load())
            {
                if (c.GetString("kind") == RangeKind)
                {
                    ranges++;
                }
            }

            Assert.Greater(ranges, 0, VectorFile + " has no kind=range case, so the client replay would pass vacuously");
        }

        [Test]
        public void EveryCaseKindIsRangeOrPush()
        {
            foreach (var c in Load())
            {
                var kind = c.GetString("kind");
                Assert.IsTrue(
                    kind == RangeKind || kind == PushKind,
                    $"{VectorFile}: case '{c.GetString("name")}' has kind '{kind}'; the client replays 'range' and states 'push' as server-only, so a new kind needs a decision");
            }
        }
    }
}
