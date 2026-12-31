using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Cuvara.Netcode.GameObjects.Pooling.Tests.Editor
{
    /// <summary>
    /// Plain C# tests of <see cref="ViewPrefabKey"/>: ordinal equality, content-id
    /// normalisation, validity and formatting.
    /// </summary>
    public sealed class ViewPrefabKeyTests
    {
        [Test]
        public void Equality_SameTypeAndContent_IsEqual()
        {
            var a = new ViewPrefabKey("npc", "goblin");
            var b = new ViewPrefabKey("npc", "goblin");

            Assert.IsTrue(a.Equals(b));
            Assert.IsTrue(a == b);
            Assert.IsFalse(a != b);
            Assert.IsTrue(a.Equals((object)b));
            Assert.AreEqual(a.GetHashCode(), b.GetHashCode());
        }

        [Test]
        public void Equality_DifferentTypeOrContent_IsNotEqual()
        {
            var goblin = new ViewPrefabKey("npc", "goblin");

            Assert.IsFalse(goblin == new ViewPrefabKey("npc", "orc"));
            Assert.IsFalse(goblin == new ViewPrefabKey("player", "goblin"));
            Assert.IsFalse(goblin == new ViewPrefabKey("npc"));
            Assert.IsTrue(goblin != new ViewPrefabKey("npc", "orc"));
        }

        [Test]
        public void Equality_IsOrdinalAndCaseSensitive()
        {
            Assert.IsFalse(new ViewPrefabKey("npc", "goblin") == new ViewPrefabKey("NPC", "goblin"));
            Assert.IsFalse(new ViewPrefabKey("npc", "goblin") == new ViewPrefabKey("npc", "Goblin"));
        }

        [Test]
        public void EmptyContent_IsNormalisedToNull()
        {
            var withEmpty = new ViewPrefabKey("npc", "");
            var withNull = new ViewPrefabKey("npc", null);
            var typeOnly = new ViewPrefabKey("npc");

            Assert.IsNull(withEmpty.ContentId);
            Assert.IsNull(withNull.ContentId);
            Assert.IsFalse(withEmpty.HasContent);
            Assert.IsTrue(withEmpty == withNull);
            Assert.IsTrue(withEmpty == typeOnly);
            Assert.AreEqual(withEmpty.GetHashCode(), typeOnly.GetHashCode());
            Assert.IsTrue(new ViewPrefabKey("npc", "goblin").HasContent);
        }

        [Test]
        public void Equals_ObjectOfAnotherTypeOrNull_IsFalse()
        {
            var key = new ViewPrefabKey("npc");

            Assert.IsFalse(key.Equals(null));
            Assert.IsFalse(key.Equals("npc"));
            Assert.IsFalse(key.Equals((object)42));
        }

        [Test]
        public void Constructor_NullOrEmptyEntityType_Throws()
        {
            Assert.Throws<ArgumentException>(() => new ViewPrefabKey(null));
            Assert.Throws<ArgumentException>(() => new ViewPrefabKey(""));
            Assert.Throws<ArgumentException>(() => new ViewPrefabKey("", "goblin"));
            Assert.Throws<ArgumentException>(() => ViewPrefabKey.ForType(null));
        }

        [Test]
        public void DefaultKey_IsNotValid_AndEqualsAnotherDefault()
        {
            var none = default(ViewPrefabKey);

            Assert.IsFalse(none.IsValid);
            Assert.IsNull(none.EntityType);
            Assert.IsNull(none.ContentId);
            Assert.IsTrue(none == default(ViewPrefabKey));
            Assert.IsFalse(none == new ViewPrefabKey("npc"));
            Assert.AreEqual(string.Empty, none.ToString());
            Assert.IsTrue(new ViewPrefabKey("npc").IsValid);
        }

        [Test]
        public void ToString_IsTypeOrTypeSlashContent()
        {
            Assert.AreEqual("npc", new ViewPrefabKey("npc").ToString());
            Assert.AreEqual("npc", new ViewPrefabKey("npc", "").ToString());
            Assert.AreEqual("npc/goblin", new ViewPrefabKey("npc", "goblin").ToString());
            Assert.AreEqual("npc", ViewPrefabKey.ForType("npc").ToString());
        }

        [Test]
        public void WithoutContent_DropsTheContentIdOnly()
        {
            var goblin = new ViewPrefabKey("npc", "goblin");

            Assert.IsTrue(goblin.WithoutContent() == new ViewPrefabKey("npc"));
            Assert.IsFalse(goblin.WithoutContent().HasContent);
            Assert.AreEqual("npc", goblin.WithoutContent().EntityType);
            Assert.IsTrue(new ViewPrefabKey("npc").WithoutContent() == new ViewPrefabKey("npc"));
        }

        [Test]
        public void Key_WorksAsDictionaryAndHashSetKey_WithEqualKeysBuiltFromDifferentStrings()
        {
            var dict = new Dictionary<ViewPrefabKey, int>
            {
                [new ViewPrefabKey("npc", "goblin")] = 1,
                [new ViewPrefabKey("npc")] = 2,
            };

            // Strings built at run time: equality is by value, not by reference.
            var type = new string(new[] { 'n', 'p', 'c' });
            var content = new string(new[] { 'g', 'o', 'b', 'l', 'i', 'n' });

            Assert.AreEqual(1, dict[new ViewPrefabKey(type, content)]);
            Assert.AreEqual(2, dict[new ViewPrefabKey(type, "")]);
            Assert.IsFalse(dict.ContainsKey(new ViewPrefabKey(type, "orc")));

            var set = new HashSet<ViewPrefabKey>
            {
                new ViewPrefabKey("npc"),
                new ViewPrefabKey("npc", ""),
                new ViewPrefabKey("npc", null),
            };
            Assert.AreEqual(1, set.Count);
        }
    }
}
