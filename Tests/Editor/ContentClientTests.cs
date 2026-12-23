using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using Cuvara.Netcode.Content;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using Shared.GameLogic.Content;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.Tests.Editor
{
    /// <summary>
    /// The client content pipeline: <see cref="ContentClient"/>,
    /// <see cref="ContentJsonReader"/> and <see cref="ContentReadyEvent"/>, driven against a
    /// loopback HTTP server that plays the game server's <c>/content</c> endpoint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why a real HTTP server.</b> <see cref="ContentClient.FetchAsync"/> reads the hash
    /// from <c>X-Content-Hash</c> or <c>ETag</c>, sends <c>?hash=</c>, and has to cope with
    /// <c>UnityWebRequest</c> reporting a 304 as an exception on some Unity versions. A fake
    /// that replaced <c>UnityWebRequest</c> would test none of that, so the fake sits behind
    /// the socket instead and the runtime code stays unchanged.
    /// </para>
    /// <para>
    /// <b>Waiting.</b> UniTask is pumped by the editor update in EditMode, so the fetch
    /// tests are <c>[UnityTest]</c> coroutines that start the task and poll a flag against a
    /// wall-clock deadline. No UniTask delay and no <c>Time</c>-based wait: those never
    /// complete in the install-probe projects, where <c>Time</c> does not advance.
    /// </para>
    /// <para>
    /// <b>Hermetic.</b> The client caches in <see cref="PlayerPrefs"/> under
    /// <c>content.json</c> and <c>content.hash</c>. Each test starts with both keys empty and
    /// puts a developer's own values back afterwards.
    /// </para>
    /// </remarks>
    [TestFixture]
    public sealed class ContentClientTests
    {
        private const string CachedJsonKey = "content.json";
        private const string CachedHashKey = "content.hash";

        private const string FirstHash = "hash-one";
        private const int ValidFixtureItemCount = 7;
        private const int AlternateFixtureItemCount = 2;

        // ── environment ──────────────────────────────────────────────────

        private InsecureHttpOption _insecureHttpBefore;
        private string _savedJson;
        private string _savedHash;
        private FakeContentServer _server;
        private ContentClient _client;

        private FakeContentServer Server => _server ??= new FakeContentServer();

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            // Unity 6 refuses plain http:// unless told otherwise. The fake server is
            // loopback-only and has no TLS.
            _insecureHttpBefore = PlayerSettings.insecureHttpOption;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            PlayerSettings.insecureHttpOption = _insecureHttpBefore;
        }

        [SetUp]
        public void SetUp()
        {
            _savedJson = PlayerPrefs.HasKey(CachedJsonKey) ? PlayerPrefs.GetString(CachedJsonKey) : null;
            _savedHash = PlayerPrefs.HasKey(CachedHashKey) ? PlayerPrefs.GetString(CachedHashKey) : null;
            PlayerPrefs.DeleteKey(CachedJsonKey);
            PlayerPrefs.DeleteKey(CachedHashKey);

            _client = new ContentClient();
        }

        [TearDown]
        public void TearDown()
        {
            _server?.Dispose();
            _server = null;

            Restore(CachedJsonKey, _savedJson);
            Restore(CachedHashKey, _savedHash);
            PlayerPrefs.Save();
        }

        private static void Restore(string key, string saved)
        {
            if (saved == null) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetString(key, saved);
        }

        // ── fixtures ─────────────────────────────────────────────────────

        private static string FixtureDir([CallerFilePath] string here = "") =>
            Path.Combine(Path.GetDirectoryName(here) ?? ".", "Fixtures", "Content");

        private static string Fixture(string name) => File.ReadAllText(Path.Combine(FixtureDir(), name));

        private static string ItemDocument(
            string id = "sword", string name = "Sword", string slot = "weapon", string rarity = "common",
            int stackMax = 1, int attack = 1, int defense = 0, int levelRequirement = 1) =>
            "{\"items\":[" + ItemEntry(id, name, slot, rarity, stackMax, attack, defense, levelRequirement) + "]}";

        private static string ItemEntry(
            string id, string name, string slot, string rarity,
            int stackMax, int attack, int defense, int levelRequirement) =>
            "{\"id\":\"" + id + "\",\"name\":\"" + name + "\",\"slot\":\"" + slot + "\",\"rarity\":\"" + rarity +
            "\",\"stackMax\":" + stackMax + ",\"attack\":" + attack + ",\"defense\":" + defense +
            ",\"levelRequirement\":" + levelRequirement + "}";

        // ── waiting ──────────────────────────────────────────────────────

        private sealed class FetchRun
        {
            public bool Done;
            public Exception Error;
        }

        private static DateTime Deadline(double seconds = 10) => DateTime.UtcNow.AddSeconds(seconds);

        private static async UniTask RunFetch(ContentClient client, string baseUrl, FetchRun run)
        {
            try
            {
                await client.FetchAsync(baseUrl);
            }
            catch (Exception ex)
            {
                run.Error = ex;
            }

            run.Done = true;
        }

        /// <summary>Starts a fetch and pumps editor frames until it finishes or 10 s pass.</summary>
        private static IEnumerator Fetch(ContentClient client, string baseUrl, FetchRun run)
        {
            RunFetch(client, baseUrl, run).Forget();
            for (var t = Deadline(); !run.Done && DateTime.UtcNow < t;) yield return null;
            Assert.That(run.Done, Is.True, "FetchAsync did not finish within 10 s");
        }

        /// <summary>A fetch that must succeed, to put the client in a known good state.</summary>
        private IEnumerator GoodLoad(string hash = FirstHash)
        {
            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.valid.json"), hash));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);
            Assert.That(run.Error, Is.Null, "setup fetch failed: " + run.Error);
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
        }

        private void AssertGoodStateKept(ContentDatabase database)
        {
            Assert.That(_client.Database, Is.SameAs(database), "the database must not be replaced");
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo(FirstHash));
            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo(FirstHash), "cached hash changed");
            Assert.That(PlayerPrefs.GetString(CachedJsonKey, ""), Is.EqualTo(Fixture("items.valid.json")),
                "cached body changed");
        }

        // ── ContentReadyEvent ────────────────────────────────────────────

        [Test]
        public void ContentReadyEvent_KeepsConstructorFields()
        {
            var fresh = new ContentReadyEvent(12, false);
            var cached = new ContentReadyEvent(3, true);

            Assert.That(fresh.ItemCount, Is.EqualTo(12));
            Assert.That(fresh.FromCache, Is.False);
            Assert.That(cached.ItemCount, Is.EqualTo(3));
            Assert.That(cached.FromCache, Is.True);
        }

        [Test]
        public void ContentReadyEvent_ToString_MarksFreshAndCached()
        {
            Assert.That(new ContentReadyEvent(12, false).ToString(), Is.EqualTo("12 items loaded (fresh)"));
            Assert.That(new ContentReadyEvent(3, true).ToString(), Is.EqualTo("3 items loaded (cached)"));
            Assert.That(default(ContentReadyEvent).ToString(), Is.EqualTo("0 items loaded (fresh)"));
        }

        // ── ContentJsonReader ────────────────────────────────────────────

        [Test]
        public void TryRead_ValidFixture_ReturnsEveryItemWithItsFields()
        {
            bool ok = ContentJsonReader.TryRead(Fixture("items.valid.json"), "reader-hash", out var db, out string error);

            Assert.That(ok, Is.True, error);
            Assert.That(error, Is.Null);
            Assert.That(db.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(db.Hash, Is.EqualTo("reader-hash"));

            Assert.That(db.TryGetItem("iron_sword", out var sword), Is.True);
            Assert.That(sword.Name, Is.EqualTo("Iron Sword"));
            Assert.That(sword.Slot, Is.EqualTo(ItemSlot.Weapon));
            Assert.That(sword.Rarity, Is.EqualTo(ItemRarity.Uncommon));
            Assert.That(sword.StackMax, Is.EqualTo(1));
            Assert.That(sword.Attack, Is.EqualTo(7));
            Assert.That(sword.Defense, Is.EqualTo(0));
            Assert.That(sword.LevelRequirement, Is.EqualTo(5));

            Assert.That(db.TryGetItem("minor_potion", out var potion), Is.True);
            Assert.That(potion.Slot, Is.EqualTo(ItemSlot.None));
            Assert.That(potion.StackMax, Is.EqualTo(20));
        }

        [Test]
        public void TryRead_ValidFixture_ReadsEverySlotAndRarityName()
        {
            ContentJsonReader.TryRead(Fixture("items.valid.json"), "h", out var db, out _);

            Assert.That(db.GetItem("rusty_sword").Slot, Is.EqualTo(ItemSlot.Weapon));
            Assert.That(db.GetItem("leather_cap").Slot, Is.EqualTo(ItemSlot.Head));
            Assert.That(db.GetItem("linen_tunic").Slot, Is.EqualTo(ItemSlot.Chest));
            Assert.That(db.GetItem("traveler_greaves").Slot, Is.EqualTo(ItemSlot.Legs));
            Assert.That(db.GetItem("lucky_charm").Slot, Is.EqualTo(ItemSlot.Trinket));
            Assert.That(db.GetItem("minor_potion").Slot, Is.EqualTo(ItemSlot.None));

            Assert.That(db.GetItem("rusty_sword").Rarity, Is.EqualTo(ItemRarity.Common));
            Assert.That(db.GetItem("iron_sword").Rarity, Is.EqualTo(ItemRarity.Uncommon));
            Assert.That(db.GetItem("linen_tunic").Rarity, Is.EqualTo(ItemRarity.Rare));
            Assert.That(db.GetItem("traveler_greaves").Rarity, Is.EqualTo(ItemRarity.Epic));
            Assert.That(db.GetItem("lucky_charm").Rarity, Is.EqualTo(ItemRarity.Legendary));
        }

        private static IEnumerable<TestCaseData> InvalidDocuments()
        {
            yield return new TestCaseData("{ not json", "not valid JSON").SetName("MalformedJson");
            yield return new TestCaseData("{\"items\": [ {\"id\": ", "not valid JSON").SetName("TruncatedJson");
            yield return new TestCaseData("{\"things\": []}", "no 'items' array").SetName("MissingItemsKey");
            yield return new TestCaseData(ItemDocument(slot: "boots"), "slot 'boots' is not recognised")
                .SetName("UnknownSlot");
            yield return new TestCaseData(ItemDocument(rarity: "mythic"), "rarity 'mythic' is not recognised")
                .SetName("UnknownRarity");
            yield return new TestCaseData(
                "{\"items\":[{\"id\":\"sword\",\"name\":\"Sword\",\"rarity\":\"common\",\"stackMax\":1}]}",
                "is not recognised").SetName("MissingSlot");
            yield return new TestCaseData(
                "{\"items\":[{\"name\":\"Sword\",\"slot\":\"weapon\",\"rarity\":\"common\",\"stackMax\":1}]}",
                "has no 'id'").SetName("MissingId");
            yield return new TestCaseData(ItemDocument(slot: "none", stackMax: 0), "stackMax is 0")
                .SetName("ZeroStackMax");
            yield return new TestCaseData(ItemDocument(slot: "weapon", stackMax: 5), "is equippable")
                .SetName("SlottedItemWithStack");
            yield return new TestCaseData(ItemDocument(attack: -1), "negative stats").SetName("NegativeAttack");
            yield return new TestCaseData(ItemDocument(id: "Sword"), "lowercase").SetName("UppercaseId");
            yield return new TestCaseData(
                "{\"items\":[" + ItemEntry("sword", "Sword", "weapon", "common", 1, 1, 0, 1) + "," +
                ItemEntry("sword", "Sword Again", "weapon", "common", 1, 2, 0, 1) + "]}",
                "").SetName("DuplicateId");
            yield return new TestCaseData(
                "{\"items\":[{\"id\":\"sword\",\"slot\":\"weapon\",\"rarity\":\"common\",\"stackMax\":1}]}",
                "").SetName("MissingName");
        }

        [TestCaseSource(nameof(InvalidDocuments))]
        public void TryRead_InvalidDocument_ReturnsFalseWithError(string json, string expectedFragment)
        {
            bool ok = ContentJsonReader.TryRead(json, "h", out var db, out string error);

            Assert.That(ok, Is.False);
            Assert.That(db, Is.Null);
            Assert.That(error, Is.Not.Null.And.Not.Empty);
            if (expectedFragment.Length > 0) Assert.That(error, Does.Contain(expectedFragment));
        }

        [Test]
        public void TryRead_NullJson_ReturnsFalse()
        {
            Assert.That(ContentJsonReader.TryRead(null, "h", out var db, out string error), Is.False);
            Assert.That(db, Is.Null);
            Assert.That(error, Does.Contain("not valid JSON"));
        }

        [Test]
        public void TryRead_NullHash_ReturnsFalse()
        {
            Assert.That(ContentJsonReader.TryRead(ItemDocument(), null, out var db, out string error), Is.False);
            Assert.That(db, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }

        [Test]
        public void TryRead_EmptyItemsArray_IsAValidEmptySet()
        {
            // A missing 'items' key is refused (above); an explicit empty array is a real
            // statement and loads as zero items.
            bool ok = ContentJsonReader.TryRead(Fixture("items.empty.json"), "h", out var db, out string error);

            Assert.That(ok, Is.True, error);
            Assert.That(db.ItemCount, Is.EqualTo(0));
            Assert.That(db.Hash, Is.EqualTo("h"));
        }

        // ── LoadFromJson ─────────────────────────────────────────────────

        [Test]
        public void NewClient_IsEmptyAndNotLoaded()
        {
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.None));
            Assert.That(_client.IsLoaded, Is.False);
        }

        [Test]
        public void LoadFromJson_ValidFixture_AdoptsContentAsLocal()
        {
            _client.LoadFromJson(Fixture("items.valid.json"), "local-hash");

            Assert.That(_client.IsLoaded, Is.True);
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Local));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo("local-hash"));

            Assert.That(_client.Database.TryGetItem("linen_tunic", out var tunic), Is.True);
            Assert.That(tunic.Name, Is.EqualTo("Linen Tunic"));
            Assert.That(tunic.Slot, Is.EqualTo(ItemSlot.Chest));
            Assert.That(tunic.Rarity, Is.EqualTo(ItemRarity.Rare));
            Assert.That(tunic.Defense, Is.EqualTo(6));
            Assert.That(tunic.LevelRequirement, Is.EqualTo(8));
        }

        [Test]
        public void LoadFromJson_DoesNotWriteTheCache()
        {
            _client.LoadFromJson(Fixture("items.valid.json"), "local-hash");

            Assert.That(PlayerPrefs.HasKey(CachedJsonKey), Is.False);
            Assert.That(PlayerPrefs.HasKey(CachedHashKey), Is.False);
        }

        [Test]
        public void LoadFromJson_MalformedFixture_ThrowsAndLeavesFreshClientUntouched()
        {
            var ex = Assert.Throws<ContentException>(
                () => _client.LoadFromJson(Fixture("items.malformed.json"), "h"));

            Assert.That(ex.Message, Does.Contain("Local content is unusable"));
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.None));
            Assert.That(_client.IsLoaded, Is.False);
        }

        [Test]
        public void LoadFromJson_MalformedAfterGoodLoad_KeepsPreviousDatabase()
        {
            _client.LoadFromJson(Fixture("items.valid.json"), "local-hash");
            var before = _client.Database;

            Assert.Throws<ContentException>(() => _client.LoadFromJson(Fixture("items.malformed.json"), "other"));
            Assert.Throws<ContentException>(() => _client.LoadFromJson(ItemDocument(stackMax: 0, slot: "none"), "other"));

            Assert.That(_client.Database, Is.SameAs(before));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Local));
            Assert.That(_client.Database.Hash, Is.EqualTo("local-hash"));
            Assert.That(_client.IsLoaded, Is.True);
        }

        [Test]
        public void LoadFromJson_EmptyItems_CountsAsLoaded()
        {
            _client.LoadFromJson(Fixture("items.empty.json"), "empty-hash");

            Assert.That(_client.IsLoaded, Is.True, "empty content is loaded content, not 'not yet loaded'");
            Assert.That(_client.Database.ItemCount, Is.EqualTo(0));
            Assert.That(_client.Database.Hash, Is.EqualTo("empty-hash"));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Local));
        }

        // ── FetchAsync: success ──────────────────────────────────────────

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_FirstLoad_AdoptsNetworkContentAndCachesIt()
        {
            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.valid.json"), FirstHash));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(_client.IsLoaded, Is.True);
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo(FirstHash));
            Assert.That(_client.Database.GetItem("iron_sword").Attack, Is.EqualTo(7));

            var seen = Server.Requests;
            Assert.That(seen.Count, Is.EqualTo(1));
            Assert.That(seen[0].Path, Is.EqualTo("/content"));
            Assert.That(seen[0].Query, Is.Empty, "the first fetch has no cached hash, so no ?hash=");

            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo(FirstHash));
            Assert.That(PlayerPrefs.GetString(CachedJsonKey, ""), Is.EqualTo(Fixture("items.valid.json")));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_ETagOnly_QuotedValueIsAcceptedAndUnquoted()
        {
            Server.Enqueue(new FakeContentServer.Reply
            {
                Body = Fixture("items.valid.json"),
                ETag = "\"etag-hash\"",
            });
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
            Assert.That(_client.Database.Hash, Is.EqualTo("etag-hash"));
            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo("etag-hash"));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_HashHeaderWinsOverETag()
        {
            Server.Enqueue(new FakeContentServer.Reply
            {
                Body = Fixture("items.valid.json"),
                Hash = "header-hash",
                ETag = "\"etag-hash\"",
            });
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(_client.Database.Hash, Is.EqualTo("header-hash"));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_BaseUrlWithTrailingSlash_StillHitsContentPath()
        {
            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.valid.json"), FirstHash));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl + "/", run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(Server.Requests[0].Path, Is.EqualTo("/content"));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_SecondFetchUnchanged_SendsCachedHashAndUsesCache()
        {
            yield return GoodLoad();
            var before = _client.Database;

            Server.Enqueue(FakeContentServer.Reply.OfStatus(304));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            var seen = Server.Requests;
            Assert.That(seen.Count, Is.EqualTo(2));
            Assert.That(seen[1].Query, Is.EqualTo("?hash=" + FirstHash), "the cached hash must be sent");

            Assert.That(_client.Source, Is.EqualTo(ContentSource.Cache));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo(FirstHash));
            Assert.That(_client.Database.GetItem("iron_sword").Attack, Is.EqualTo(before.GetItem("iron_sword").Attack));
            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo(FirstHash));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_FreshClientWithWarmCache_UsesCacheOn304()
        {
            // A new launch: nothing in memory, a body and hash left in PlayerPrefs by an
            // earlier session. This is the steady state the cache exists for.
            PlayerPrefs.SetString(CachedJsonKey, Fixture("items.valid.json"));
            PlayerPrefs.SetString(CachedHashKey, "warm-hash");
            Server.Enqueue(FakeContentServer.Reply.OfStatus(304));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(Server.Requests[0].Query, Is.EqualTo("?hash=warm-hash"));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Cache));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(ValidFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo("warm-hash"));
            Assert.That(_client.IsLoaded, Is.True);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_ChangedHash_ReplacesDatabaseAndCache()
        {
            yield return GoodLoad();

            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.alternate.json"), "hash-two"));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(Server.Requests[1].Query, Is.EqualTo("?hash=" + FirstHash));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(AlternateFixtureItemCount));
            Assert.That(_client.Database.Hash, Is.EqualTo("hash-two"));
            Assert.That(_client.Database.TryGetItem("bronze_dagger", out _), Is.True);
            Assert.That(_client.Database.TryGetItem("iron_sword", out _), Is.False);
            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo("hash-two"));
            Assert.That(PlayerPrefs.GetString(CachedJsonKey, ""), Is.EqualTo(Fixture("items.alternate.json")));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_EmptyContent_CountsAsLoadedAndIsCached()
        {
            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.empty.json"), "empty-hash"));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.Null, "unexpected failure: " + run.Error);
            Assert.That(_client.IsLoaded, Is.True);
            Assert.That(_client.Source, Is.EqualTo(ContentSource.Network));
            Assert.That(_client.Database.ItemCount, Is.EqualTo(0));
            Assert.That(_client.Database.Hash, Is.EqualTo("empty-hash"));
            Assert.That(PlayerPrefs.GetString(CachedHashKey, ""), Is.EqualTo("empty-hash"));
        }

        // ── FetchAsync: failure keeps the good state ─────────────────────

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_Status500_AfterGoodLoad_ThrowsAndKeepsContent()
        {
            yield return GoodLoad();
            var before = _client.Database;

            Server.Enqueue(FakeContentServer.Reply.OfStatus(500, "boom"));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("Could not fetch content"));
            Assert.That(run.Error.InnerException, Is.Not.Null);
            AssertGoodStateKept(before);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_Status404_AfterGoodLoad_ThrowsAndKeepsContent()
        {
            yield return GoodLoad();
            var before = _client.Database;

            Server.Enqueue(FakeContentServer.Reply.OfStatus(404, "not here"));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("Could not fetch content"));
            AssertGoodStateKept(before);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_Status500_OnFreshClient_ThrowsAndStaysEmpty()
        {
            Server.Enqueue(FakeContentServer.Reply.OfStatus(500));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.None));
            Assert.That(_client.IsLoaded, Is.False);
            Assert.That(PlayerPrefs.HasKey(CachedHashKey), Is.False);
            Assert.That(PlayerPrefs.HasKey(CachedJsonKey), Is.False);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_MalformedBody_AfterGoodLoad_ThrowsAndDoesNotOverwriteCache()
        {
            yield return GoodLoad();
            var before = _client.Database;

            Server.Enqueue(FakeContentServer.Reply.Ok(Fixture("items.malformed.json"), "hash-bad"));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("is unusable"));
            Assert.That(run.Error.Message, Does.Contain("not valid JSON"));
            AssertGoodStateKept(before);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_ValidJsonFailingValidation_AfterGoodLoad_ThrowsAndKeepsContent()
        {
            yield return GoodLoad();
            var before = _client.Database;

            Server.Enqueue(FakeContentServer.Reply.Ok(ItemDocument(slot: "none", stackMax: 0), "hash-bad"));
            var run = new FetchRun();
            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("failed validation"));
            AssertGoodStateKept(before);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_NoHashHeader_Throws()
        {
            Server.Enqueue(new FakeContentServer.Reply { Body = Fixture("items.valid.json") });
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("no hash header"));
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.None));
            Assert.That(PlayerPrefs.HasKey(CachedHashKey), Is.False, "content with no hash must not be cached");
            Assert.That(PlayerPrefs.HasKey(CachedJsonKey), Is.False);
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_ServerNotListening_ThrowsAndKeepsContent()
        {
            yield return GoodLoad();
            var before = _client.Database;
            string deadUrl = "http://127.0.0.1:" + FakeContentServer.FreePort();
            var run = new FetchRun();

            yield return Fetch(_client, deadUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("Could not fetch content"));
            AssertGoodStateKept(before);
        }

        // ── FetchAsync: 304 with a broken cache ──────────────────────────

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_304WithEmptyCache_ThrowsAndClearsTheHash()
        {
            // Hash kept, body lost: the two stores disagree. The client must drop the hash
            // so the next fetch downloads in full instead of looping on 304.
            PlayerPrefs.SetString(CachedHashKey, "stale-hash");
            Server.Enqueue(FakeContentServer.Reply.OfStatus(304));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("local cache is empty"));
            Assert.That(Server.Requests[0].Query, Is.EqualTo("?hash=stale-hash"));
            Assert.That(PlayerPrefs.HasKey(CachedHashKey), Is.False, "the stale hash must be cleared");
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
            Assert.That(_client.Source, Is.EqualTo(ContentSource.None));
        }

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_304WithCorruptCache_ThrowsAndClearsTheCache()
        {
            PlayerPrefs.SetString(CachedJsonKey, "{ not json");
            PlayerPrefs.SetString(CachedHashKey, "stale-hash");
            Server.Enqueue(FakeContentServer.Reply.OfStatus(304));
            var run = new FetchRun();

            yield return Fetch(_client, Server.BaseUrl, run);

            Assert.That(run.Error, Is.TypeOf<ContentException>(), "got: " + run.Error);
            Assert.That(run.Error.Message, Does.Contain("Cached content is unusable"));
            Assert.That(PlayerPrefs.HasKey(CachedHashKey), Is.False);
            Assert.That(PlayerPrefs.HasKey(CachedJsonKey), Is.False);
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
        }

        // ── FetchAsync: input ────────────────────────────────────────────

        [UnityTest, Timeout(30000)]
        public IEnumerator Fetch_EmptyBaseUrl_ThrowsWithoutAnyRequest()
        {
            foreach (string url in new[] { null, "", "   " })
            {
                var run = new FetchRun();
                yield return Fetch(_client, url, run);

                Assert.That(run.Error, Is.TypeOf<ContentException>(), $"url '{url}' got: {run.Error}");
                Assert.That(run.Error.Message, Does.Contain("base URL is empty"));
            }

            Assert.That(Server.Requests, Is.Empty, "an empty URL must not reach the network");
            Assert.That(_client.Database, Is.SameAs(ContentDatabase.Empty));
        }

        // ── the loopback "game server" ───────────────────────────────────

        /// <summary>
        /// A one-endpoint HTTP server on 127.0.0.1 that answers from a script and records
        /// what it was asked. Single-threaded: the client under test sends one request at
        /// a time.
        /// </summary>
        private sealed class FakeContentServer : IDisposable
        {
            public sealed class Reply
            {
                public int Status = 200;
                public string Body = "";
                public string Hash;
                public string ETag;

                public static Reply Ok(string body, string hash) => new Reply { Body = body, Hash = hash };

                public static Reply OfStatus(int status, string body = "") =>
                    new Reply { Status = status, Body = body };
            }

            public sealed class Seen
            {
                public string Path;
                public string Query;
            }

            private readonly object _gate = new object();
            private readonly Queue<Reply> _script = new Queue<Reply>();
            private readonly List<Seen> _seen = new List<Seen>();
            private readonly HttpListener _listener;
            private readonly Thread _thread;
            private volatile bool _stopping;

            public string BaseUrl { get; }

            public FakeContentServer()
            {
                // The port is picked by binding to 0 and letting go, so another process can
                // in principle take it before Start. A few attempts cover that.
                for (int attempt = 0; ; attempt++)
                {
                    string url = "http://127.0.0.1:" + FreePort();
                    var listener = new HttpListener();
                    listener.Prefixes.Add(url + "/");
                    try
                    {
                        listener.Start();
                    }
                    catch (HttpListenerException) when (attempt < 4)
                    {
                        listener.Close();
                        continue;
                    }

                    _listener = listener;
                    BaseUrl = url;
                    break;
                }

                _thread = new Thread(Serve) { IsBackground = true, Name = "FakeContentServer" };
                _thread.Start();
            }

            public static int FreePort()
            {
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                try
                {
                    return ((IPEndPoint)probe.LocalEndpoint).Port;
                }
                finally
                {
                    probe.Stop();
                }
            }

            public void Enqueue(Reply reply)
            {
                lock (_gate) _script.Enqueue(reply);
            }

            public List<Seen> Requests
            {
                get
                {
                    lock (_gate) return new List<Seen>(_seen);
                }
            }

            private void Serve()
            {
                while (!_stopping)
                {
                    HttpListenerContext context;
                    try
                    {
                        context = _listener.GetContext();
                    }
                    catch (Exception)
                    {
                        return; // listener closed
                    }

                    try
                    {
                        Answer(context);
                    }
                    catch (Exception)
                    {
                        try { context.Response.Abort(); } catch (Exception) { /* already gone */ }
                    }
                }
            }

            private void Answer(HttpListenerContext context)
            {
                Reply reply;
                lock (_gate)
                {
                    _seen.Add(new Seen { Path = context.Request.Url.AbsolutePath, Query = context.Request.Url.Query });
                    reply = _script.Count > 0
                        ? _script.Dequeue()
                        : new Reply { Status = 500, Body = "no scripted reply" };
                }

                var response = context.Response;
                response.StatusCode = reply.Status;
                if (reply.Hash != null) response.AddHeader("X-Content-Hash", reply.Hash);
                if (reply.ETag != null) response.AddHeader("ETag", reply.ETag);

                // A 304 carries no body by definition.
                byte[] body = reply.Status == 304
                    ? Array.Empty<byte>()
                    : Encoding.UTF8.GetBytes(reply.Body ?? "");
                response.ContentType = "application/json";
                response.ContentLength64 = body.Length;
                if (body.Length > 0) response.OutputStream.Write(body, 0, body.Length);
                response.Close();
            }

            public void Dispose()
            {
                _stopping = true;
                try { _listener.Close(); } catch (Exception) { /* already closed */ }
                _thread.Join(2000);
            }
        }
    }
}
