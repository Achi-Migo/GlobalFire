/**
 * ---
 * name: gf-architect-team
 * description: GlobalFire 架构师主控并行调研与方案编排工作流：按模块并行派发专业 Agent 评估需求并汇总架构方案与任务拆解
 * when_to_use: 当 CEO 提出新需求或启动 P2-P5 某阶段开发，需要架构师统筹多模块并行调研、接口对齐与任务拆解时使用
 * phase: Recon -- 并行派发 5 个专业模块 Agent 盘点现状与冲突点
 * phase: Synthesis -- 架构师汇总接口契约、依赖顺序与可执行工单
 * ---
 */

const MODULES = [
  {
    id: "sim-core",
    focus: "确定性模拟核心（Assets/Scripts/GameWorld.cs, MapBuilder.cs, Combat/, Economy/, Cards/, Intel/, Nav/, Units/）",
    angle: "检查状态机、固定步长确定性、数值配置化、静态状态隔离以及对现有 115 EditMode 测试的影响",
  },
  {
    id: "net-fusion",
    focus: "Photon Fusion 联机同步（Assets/Scripts/Net/, tools/ivt/）",
    angle: "检查 CommandRelay、CommandTypes、CommandValidator/Executor、CommandScheduler、WorldChecksum、服务端权威随机与重连恢复影响",
  },
  {
    id: "rts-ux",
    focus: "RTS 操控、相机与 UI/大厅（Assets/Scripts/UI/, Assets/Scripts/Presentation/Contracts/）",
    angle: "检查 PlayerController、RtsCamera、HudModel/HudRenderer、PresentationFrame 只读契约与交互完整性",
  },
  {
    id: "presentation-audio",
    focus: "表现层与视听资产（Assets/Scripts/Presentation/, Assets/Art/, Assets/Settings/）",
    angle: "检查 URP 合规、对象池与材质预算、TokenMesh/TerrainView/BattleFeedback 扩展性与跨平台 Shader 风险",
  },
  {
    id: "qa-steam-gate",
    focus: "测试门禁、CI 与跨平台发售就绪度（ci.sh, tools/, .githooks/, Assets/Tests/, Assets/Editor/）",
    angle: "检查测试覆盖缺口、ArchitectureGate/check_gates 规则约束、三平台构建与 Steam 发售级质量门禁要求",
  },
];

export default async function gfArchitectTeam(args) {
  const goal =
    (typeof args?.objective === "string" && args.objective.trim()) ||
    (typeof args?.query === "string" && args.query.trim()) ||
    "推进 GlobalFire P2（双人 1v1 完整整局与操控闭环），并为后续 P3-P5 本地达到 Steam 发售品质做好架构准备";

  const reports = await Promise.all(
    MODULES.map((mod) =>
      host
        .agent(
          [
            `你是 GlobalFire 项目的【${mod.id}】模块负责人（向主控架构师 Winston 汇报）。`,
            `CEO 目标：${goal}`,
            `你的职责范围：${mod.focus}`,
            `审查重点：${mod.angle}`,
            "请先阅读 AGENTS.md 与 _bmad-output/program-globalfire/program-globalfire.md，然后检索并阅读你负责目录下的真实源码，给出简洁、带精确文件路径与行号的结论：",
            "1. 现状与已发现阻塞/隐患（列出 file:line）；",
            "2. 为满足 CEO 目标需要改动的具体文件与跨模块接口需求；",
            "3. 需要架构师协调的冲突点与建议新增测试。",
            "严禁修改任何文件，也不要虚构未读过的文件或符号。用简体中文输出。",
          ].join("\n"),
          { label: `Recon/${mod.id}`, readonly: true },
        )
        .wait(),
    ),
  );

  const sections = reports.map((r, i) => {
    const mod = MODULES[i];
    if (r.status === "completed") return `## 模块汇报：${mod.id}\n${r.text}`;
    return `## 模块汇报：${mod.id}\n（Agent ${r.status}：${r.text || "无返回原因"}）`;
  });

  const synth = await host
    .agent(
      [
        "你是 GlobalFire 主控系统架构师 Winston，直接向 CEO 汇报。",
        `CEO 目标：${goal}`,
        "请基于以下 5 个专业模块负责人的真实调研汇报，输出一份可直接落地的技术执行方案（简体中文）：",
        "1. 跨模块架构决策与接口契约（明确谁写哪些文件，避免写冲突）；",
        "2. 按依赖排序的任务批次（Batch 1/2/3...，每批标明可并行子任务与写入范围）；",
        "3. 需要 CEO 拍板的业务/体验取舍（若无则写“无需 CEO 额外拍板，可直接执行”）；",
        "4. 验收门禁命令清单。",
        "不要修改文件。\n",
        sections.join("\n\n"),
      ].join("\n"),
      { label: "Synthesis/architect-winston", readonly: true },
    )
    .wait();

  return synth.status === "completed" ? synth.text : sections.join("\n\n");
}
