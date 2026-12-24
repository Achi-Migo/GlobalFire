using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Net
{
    /// <summary>
    /// 联机会话状态。刻意与 Photon SDK 解耦：
    /// 状态机本身不 import 任何 Photon 类型，因此可以脱离真实网络做单元测试。
    /// </summary>
    public enum SessionState
    {
        Offline,        // 单机
        Lobby,          // 已启动，等待创建/加入房间
        Connecting,     // 正在连接
        WaitingPeers,   // 已入房，等待对端与开局握手载荷
        Ready,          // 握手完成，双端开局参数已对齐
        InMatch,        // 对局中
        Disconnected,   // 掉线
        Ended           // 对局结束
    }

    /// <summary>
    /// Host 权威开局握手载荷：保证 Host 与 Client 以完全一致的随机种子、双方阵营、
    /// 地图、天气与逻辑仿真步频启动确定性世界，消除开局分叉。
    /// </summary>
    [Serializable]
    public struct MatchHandshake : IEquatable<MatchHandshake>
    {
        public ulong Seed;
        public string P0FactionId;
        public string P1FactionId;
        public string MapId;
        public string WeatherId;
        public int SimHz;
        /// <summary>对局模式 id（gamemodes.json）；双端必须一致。空值归一化为数据默认模式。</summary>
        public string GameModeId;

        public bool IsValid =>
            Seed != 0 &&
            !string.IsNullOrEmpty(P0FactionId) &&
            !string.IsNullOrEmpty(P1FactionId) &&
            !string.IsNullOrEmpty(MapId) &&
            !string.IsNullOrEmpty(WeatherId) &&
            SimHz > 0;

        public MatchHandshake Normalized(string defaultP0 = "china", string defaultP1 = "italy") => new MatchHandshake
        {
            Seed = Seed == 0 ? 1UL : Seed,
            P0FactionId = string.IsNullOrEmpty(P0FactionId) ? defaultP0 : P0FactionId,
            P1FactionId = string.IsNullOrEmpty(P1FactionId) ? defaultP1 : P1FactionId,
            MapId = string.IsNullOrEmpty(MapId) ? "mediterranean_sun" : MapId,
            WeatherId = string.IsNullOrEmpty(WeatherId) ? "sunny_coast" : WeatherId,
            SimHz = SimHz > 0 ? SimHz : 10,
            GameModeId = string.IsNullOrEmpty(GameModeId) ? GlobalFire.Core.GameModeIds.ClassicRa2 : GameModeId
        };

        /// <summary>生成非硬编码的对局随机种子（保证非 0）。</summary>
        public static ulong GenerateSeed(ulong salt = 0)
        {
            ulong hi = unchecked((ulong)DateTime.UtcNow.Ticks);
            ulong lo = unchecked((ulong)(uint)Environment.TickCount);
            ulong guid = BitConverter.ToUInt64(Guid.NewGuid().ToByteArray(), 0);
            ulong seed = hi ^ (lo << 21) ^ guid ^ (salt * 0x9E3779B97F4A7C15UL);
            return seed == 0 ? 1UL : seed;
        }

        public bool Equals(MatchHandshake other) =>
            Seed == other.Seed &&
            P0FactionId == other.P0FactionId &&
            P1FactionId == other.P1FactionId &&
            MapId == other.MapId &&
            WeatherId == other.WeatherId &&
            SimHz == other.SimHz &&
            GameModeId == other.GameModeId;

        public override bool Equals(object obj) => obj is MatchHandshake other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Seed, P0FactionId, P1FactionId, MapId, WeatherId, SimHz, GameModeId);
    }

    /// <summary>
    /// 玩家指令。设计文档要求"指令层走 Rpc，状态层低频同步"，
    /// 因此所有玩家操作都必须序列化成这些结构再传输。
    /// </summary>
    [Serializable]
    public struct MoveCommand
    {
        public int PlayerId;
        public int Tick;
        public int UnitId;
        public float TargetX;
        public float TargetY;

        public Vector2 Target => new Vector2(TargetX, TargetY);
    }

    [Serializable]
    public struct TrainCommand
    {
        public int PlayerId;
        public int Tick;
        public string DefId;
        public float SpawnX;
        public float SpawnY;
    }

    [Serializable]
    public struct BuildCommand
    {
        public int PlayerId;
        public int Tick;
        public string DefId;
        public float PosX;
        public float PosY;
    }

    [Serializable]
    public struct CardCommand
    {
        public int PlayerId;
        public int Tick;
        public string CardId;
        public float TargetX;
        public float TargetY;
    }

    /// <summary>
    /// 攻击移动指令（A+左键）。传输字段与 MoveCommand 相同，语义不同：
    /// 单位沿路主动索敌，到达目标点后清除状态。
    /// </summary>
    [Serializable]
    public struct AttackMoveCommand
    {
        public int PlayerId;
        public int Tick;
        public int UnitId;
        public float TargetX;
        public float TargetY;

        public Vector2 Target => new Vector2(TargetX, TargetY);
    }

    /// <summary>
    /// 批量移动指令：把框选的多个单位聚合成单条指令，避免 MaxCommandsPerTick 限流静默丢包。
    /// </summary>
    [Serializable]
    public struct MoveBatchCommand
    {
        public int PlayerId;
        public int Tick;
        public int[] UnitIds;
        public float TargetX;
        public float TargetY;
        public string OrderMeta;
    }

    /// <summary>
    /// 批量攻击移动指令（A+左键框选多单位）。
    /// </summary>
    [Serializable]
    public struct AttackMoveBatchCommand
    {
        public int PlayerId;
        public int Tick;
        public int[] UnitIds;
        public float TargetX;
        public float TargetY;
    }

    /// <summary>指令种类标记，用于统一传输与校验。</summary>
    /// <remarks>
    /// AttackMove 与 Move 的传输字段完全相同（IntA=单位id，X/Y=目标点），
    /// 仅语义不同：Move 全程不索敌，AttackMove 沿路主动索敌。
    /// 追加在枚举末尾保持既有数值不变，CommandRelay 按枚举值序列化，老版本兼容。
    /// GF-P1-05 追加（classic_ra2 经典建造）：Deploy（IntA=单位 id，基地车展开/建造厂收起）、
    /// ConstructStart / ConstructPause / ConstructCancel（StrA=建筑 DefId）；放置复用 Build（StrA=DefId，X/Y=位置）。
    /// </remarks>
    public enum CommandKind { Move, Train, Build, Card, AttackMove, MoveBatch, AttackMoveBatch, CancelTrain, Repair, Sell, Deploy, ConstructStart, ConstructPause, ConstructCancel }

    /// <summary>
    /// 统一指令载体。实际传输时序列化为这个结构，
    /// 服务端收到后按 Kind 分派。
    /// </summary>
    [Serializable]
    public struct PlayerCommand
    {
        public CommandKind Kind;
        public int PlayerId;
        public int Tick;

        // 通用字段（避免装箱，按 Kind 解释）
        public int IntA;        // 单位 id / 无用
        public int[] UnitIds;   // 批量移动单位 id 列表（MoveBatch / AttackMoveBatch）
        public string StrA;     // DefId / CardId / OrderMeta
        public float X;
        public float Y;
    }

    /// <summary>
    /// 指令工厂：把具体指令结构转成 PlayerCommand，便于统一传输。
    /// 反向转换在服务端做，保证客户端无法篡改语义。
    /// </summary>
    public static class CommandCodec
    {
        public static PlayerCommand FromMove(MoveCommand c) => new PlayerCommand
        {
            Kind = CommandKind.Move, PlayerId = c.PlayerId, Tick = c.Tick,
            IntA = c.UnitId, X = c.TargetX, Y = c.TargetY
        };

        public static PlayerCommand FromTrain(TrainCommand c) => new PlayerCommand
        {
            Kind = CommandKind.Train, PlayerId = c.PlayerId, Tick = c.Tick,
            StrA = c.DefId, X = c.SpawnX, Y = c.SpawnY
        };

        public static PlayerCommand FromBuild(BuildCommand c) => new PlayerCommand
        {
            Kind = CommandKind.Build, PlayerId = c.PlayerId, Tick = c.Tick,
            StrA = c.DefId, X = c.PosX, Y = c.PosY
        };

        public static PlayerCommand FromCard(CardCommand c) => new PlayerCommand
        {
            Kind = CommandKind.Card, PlayerId = c.PlayerId, Tick = c.Tick,
            StrA = c.CardId, X = c.TargetX, Y = c.TargetY
        };

        /// <summary>攻击移动与 Move 共用传输字段（IntA=单位id，X/Y=目标点），仅 Kind 不同。</summary>
        public static PlayerCommand FromAttackMove(AttackMoveCommand c) => new PlayerCommand
        {
            Kind = CommandKind.AttackMove, PlayerId = c.PlayerId, Tick = c.Tick,
            IntA = c.UnitId, X = c.TargetX, Y = c.TargetY
        };

        public static PlayerCommand FromMoveBatch(MoveBatchCommand c) => new PlayerCommand
        {
            Kind = CommandKind.MoveBatch, PlayerId = c.PlayerId, Tick = c.Tick,
            UnitIds = c.UnitIds, StrA = c.OrderMeta, X = c.TargetX, Y = c.TargetY
        };

        public static PlayerCommand FromAttackMoveBatch(AttackMoveBatchCommand c) => new PlayerCommand
        {
            Kind = CommandKind.AttackMoveBatch, PlayerId = c.PlayerId, Tick = c.Tick,
            UnitIds = c.UnitIds, X = c.TargetX, Y = c.TargetY
        };

        /// <summary>把通用指令还原为具体结构，供服务端执行。</summary>
        public static MoveCommand ToMove(PlayerCommand c) => new MoveCommand
        {
            PlayerId = c.PlayerId, Tick = c.Tick,
            UnitId = c.IntA, TargetX = c.X, TargetY = c.Y
        };

        /// <summary>把攻击移动通用指令还原为具体结构。</summary>
        public static AttackMoveCommand ToAttackMove(PlayerCommand c) => new AttackMoveCommand
        {
            PlayerId = c.PlayerId, Tick = c.Tick,
            UnitId = c.IntA, TargetX = c.X, TargetY = c.Y
        };

        public static MoveBatchCommand ToMoveBatch(PlayerCommand c) => new MoveBatchCommand
        {
            PlayerId = c.PlayerId, Tick = c.Tick,
            UnitIds = c.UnitIds, OrderMeta = c.StrA, TargetX = c.X, TargetY = c.Y
        };

        public static AttackMoveBatchCommand ToAttackMoveBatch(PlayerCommand c) => new AttackMoveBatchCommand
        {
            PlayerId = c.PlayerId, Tick = c.Tick,
            UnitIds = c.UnitIds, TargetX = c.X, TargetY = c.Y
        };
    }
}
