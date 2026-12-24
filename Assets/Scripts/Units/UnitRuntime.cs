using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;

namespace GlobalFire.Units
{
    public enum UnitState { Idle, MoveToMine, Mining, ReturnToRefinery, Fighting, Dead }

    /// <summary>
    /// 纯逻辑单位：不依赖 MonoBehaviour，可在无图形环境下确定性跑测试。
    /// </summary>
    public class UnitRuntime
    {
        static int _nextId = 1;
        public static void ResetIds() => _nextId = 1;

        public int Id { get; private set; }
        public string DefId { get; }
        public UnitDef Def { get; }
        public int OwnerId { get; private set; }

        /// <summary>变更归属（classic_ra2 工程师占领建筑）。GF-P1-08。</summary>
        public void ChangeOwner(int ownerId)
        {
            OwnerId = ownerId;
            TargetUnitId = -1;
            Repairing = false;
        }

        public float Hp { get; private set; }
        public float MaxHp { get; private set; }
        public Vector2 Position;
        public Vector2 Velocity;
        public bool IsBuilding => Def.speed <= 0f;

        public UnitState State = UnitState.Idle;
        public int TargetUnitId = -1;
        public Vector2 MoveTarget;
        public bool HasMoveOrder;

        // ---- 攻击移动（A+左键 / attack-move）----
        // 语义区别于纯移动与纯攻击：
        //   纯移动（HasMoveOrder）      ：只走到目标点，全程不索敌；
        //   纯攻击（TargetUnitId>=0）   ：锁定单一目标，目标死亡即停；
        //   攻击移动（HasAttackMoveOrder）：沿路主动索敌，进入武器射程的敌人自动开火，
        //   击杀或目标丢失后继续前往目标点；距目标点小于阈值则清除状态转为待命。
        /// <summary>攻击移动目标点。</summary>
        public Vector2 AttackMoveTarget;
        /// <summary>是否处于攻击移动状态。</summary>
        public bool HasAttackMoveOrder;

        public float AttackCooldown;
        public float StunUntil;
        public float SlowUntil;
        public float SlowFactor = 1f;
        public float ArmorBoostUntil;

        // 矿车专用
        public int CarryAmount;
        public float CarryFraction;     // 采集小数累计，防止每 tick 取整归零
        public bool MineTrip;           // true=去矿, false=回精炼厂
        public int AssignedMineId = -1;
        public bool Repairing;
        public float RepairCostAccum;

        public bool IsDead => State == UnitState.Dead || Hp <= 0f;

        public UnitRuntime(UnitDef def, int ownerId, Vector2 pos, float hpBonus = 0f)
            : this(_nextId++, def, ownerId, pos, hpBonus)
        {
        }

        public UnitRuntime(int id, UnitDef def, int ownerId, Vector2 pos, float hpBonus = 0f)
        {
            Id = id;
            DefId = def.id;
            Def = def;
            OwnerId = ownerId;
            MaxHp = def.hp * (1f + hpBonus);
            Hp = MaxHp;
            Position = pos;
            AttackCooldown = 0f;
        }

        public void ApplyDamage(float amount)
        {
            if (IsDead) return;
            Hp -= amount;
            EventBus.Publish(new UnitDamaged { UnitId = Id, Amount = amount, RemainingHp = Hp });
            if (Hp <= 0f)
            {
                Hp = 0f;
                State = UnitState.Dead;
            }
        }

        /// <summary>仅供测试与调试：直接设置生命值（运行时应通过 ApplyDamage/Heal）</summary>
        public void SetHpForTest(float hp)
        {
            Hp = Mathf.Clamp(hp, 0f, MaxHp);
            if (Hp <= 0f) State = UnitState.Dead;
        }

        public void Heal(float amount)
        {
            if (IsDead) return;
            Hp = Mathf.Min(MaxHp, Hp + amount);
        }

        public bool CanAttack(GameClock clock) =>
            AttackCooldown <= clock.Now && !IsDead && Def.damage > 0 && !IsStunned(clock);

        public void BeginAttack(GameClock clock)
        {
            var interval = Def.attackInterval;
            if (interval <= 0f) return;
            AttackCooldown = clock.Now + interval;
        }

        public bool IsStunned(GameClock clock) => clock.Now < StunUntil;
        public bool IsSlowed(GameClock clock) => clock.Now < SlowUntil;
        public bool HasArmorBoost(GameClock clock) => clock.Now < ArmorBoostUntil;

        public float CurrentSpeed(GameClock clock) =>
            IsSlowed(clock) ? Def.speed * SlowFactor : Def.speed;

        /// <summary>从 WorldSnapshot 无损恢复单位全部可变字段，不触碰静态 ID 计数器与事件总线。</summary>
        public void RestoreSnapshotState(
            float restoredHp,
            float restoredMaxHp,
            Vector2 position,
            Vector2 velocity,
            UnitState state,
            int targetUnitId,
            Vector2 moveTarget,
            bool hasMoveOrder,
            Vector2 attackMoveTarget,
            bool hasAttackMoveOrder,
            float attackCooldown,
            float stunUntil,
            float slowUntil,
            float slowFactor,
            float armorBoostUntil,
            int carryAmount,
            float carryFraction,
            bool mineTrip,
            int assignedMineId,
            bool repairing = false,
            float repairCostAccum = 0f)
        {
            MaxHp = restoredMaxHp;
            Hp = restoredHp;
            Position = position;
            Velocity = velocity;
            State = state;
            TargetUnitId = targetUnitId;
            MoveTarget = moveTarget;
            HasMoveOrder = hasMoveOrder;
            AttackMoveTarget = attackMoveTarget;
            HasAttackMoveOrder = hasAttackMoveOrder;
            AttackCooldown = attackCooldown;
            StunUntil = stunUntil;
            SlowUntil = slowUntil;
            SlowFactor = slowFactor;
            ArmorBoostUntil = armorBoostUntil;
            CarryAmount = carryAmount;
            CarryFraction = carryFraction;
            MineTrip = mineTrip;
            AssignedMineId = assignedMineId;
            Repairing = repairing;
            RepairCostAccum = repairCostAccum;
        }
    }

    /// <summary>固定步长游戏时钟。逻辑层只用它，不用 Time.deltaTime（确定性要求）。</summary>
    public class GameClock
    {
        public const float TileSize = 1f;
        public float FixedStep { get; }
        public float Now => Tick * FixedStep;
        public int Tick { get; private set; }
        public float Elapsed => Now;

        public GameClock(float fixedStep = 0.1f, int startTick = 0)
        {
            FixedStep = fixedStep;
            Tick = startTick;
        }

        public void Advance() => Tick++;
        public void Reset() => Tick = 0;
        public void Restore(int tick) => Tick = tick;
    }
}
