using Cuvara.Netcode.GameObjects.Pooling.Tests.Support;
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Cuvara.Netcode.GameObjects.Pooling.Tests.Editor
{
    /// <summary>
    /// EditMode tests of <see cref="NetworkPrefabLibrary"/>: resolution order, validation, table
    /// rebuilds and the library-driven prewarm of <see cref="GameObjectViewPool"/>.
    /// </summary>
    public sealed class NetworkPrefabLibraryTests : PoolTestBase
    {
        // ---- resolution ----------------------------------------------------------------------

        [Test]
        public void TryResolve_ExactMatchWinsOverTheTypeOnlyRow()
        {
            var library = NewLibrary();
            var generic = MakePrefab("npc");
            var goblin = MakePrefab("goblin");
            library.Add("npc", null, generic);
            library.Add("npc", "goblin", goblin);

            Assert.IsTrue(library.TryResolve("npc", "goblin", out var found));
            Assert.AreSame(goblin, found);
        }

        [Test]
        public void TryResolve_UnknownContentFallsBackToTheTypeOnlyRow()
        {
            var library = NewLibrary();
            var generic = MakePrefab("npc");
            library.Add("npc", null, generic);
            library.Add("npc", "goblin", MakePrefab("goblin"));

            Assert.IsTrue(library.TryResolve("npc", "orc", out var byUnknown));
            Assert.AreSame(generic, byUnknown);

            Assert.IsTrue(library.TryResolve("npc", null, out var byNull));
            Assert.AreSame(generic, byNull);

            Assert.IsTrue(library.TryResolve("npc", "", out var byEmpty));
            Assert.AreSame(generic, byEmpty);
        }

        [Test]
        public void TryResolve_NoTypeOnlyRow_UnknownContentDoesNotResolve()
        {
            var library = NewLibrary();
            library.Add("npc", "goblin", MakePrefab("goblin"));

            Assert.IsFalse(library.TryResolve("npc", "orc", out var orc));
            Assert.IsTrue(orc == null);

            Assert.IsFalse(library.TryResolve("npc", null, out var none));
            Assert.IsTrue(none == null);
        }

        [Test]
        public void TryResolve_UnknownNullOrEmptyType_ReturnsFalseWithoutThrowing()
        {
            var library = NewLibrary();
            library.Add("npc", null, MakePrefab("npc"));

            Assert.IsFalse(library.TryResolve("player", null, out var unknown));
            Assert.IsTrue(unknown == null);

            Assert.IsFalse(library.TryResolve(null, "goblin", out var nullType));
            Assert.IsTrue(nullType == null);

            Assert.IsFalse(library.TryResolve(null, null, out var nullBoth));
            Assert.IsTrue(nullBoth == null);

            Assert.IsFalse(library.TryResolve("", null, out var emptyType));
            Assert.IsTrue(emptyType == null);

            Assert.IsFalse(NewLibrary().TryResolve("npc", null, out var emptyLibrary));
            Assert.IsTrue(emptyLibrary == null);
        }

        [Test]
        public void TryResolve_ResolutionIsOrdinalAndCaseSensitive()
        {
            var library = NewLibrary();
            library.Add("npc", "goblin", MakePrefab("goblin"));

            Assert.IsFalse(library.TryResolve("NPC", "goblin", out _));
            Assert.IsFalse(library.TryResolve("npc", "Goblin", out _));
        }

        [Test]
        public void TryResolve_EmptyContentIdOnARow_MeansTheTypeOnlyRow()
        {
            var library = NewLibrary();
            var generic = MakePrefab("npc");
            library.Add("npc", "", generic);

            Assert.IsTrue(library.TryResolve("npc", "anything", out var found));
            Assert.AreSame(generic, found);
        }

        [Test]
        public void TryResolve_ExactRowWithoutPrefab_FallsThroughToTheTypeOnlyRow()
        {
            var library = NewLibrary();
            var generic = MakePrefab("npc");
            library.Add("npc", "goblin", null);
            library.Add("npc", null, generic);

            Assert.IsTrue(library.TryResolve("npc", "goblin", out var found));
            Assert.AreSame(generic, found);

            var onlyEmptyRow = NewLibrary();
            onlyEmptyRow.Add("npc", "goblin", null);
            Assert.IsFalse(onlyEmptyRow.TryResolve("npc", "goblin", out _));
        }

        [Test]
        public void TryResolve_DuplicateKeys_FirstRowWins()
        {
            var library = NewLibrary();
            var first = MakePrefab("first");
            library.Add("npc", "goblin", first);
            library.Add("npc", "goblin", MakePrefab("second"));

            Assert.IsTrue(library.TryResolve("npc", "goblin", out var found));
            Assert.AreSame(first, found);
        }

        [Test]
        public void TryGetEntry_ReturnsTheRowForExactlyThisKey_NoFallback()
        {
            var library = NewLibrary();
            var row = library.Add("npc", "goblin", MakePrefab("goblin"), 3);
            var typeRow = library.Add("npc", null, MakePrefab("npc"));

            Assert.IsTrue(library.TryGetEntry(Key("npc", "goblin"), out var found));
            Assert.AreSame(row, found);

            Assert.IsTrue(library.TryGetEntry(Key("npc"), out var foundType));
            Assert.AreSame(typeRow, foundType);

            Assert.IsFalse(library.TryGetEntry(Key("npc", "orc"), out var missing), "no fallback in this lookup");
            Assert.IsNull(missing);

            Assert.IsFalse(library.TryGetEntry(default, out _));
        }

        // ---- editing and rebuild -------------------------------------------------------------

        [Test]
        public void Rebuild_AfterEditingARowKey_RoutesToTheNewKey()
        {
            var library = NewLibrary();
            var first = MakePrefab("first");
            var second = MakePrefab("second");
            var rowA = library.Add("npc", "goblin", first);
            library.Add("npc", "goblin", second);

            Assert.IsTrue(library.TryResolve("npc", "goblin", out var before));
            Assert.AreSame(first, before);

            rowA.contentId = "orc";
            library.Rebuild();

            Assert.IsTrue(library.TryResolve("npc", "orc", out var orc));
            Assert.AreSame(first, orc);
            Assert.IsTrue(library.TryResolve("npc", "goblin", out var goblin));
            Assert.AreSame(second, goblin, "the shadowed duplicate takes over once the first row moves away");

            rowA.entityType = "beast";
            rowA.contentId = null;
            library.Rebuild();

            Assert.IsTrue(library.TryResolve("beast", null, out var beast));
            Assert.AreSame(first, beast);
            Assert.IsFalse(library.TryResolve("npc", "orc", out _));
        }

        [Test]
        public void TryResolve_ReadsThePrefabOfARowLive()
        {
            var library = NewLibrary();
            var row = library.Add("npc", null, MakePrefab("old"));
            var replacement = MakePrefab("new");

            row.prefab = replacement;

            Assert.IsTrue(library.TryResolve("npc", null, out var found));
            Assert.AreSame(replacement, found);
        }

        [Test]
        public void Add_Null_Throws_SetEntriesNull_Throws()
        {
            var library = NewLibrary();

            Assert.Throws<ArgumentNullException>(() => library.Add((NetworkPrefabLibrary.Entry)null));
            Assert.Throws<ArgumentNullException>(() => library.SetEntries(null));
        }

        [Test]
        public void SetEntries_ReplacesRowsSkipsNullsAndRebuilds_ClearRemovesAll()
        {
            var library = NewLibrary();
            library.Add("old", null, MakePrefab("old"));
            var kept = MakePrefab("kept");

            library.SetEntries(new List<NetworkPrefabLibrary.Entry>
            {
                null,
                new NetworkPrefabLibrary.Entry("npc", null, kept, 1),
                null,
            });

            Assert.AreEqual(1, library.Count);
            Assert.AreEqual(1, library.Entries.Count);
            Assert.IsFalse(library.TryResolve("old", null, out _));
            Assert.IsTrue(library.TryResolve("npc", null, out var found));
            Assert.AreSame(kept, found);

            library.Clear();

            Assert.AreEqual(0, library.Count);
            Assert.IsFalse(library.TryResolve("npc", null, out _));
        }

        // ---- validation ----------------------------------------------------------------------

        [Test]
        public void Validate_ValidLibrary_ReturnsTrueWithNoProblems()
        {
            var library = NewLibrary();
            library.Add("npc", null, MakePrefab("npc"), 2);
            library.Add("npc", "goblin", MakePrefab("goblin"));
            library.Add("player", null, MakePrefab("player"), 0);

            var problems = new List<string>();
            Assert.IsTrue(library.Validate(problems));
            Assert.IsEmpty(problems);
            Assert.IsTrue(library.Validate(null), "a null list is allowed");
            Assert.IsTrue(NewLibrary().Validate(problems), "an empty library is valid");
        }

        [Test]
        public void Validate_DuplicateKey_IsReportedWithTheWinningRow()
        {
            var library = NewLibrary();
            library.Add("npc", "goblin", MakePrefab("first"));
            library.Add("player", null, MakePrefab("player"));
            library.Add("npc", "goblin", MakePrefab("second"));

            var problems = new List<string>();
            Assert.IsFalse(library.Validate(problems));

            Assert.AreEqual(1, problems.Count);
            StringAssert.Contains("Entry 2", problems[0]);
            StringAssert.Contains("npc/goblin", problems[0]);
            StringAssert.Contains("duplicate of entry 0", problems[0]);
        }

        [Test]
        public void Validate_ReportsEmptyTypeNullPrefabAndNegativePrewarm()
        {
            var library = NewLibrary();
            library.Add("", "x", MakePrefab("a"));
            library.Add("beast", null, null);
            library.Add("npc", "goblin", MakePrefab("goblin"), -1);

            var problems = new List<string>();
            Assert.IsFalse(library.Validate(problems));

            Assert.AreEqual(3, problems.Count);
            StringAssert.Contains("Entry 0", problems[0]);
            StringAssert.Contains("entity type is empty", problems[0]);
            StringAssert.Contains("Entry 1", problems[1]);
            StringAssert.Contains("prefab is null", problems[1]);
            StringAssert.Contains("Entry 2", problems[2]);
            StringAssert.Contains("negative", problems[2]);

            Assert.IsFalse(library.Validate(null), "validation does not need a list to report failure");
        }

        [Test]
        public void Validate_RowWithAnEmptyTypeIsLeftOutOfTheLookup()
        {
            var library = NewLibrary();
            library.Add("", null, MakePrefab("blank"));

            Assert.IsFalse(library.TryResolve("", null, out _));
            Assert.IsFalse(library.TryGetEntry(default, out _));
        }

        // ---- pool integration ----------------------------------------------------------------

        [Test]
        public void PoolPrewarm_Library_HonoursPrewarmCountPerRow()
        {
            var library = NewLibrary();
            var goblinKey = Key("npc", "goblin");
            var npcKey = Key("npc");
            library.Add("npc", "goblin", MakePrefab("goblin", "G"), 3);
            library.Add("npc", null, MakePrefab("npc", "N"), 2);
            library.Add("player", null, MakePrefab("player", "P"), 0); // nothing to prewarm
            library.Add("npc", "goblin", MakePrefab("shadowed", "S"), 5); // loses to the first goblin row
            library.Add("ghost", null, null, 4); // no prefab: cannot be prewarmed
            var pool = NewPool(library);

            int created = pool.Prewarm(library);

            Assert.AreEqual(5, created);
            Assert.AreEqual(5, pool.InstantiateCount);
            Assert.AreEqual(5, pool.TotalInstanceCount);
            Assert.AreEqual(3, pool.GetPooledCount(goblinKey));
            Assert.AreEqual(2, pool.GetPooledCount(npcKey));
            Assert.AreEqual(0, pool.GetPooledCount(Key("player")));
            Assert.AreEqual(0, pool.GetPooledCount(Key("ghost")));
            Assert.AreEqual(1, pool.UnresolvedCount, "the ghost row was refused, once");

            int goblins = 0;
            int npcs = 0;
            foreach (var go in ChildrenOf(pool.PoolRoot))
            {
                var label = go.GetComponent<PoolingLifecycleProbe>().Label;
                if (label == "G") goblins++;
                else if (label == "N") npcs++;
                else Assert.Fail("unexpected prefab label " + label);
            }

            Assert.AreEqual(3, goblins);
            Assert.AreEqual(2, npcs);
        }

        [Test]
        public void PoolPrewarm_Library_SecondCallCreatesNothingMore()
        {
            var library = NewLibrary();
            library.Add("npc", "goblin", MakePrefab("goblin", "G"), 3);
            var pool = NewPool(library);

            Assert.AreEqual(3, pool.Prewarm(library));
            Assert.AreEqual(0, pool.Prewarm(library));
            Assert.AreEqual(3, pool.InstantiateCount);
        }

        [Test]
        public void PoolPrewarm_NullLibrary_Throws()
        {
            var pool = NewPool(NewLibrary());

            Assert.Throws<ArgumentNullException>(() => pool.Prewarm((NetworkPrefabLibrary)null));
        }

        [Test]
        public void Pool_AcquireThroughTheLibrary_FallbackKeyHasItsOwnBucket()
        {
            var library = NewLibrary();
            var npcKey = Key("npc");
            var orcKey = Key("npc", "orc");
            library.Add("npc", null, MakePrefab("npc", "N"), 2);
            var pool = NewPool(library);
            pool.Prewarm(library);
            int before = pool.InstantiateCount;

            var viaFallback = pool.Acquire(orcKey, Vector3.zero, Quaternion.identity);

            Assert.IsTrue(viaFallback != null);
            Assert.AreEqual("N", viaFallback.GetComponent<PoolingLifecycleProbe>().Label);
            Assert.AreEqual(1, pool.InstantiateCount - before, "the orc bucket is separate from the prewarmed type bucket");
            Assert.AreEqual(2, pool.GetPooledCount(npcKey));
            Assert.IsTrue(pool.TryGetKey(viaFallback, out var key));
            Assert.IsTrue(key == orcKey);
        }

        [Test]
        public void Pool_LibraryRowEdit_ReplacesTheViewsOfThatKey()
        {
            var library = NewLibrary();
            var key = Key("npc", "goblin");
            var row = library.Add("npc", "goblin", MakePrefab("old", "old"), 2);
            var pool = NewPool(library);
            pool.Prewarm(library);

            row.prefab = MakePrefab("new", "new");
            var inst = pool.Acquire(key, Vector3.zero, Quaternion.identity);

            Assert.AreEqual("new", inst.GetComponent<PoolingLifecycleProbe>().Label);
            Assert.AreEqual(2, pool.DestroyCount, "the two parked views of the old prefab are gone");
            Assert.AreEqual(1, pool.TotalInstanceCount);
        }
    }
}
