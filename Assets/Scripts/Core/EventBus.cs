using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Core
{
    /// <summary>
    /// 事件总线。战斗/UI/音效/经济模块之间只通过它通信，禁止跨模块直接引用。
    /// </summary>
    public static class EventBus
    {
        static readonly object Gate = new();
        static readonly object MainThreadGate = new();
        static readonly Dictionary<Type, object> Handlers = new();
        static readonly List<string> DebugLog = new();
        static readonly Queue<Action> MainThreadQueue = new();
        static readonly List<Action> DrainScratch = new(32);

        public static bool EnableDebug { get; set; }

        public static int MainThreadQueueCount
        {
            get
            {
                lock (MainThreadGate) return MainThreadQueue.Count;
            }
        }

        public static void Subscribe<T>(Action<T> handler) where T : struct
        {
            if (handler == null) return;
            lock (Gate)
            {
                if (Handlers.TryGetValue(typeof(T), out var list))
                    ((List<Action<T>>)list).Add(handler);
                else
                    Handlers[typeof(T)] = new List<Action<T>> { handler };
            }
        }

        public static void Unsubscribe<T>(Action<T> handler) where T : struct
        {
            if (handler == null) return;
            lock (Gate)
            {
                if (Handlers.TryGetValue(typeof(T), out var list))
                    ((List<Action<T>>)list).Remove(handler);
            }
        }

        public static void Publish<T>(T evt) where T : struct
        {
            Action<T>[] handlers = null;
            lock (Gate)
            {
                if (EnableDebug) DebugLog.Add($"{DateTime.UtcNow:HH:mm:ss.fff} {typeof(T).Name}");
                if (Handlers.TryGetValue(typeof(T), out var list))
                    handlers = ((List<Action<T>>)list).ToArray();
            }
            if (handlers == null) return;
            foreach (var h in handlers)
            {
                try { h(evt); }
                catch (Exception e)
                {
                    // Isolated subscriber faults stay on the bus. LogWarning so Unity Test
                    // Runner does not treat a contained handler as a process-level failure.
                    Debug.LogWarning($"EventBus {typeof(T).Name} 处理异常: {e}");
                }
            }
        }

        /// <summary>将回调安全投递到主线程延迟消费队列（供逻辑线程向 UI/表现层转发，零跨线程集合修改）。</summary>
        public static void EnqueueMainThread(Action action)
        {
            if (action == null) return;
            lock (MainThreadGate)
            {
                MainThreadQueue.Enqueue(action);
            }
        }

        /// <summary>将强类型事件回调投递到主线程延迟消费队列。</summary>
        public static void EnqueueMainThread<T>(T evt, Action<T> handler) where T : struct
        {
            if (handler == null) return;
            EnqueueMainThread(() => handler(evt));
        }

        /// <summary>在主线程排空并执行延迟队列中的回调，返回本次执行条数。</summary>
        public static int DrainMainThread(int maxActions = int.MaxValue)
        {
            if (maxActions <= 0) return 0;

            DrainScratch.Clear();
            lock (MainThreadGate)
            {
                int take = Math.Min(maxActions, MainThreadQueue.Count);
                for (int i = 0; i < take; i++)
                    DrainScratch.Add(MainThreadQueue.Dequeue());
            }

            int executed = DrainScratch.Count;
            for (int i = 0; i < executed; i++)
            {
                try { DrainScratch[i](); }
                catch (Exception e)
                {
                    Debug.LogWarning($"EventBus 主线程回调异常: {e}");
                }
            }
            DrainScratch.Clear();
            return executed;
        }

        public static int HandlerCount<T>() where T : struct
        {
            lock (Gate)
            {
                return Handlers.TryGetValue(typeof(T), out var l) ? ((List<Action<T>>)l).Count : 0;
            }
        }

        public static IReadOnlyList<string> RecentDebug
        {
            get
            {
                lock (Gate) return DebugLog.ToArray();
            }
        }

        public static void Clear()
        {
            lock (Gate)
            {
                Handlers.Clear();
                DebugLog.Clear();
            }
            lock (MainThreadGate)
            {
                MainThreadQueue.Clear();
            }
        }
    }

    // ---------- 事件定义 ----------

    public struct UnitSpawned { public int UnitId; public int OwnerId; public string DefId; }
    public struct UnitDied { public int UnitId; public int OwnerId; public string DefId; public int KillerId; }
    public struct UnitDamaged { public int UnitId; public float Amount; public float RemainingHp; }
    public struct ResourceChanged { public int OwnerId; public int Amount; public int TacticalPoints; }
    public struct CaptureProgress { public int StructureId; public int OwnerId; public float Progress; }
    public struct StructureCaptured { public int StructureId; public int OwnerId; public string Kind; }
    public struct IntelPurchased { public int OwnerId; public string CardId; public bool IsFake; public int Tier; }
    public struct CardActivated { public int OwnerId; public string CardId; public bool Backfired; }
    public struct GameEnded { public int WinnerId; public string Reason; public int FinalScore; }
    public struct TickAdvanced { public int Tick; }
}
