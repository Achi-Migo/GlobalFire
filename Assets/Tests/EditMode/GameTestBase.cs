using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Economy;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 测试基础设施：统一的数据加载与每局清理，保证用例之间无状态泄漏。
    /// </summary>
    public abstract class GameTestBase
    {
        protected DataManager Data;

        [SetUp]
        public void BaseSetUp()
        {
            EventBus.Clear();
            UnitRuntime.ResetIds();
            Data = new DataManager(TestPaths.DataDir);
            Data.Load();
        }

        [TearDown]
        public void BaseTearDown()
        {
            EventBus.Clear();
        }

        protected GameWorld NewWorld(ulong seed, params (int id, string faction)[] players)
        {
            var w = new GameWorld(Data, seed);
            foreach (var p in players)
                w.AddPlayer(p.id, p.faction, $"P{p.id}");
            return w;
        }

        protected static void Advance(GameWorld w, int ticks)
        {
            for (int i = 0; i < ticks && !w.IsOver; i++) w.Step();
        }
    }

    public static class TestPaths
    {
        /// <summary>
        /// 用 Application.dataPath 推导，避免工作目录差异导致加载失败。
        /// dataPath 在编辑器下指向 &lt;project&gt;/Assets。
        /// </summary>
        public static string DataDir =>
            System.IO.Path.Combine(UnityEngine.Application.dataPath, "Data");

        public static bool Exists => System.IO.Directory.Exists(DataDir);
    }
}
