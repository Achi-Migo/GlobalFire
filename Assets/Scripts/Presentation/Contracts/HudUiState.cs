using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Net;

namespace GlobalFire.Presentation
{
    /// <summary>
    /// 主线程可变 UI / 大厅 / 选中与通知状态容器。
    /// 从 BattleView 静态契约拆出，支持独立实例化测试并保持只读表现帧与 UI 状态分离。
    /// </summary>
    public sealed class HudUiState
    {
        public const int MaxNotices = 5;

        public PresentationFrame Frame;
        public Action<PlayerCommand> Submit;
        public Func<Vector2, bool> OverHud; // bottom-left screen coordinates

        public int SelectedId = -1;
        public List<int> SelectedIds { get; } = new();
        public string PendingCardId;
        public string PendingBuildId;
        /// <summary>攻击移动待命标志（A 键武装）：置位后下一次左键落点提交 AttackMove 指令。</summary>
        public bool PendingAttackMove;
        public bool PendingRepair;
        public bool PendingSell;

        public bool CanControlMatch;
        public bool IsPaused;
        public float SimSpeed = 1f;
        public bool AiAssist = true;
        public bool SoundEnabled;
        public bool ShowLobby;
        public string LobbySessionName = "GlobalFireMatch";
        public string LobbyFactionId = "china";
        public bool LobbyHuman10Hz = true;
        public int AiDifficultyLevel = 1; // 0=Easy, 1=Normal, 2=Hard
        public string LobbyStatusText = "";
        public string ActiveMapId = "mediterranean_sun";
        public string ActiveWeatherId = "sunny_coast";

        public Action TogglePause;
        public Action<float> SetSpeed;
        public Action ToggleAiAssist;
        public Action ToggleSound;
        public Action RestartMatch;
        public Action NotifyHumanInput;
        public Action<int, string, string, bool> ApplyLobbyConfig;
        public Action<int> SelectTab;
        public bool IsRebindingKey;

        public List<string> Notices { get; } = new();

        public void PushNotice(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            Notices.Add(msg);
            while (Notices.Count > MaxNotices) Notices.RemoveAt(0);
        }

        public void Reset()
        {
            Frame = null;
            Submit = null;
            OverHud = null;
            SelectedId = -1;
            SelectedIds.Clear();
            PendingCardId = null;
            PendingBuildId = null;
            PendingAttackMove = false;
            PendingRepair = false;
            PendingSell = false;
            CanControlMatch = false;
            IsPaused = false;
            SimSpeed = 1f;
            AiAssist = true;
            SoundEnabled = false;
            ShowLobby = false;
            LobbyStatusText = "";
            AiDifficultyLevel = 1;
            ActiveMapId = "mediterranean_sun";
            ActiveWeatherId = "sunny_coast";
            TogglePause = null;
            SetSpeed = null;
            ToggleAiAssist = null;
            ToggleSound = null;
            RestartMatch = null;
            NotifyHumanInput = null;
            ApplyLobbyConfig = null;
            SelectTab = null;
            IsRebindingKey = false;
            Notices.Clear();
        }
    }
}
