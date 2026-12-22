using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Cuvara.Netcode.Client;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>Reference-only profile configuration and runtime resolution contracts.</summary>
    public sealed class ConnectionProfileTests
    {
        private sealed class FakeSource : IServerKeySource
        {
            private readonly string value;
            private readonly bool succeeds;

            public FakeSource(string value = null, bool succeeds = true)
            {
                this.value = value;
                this.succeeds = succeeds;
            }

            public bool TryResolve(string name, out string result)
            {
                result = value;
                return succeeds;
            }
        }

        private sealed class UnsafeTestType
        {
            public string apiToken = null;
        }

        [Test]
        public void DefaultsContainOnlyReferenceConfiguration()
        {
            var profile = new ConnectionProfileData();

            Assert.AreEqual(ConnectionProfileData.CurrentSchemaVersion, profile.schemaVersion);
            Assert.AreEqual("127.0.0.1", profile.gatewayHost);
            Assert.AreEqual(8000, profile.gatewayPort);
            Assert.IsFalse(profile.gatewayUseTls);
            Assert.AreEqual(string.Empty, profile.gatewayTlsPinnedCertificatePem);
            Assert.AreEqual(string.Empty, profile.gatewayTlsTargetHost);
            Assert.IsFalse(profile.requireSealedSession);
            Assert.IsFalse(profile.requireServerIdentity);
            Assert.AreEqual("http", profile.nakamaScheme);
            Assert.AreEqual("127.0.0.1", profile.nakamaHost);
            Assert.AreEqual(7350, profile.nakamaPort);
            Assert.AreEqual(string.Empty, profile.nakamaServerKeyRef);
            Assert.AreEqual(string.Empty, profile.tenantId);
            Assert.AreEqual(string.Empty, profile.stackId);
        }

        [Test]
        public void SchemaVersionSupportIsBounded()
        {
            var profile = new ConnectionProfileData();
            Assert.AreEqual(1, ConnectionProfileData.CurrentSchemaVersion);
            profile.schemaVersion = 0;
            Assert.IsFalse(profile.IsSchemaSupported);
            profile.schemaVersion = ConnectionProfileData.CurrentSchemaVersion;
            Assert.IsTrue(profile.IsSchemaSupported);
            profile.schemaVersion = ConnectionProfileData.CurrentSchemaVersion + 1;
            Assert.IsFalse(profile.IsSchemaSupported);
        }

        [Test]
        public void DisabledGatewayTlsReturnsNull()
        {
            Assert.IsNull(new ConnectionProfileData().BuildGatewayTlsOptions());
        }

        [Test]
        public void GatewayTlsWithoutPemUsesPlatformTrustAndTargetHost()
        {
            var options = new ConnectionProfileData
            {
                gatewayUseTls = true,
                gatewayTlsTargetHost = "gateway.example.test"
            }.BuildGatewayTlsOptions();

            Assert.IsNotNull(options);
            Assert.IsNull(options.PinnedCertificate);
            Assert.AreEqual("gateway.example.test", options.TargetHost);
        }

        [Test]
        public void GatewayTlsDecodesPublicPem()
        {
            var options = new ConnectionProfileData
            {
                gatewayUseTls = true,
                gatewayTlsPinnedCertificatePem = Pem(new byte[] { 1, 2, 3, 4 })
            }.BuildGatewayTlsOptions();

            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4 }, options.PinnedCertificate);
        }

        [Test]
        public void GatewayTlsRejectsBadPem()
        {
            var profile = new ConnectionProfileData
            {
                gatewayUseTls = true,
                gatewayTlsPinnedCertificatePem = "bad pem"
            };

            Assert.Throws<ArgumentException>(() => profile.BuildGatewayTlsOptions());
        }

        [TestCase("", true)]
        [TestCase("NAKAMA_SERVER_KEY", true)]
        [TestCase("Nakama_Key-1.x", true)]
        [TestCase("bad name", false)]
        [TestCase("bad=name", false)]
        [TestCase("bad/name", false)]
        [TestCase("bad+name", false)]
        [TestCase("YWJjZA==", false)]
        [TestCase("valid\n", false)]
        public void KeyReferenceNamesAcceptOnlyNames(string name, bool valid)
        {
            Assert.AreEqual(valid, ConnectionProfileData.IsValidKeyReferenceName(name));
        }

        [Test]
        public void KeyReferenceNamesRejectMoreThan128Characters()
        {
            Assert.IsFalse(ConnectionProfileData.IsValidKeyReferenceName(new string('A', 129)));
        }

        [Test]
        public void EmptyReferenceDoesNotResolveAValue()
        {
            Assert.IsNull(new ConnectionProfileData().ResolveNakamaServerKey(new FakeSource("value")));
        }

        [Test]
        public void MissingReferenceReturnsNull()
        {
            var profile = new ConnectionProfileData { nakamaServerKeyRef = "MISSING" };
            Assert.IsNull(profile.ResolveNakamaServerKey(new FakeSource()));
            Assert.IsNull(profile.ResolveNakamaServerKey(null));
        }

        [Test]
        public void InvalidReferenceThrows()
        {
            var profile = new ConnectionProfileData { nakamaServerKeyRef = "bad/name" };
            Assert.Throws<ArgumentException>(() => profile.ResolveNakamaServerKey(new FakeSource()));
        }

        [Test]
        public void ReferenceResolvesThroughRuntimeSource()
        {
            var profile = new ConnectionProfileData { nakamaServerKeyRef = "KNOWN" };
            Assert.AreEqual("resolved", profile.ResolveNakamaServerKey(new FakeSource("resolved")));
        }

        [TestCase("A", "x")]
        [TestCase("B", "y")]
        public void CommandLineSourceParsesSupportedForms(string name, string expected)
        {
            var source = new CommandLineServerKeySource(new[] { "app", "--A=x", "-B", "y" });
            Assert.IsTrue(source.TryResolve(name, out var value));
            Assert.AreEqual(expected, value);
        }

        [Test]
        public void CommandLineSourceRejectsMissingAndPrefixMatches()
        {
            var source = new CommandLineServerKeySource(new[] { "--AB=wrong" });
            Assert.IsFalse(source.TryResolve("A", out _));
            Assert.IsFalse(source.TryResolve("MISSING", out _));
        }

        [Test]
        public void EnvironmentSourceReadsNamedVariable()
        {
            var name = "CUVARA_NETCODE_TEST_" + Guid.NewGuid().ToString("N");
            try
            {
                Environment.SetEnvironmentVariable(name, "environment-value");
                Assert.IsTrue(new EnvironmentServerKeySource().TryResolve(name, out var value));
                Assert.AreEqual("environment-value", value);
            }
            finally
            {
                Environment.SetEnvironmentVariable(name, null);
            }
        }

        [Test]
        public void CompositeSourceSkipsEmptyAndFailedSourcesAndUsesFirstValue()
        {
            var source = new CompositeServerKeySource(
                null, new FakeSource("ignored", false), new FakeSource(""),
                new FakeSource("first"), new FakeSource("second"));

            Assert.IsTrue(source.TryResolve("name", out var value));
            Assert.AreEqual("first", value);
        }

        [Test]
        public void SerializedFieldGuardRejectsSecretLookingNames()
        {
            AssertSerializedFieldsAreSafe(typeof(ConnectionProfileData));
        }

        [Test]
        public void SerializedFieldGuardIsProvenToFail()
        {
            var error = Assert.Throws<AssertionException>(
                () => AssertSerializedFieldsAreSafe(typeof(UnsafeTestType)));
            StringAssert.Contains("apiToken", error.Message);
        }

        private static void AssertSerializedFieldsAreSafe(Type type)
        {
            var fields = type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(field => field.IsPublic || field.GetCustomAttributes(false)
                    .Any(attribute => attribute.GetType().Name == "SerializeField"));
            var referenceFound = false;
            foreach (var field in fields)
            {
                if (type == typeof(ConnectionProfileData) && field.Name == "nakamaServerKeyRef")
                {
                    referenceFound = true;
                    Assert.AreEqual(typeof(string), field.FieldType);
                    Assert.IsTrue(ConnectionProfileData.IsValidKeyReferenceName(
                        (string)field.GetValue(new ConnectionProfileData())));
                    continue;
                }

                if (Regex.IsMatch(field.Name, "token|secret|password|key", RegexOptions.IgnoreCase))
                {
                    Assert.Fail("Serialized field name looks like a secret: " + type.Name + "." + field.Name);
                }
            }

            if (type == typeof(ConnectionProfileData))
            {
                Assert.IsTrue(referenceFound, "nakamaServerKeyRef must be present");
            }
        }

        private static string Pem(byte[] bytes)
        {
            return "-----BEGIN CERTIFICATE-----\n" + Convert.ToBase64String(bytes)
                + "\n-----END CERTIFICATE-----";
        }

