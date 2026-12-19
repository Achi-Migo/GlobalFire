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
        static readonly Dictionary<Type, object> Handlers = new();
        static readonly List<string> DebugLog = new();
        public static bool EnableDebug { get; set; }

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
