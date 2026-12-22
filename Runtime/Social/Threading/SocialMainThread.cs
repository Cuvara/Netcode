using System;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace Cuvara.Netcode.Social
{
    /// <summary>
    /// Delivers social events on the Unity main thread through UniTask. A call made on the
    /// main thread invokes inline; a call from another thread posts to the player loop
    /// (<see cref="PlayerLoopTiming.Update"/>). Each handler of a multicast delegate runs
    /// on its own: an exception in one is logged with <see cref="Debug.LogException(Exception)"/>
    /// and does not stop the next.
    /// </summary>
    public static class SocialMainThread
    {
        /// <summary>Invokes <paramref name="handlers"/> on the main thread. A null delegate is ignored.</summary>
        public static void Raise(Action handlers)
        {
            if (handlers == null) return;
            if (PlayerLoopHelper.IsMainThread)
            {
                InvokeEach(handlers);
                return;
            }

            UniTask.Post(new Action(new Deferred(handlers).Run), PlayerLoopTiming.Update);
        }

        /// <summary>Invokes <paramref name="handlers"/> with <paramref name="value"/> on the main thread. A null delegate is ignored.</summary>
        public static void Raise<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            if (PlayerLoopHelper.IsMainThread)
            {
                InvokeEach(handlers, value);
                return;
            }

            UniTask.Post(new Action(new Deferred<T>(handlers, value).Run), PlayerLoopTiming.Update);
        }

        private static void InvokeEach(Action handlers)
        {
            foreach (Action handler in handlers.GetInvocationList())
            {
                try
                {
                    handler();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private static void InvokeEach<T>(Action<T> handlers, T value)
        {
            foreach (Action<T> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler(value);
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        private sealed class Deferred
        {
            private readonly Action _handlers;

            public Deferred(Action handlers) => _handlers = handlers;

            public void Run() => InvokeEach(_handlers);
        }

        private sealed class Deferred<T>
        {
            private readonly Action<T> _handlers;
            private readonly T _value;

            public Deferred(Action<T> handlers, T value)
            {
                _handlers = handlers;
                _value = value;
            }

            public void Run() => InvokeEach(_handlers, _value);
        }
    }
}