#if UNITY_5_3_OR_NEWER
        private static ConnectionProfileData MappedProfile()
        {
            return new ConnectionProfileData
            {
                gatewayHost = "gateway",
                gatewayPort = 9000,
                gatewayUseTls = true,
                gatewayTlsPinnedCertificatePem = Pem(new byte[] { 5, 6 }),
                gatewayTlsTargetHost = "tls-host",
                requireSealedSession = true,
                requireServerIdentity = true
            };
        }

        private static void AssertMappedSettings(ConnectionProfileData profile, NetworkSettings settings)
        {
            Assert.AreEqual(profile.gatewayHost, settings.GatewayHost);
            Assert.AreEqual(profile.gatewayPort, settings.GatewayPort);
            Assert.AreEqual(profile.gatewayUseTls, settings.GatewayUseTls);
            CollectionAssert.AreEqual(new byte[] { 5, 6 }, settings.GatewayTlsPinnedCertificate);
            Assert.AreEqual(profile.gatewayTlsTargetHost, settings.GatewayTlsTargetHost);
            Assert.AreEqual(profile.requireSealedSession, settings.RequireSealedSession);
            Assert.AreEqual(profile.requireServerIdentity, settings.RequireServerIdentity);
            var expectedTls = profile.BuildGatewayTlsOptions();
            var actualTls = settings.BuildGatewayTlsOptions();
            Assert.AreEqual(expectedTls.TargetHost, actualTls.TargetHost);
            CollectionAssert.AreEqual(expectedTls.PinnedCertificate, actualTls.PinnedCertificate);
        }

        [Test]
        public void ApplyProfileMapsFieldsAndPreservesTransportAndTiming()
        {
            var profile = MappedProfile();
            var settings = new NetworkSettings
            {
                TransportKey = "keep",
                ConnectTimeout = TimeSpan.FromSeconds(42)
            };

            Assert.AreSame(settings, settings.ApplyProfile(profile));
            AssertMappedSettings(profile, settings);
            Assert.AreEqual("keep", settings.TransportKey);
            Assert.AreEqual(TimeSpan.FromSeconds(42), settings.ConnectTimeout);
        }

        [Test]
        public void FromProfileCreatesMappedSettings()
        {
            var profile = MappedProfile();
            var settings = NetworkSettings.FromProfile(profile);

            AssertMappedSettings(profile, settings);
            Assert.AreNotSame(settings, NetworkSettings.FromProfile(profile));
        }

        [Test]
        public void ApplyProfileRejectsNullAndUnsupportedSchema()
        {
            var settings = new NetworkSettings();
            Assert.Throws<ArgumentNullException>(() => settings.ApplyProfile(null));
            var error = Assert.Throws<ArgumentException>(() => settings.ApplyProfile(
                new ConnectionProfileData { schemaVersion = 2 }));
            StringAssert.Contains("2", error.Message);
            StringAssert.Contains("1", error.Message);
        }

        [Test]
        public void ConnectionProfileAssetHasDefaultsAndSafeSerializedFields()
        {
            var asset = UnityEngine.ScriptableObject.CreateInstance<ConnectionProfile>();
            try
            {
                Assert.IsNotNull(asset.Data);
                Assert.AreEqual("127.0.0.1", asset.Data.gatewayHost);
                AssertSerializedFieldsAreSafe(typeof(ConnectionProfile));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(asset);
            }
        }
#endif
    }
}

