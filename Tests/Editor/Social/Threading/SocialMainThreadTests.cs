using System;
using System.Collections;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Cuvara.Netcode.Social.Tests.Editor
{
    public sealed class SocialMainThreadTests
    {
        private static async UniTask WaitFor(Func<bool> condition)
        {
            var watch = Stopwatch.StartNew();
            while (!condition())
            {
                if (watch.Elapsed.TotalSeconds > 10.0) Assert.Fail("Timed out waiting for the main thread delivery.");
                await UniTask.Yield();
            }
        }

        [Test]
        public void Raise_OnMainThread_InvokesInline()
        {
            int calls = 0;
            Action handlers = () => calls++;

            SocialMainThread.Raise(handlers);

            Assert.AreEqual(1, calls);
        }

        [Test]
        public void RaiseWithValue_OnMainThread_InvokesInline()
        {
            string seen = null;
            Action<string> handlers = v => seen = v;

            SocialMainThread.Raise(handlers, "hello");

            Assert.AreEqual("hello", seen);
        }

        [Test]
        public void Raise_NullDelegate_IsIgnored()
        {
            Assert.DoesNotThrow(() => SocialMainThread.Raise((Action)null));
            Assert.DoesNotThrow(() => SocialMainThread.Raise((Action<int>)null, 1));
        }

        [Test]
        public void Raise_MulticastHandlers_RunInOrder()
        {
            string order = string.Empty;
            Action handlers = null;
            handlers += () => order += "a";
            handlers += () => order += "b";
            handlers += () => order += "c";

            SocialMainThread.Raise(handlers);

            Assert.AreEqual("abc", order);
        }

        [Test]
        public void Raise_ThrowingHandler_IsLogged_AndNextHandlerStillRuns()
        {
            bool second = false;
            Action handlers = null;
            handlers += () => throw new InvalidOperationException("boom-first");
            handlers += () => second = true;

            LogAssert.Expect(LogType.Exception, new Regex("boom-first"));
            SocialMainThread.Raise(handlers);

            Assert.IsTrue(second);
        }

        [Test]
        public void RaiseWithValue_ThrowingHandler_IsLogged_AndNextHandlerStillRuns()
        {
            int received = 0;
            Action<int> handlers = null;
            handlers += _ => throw new InvalidOperationException("boom-value");
            handlers += v => received = v;

            LogAssert.Expect(LogType.Exception, new Regex("boom-value"));
            SocialMainThread.Raise(handlers, 7);

            Assert.AreEqual(7, received);
        }

        [UnityTest]
        public IEnumerator Raise_FromBackgroundThread_RunsLaterOnMainThread() => UniTask.ToCoroutine(async () =>
        {
            int mainId = PlayerLoopHelper.MainThreadId;
            int handlerThread = -1;
            bool done = false;
            Action handlers = () =>
            {
                handlerThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                done = true;
            };

            await Task.Run(() =>
            {
                Assert.AreNotEqual(mainId, System.Threading.Thread.CurrentThread.ManagedThreadId);
                SocialMainThread.Raise(handlers);
                Assert.IsFalse(done, "handler must not run on the calling background thread");
            });

            await WaitFor(() => done);

            Assert.AreEqual(mainId, handlerThread);
        });

        [UnityTest]
        public IEnumerator RaiseWithValue_FromBackgroundThread_DeliversValueOnMainThread() => UniTask.ToCoroutine(async () =>
        {
            int mainId = PlayerLoopHelper.MainThreadId;
            int handlerThread = -1;
            string received = null;
            Action<string> handlers = v =>
            {
                handlerThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                received = v;
            };

            await Task.Run(() => SocialMainThread.Raise(handlers, "from-worker"));

            await WaitFor(() => received != null);

            Assert.AreEqual("from-worker", received);
            Assert.AreEqual(mainId, handlerThread);
        });

        [UnityTest]
        public IEnumerator Raise_FromBackgroundThread_ThrowingHandlerDoesNotStopTheNext() => UniTask.ToCoroutine(async () =>
        {
            bool second = false;
            Action handlers = null;
            handlers += () => throw new InvalidOperationException("boom-background");
            handlers += () => second = true;

            LogAssert.Expect(LogType.Exception, new Regex("boom-background"));
            await Task.Run(() => SocialMainThread.Raise(handlers));

            await WaitFor(() => second);

            Assert.IsTrue(second);
        });
    }
}
