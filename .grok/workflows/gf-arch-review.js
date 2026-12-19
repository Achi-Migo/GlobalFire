/**
 * ---
 * name: gf-arch-review
 * description: GlobalFire 并行架构与红线审查工作流：从确定性线程安全、数据驱动契约、测试门禁三个视角并行评审当前改动
 * when_to_use: 每次完成一轮模块开发或准备提交前，由架构师调度并行评审本地改动是否符合发售级标准
 * phase: Checks -- 运行本地静态门禁与 Harness 基线自检
 * phase: Review -- 并行 3 视角代码审查并汇总阻断项
 * ---
 */

const LENSES = [
  {
    id: "determinism-thread",
    prompt:
      "检查当前 git diff 及修改文件：重点排查逻辑线程与主线程共享状态竞争（如 EventBus、static 字段、CommandRelay 锁与 volatile）、浮点数/集合遍历顺序非确定性、客户端使用 Random.Range、以及逻辑与表现层越界引用。",
  },
  {
    id: "data-and-architecture",
    prompt:
      "检查当前 git diff 及修改文件：重点排查硬编码数值（hp/damage/cost/cooldown/duration/概率等未走 JSON）、Assets/Data 与 Assets/Resources/Data 是否同步、Assets 下 .meta 是否成对、以及是否引入 HDRP 或破坏 URP 性能预算。",
  },
  {
    id: "tests-and-contracts",
    prompt:
      "检查当前 git diff 及修改文件：重点排查边界条件（人口上限、矿车状态循环、断线/空值、重开清理）、是否破坏现有 115 EditMode + 6 PlayMode 契约，以及新增行为是否补齐对应单元测试与验收证据。",
  },
];

export default async function gfArchReview(args) {
  const rev = typeof args?.rev === "string" && /^[\w./^~-]+$/.test(args.rev) ? args.rev : null;
  const diffCmd = rev ? `git --no-pager diff ${rev}` : "git --no-pager diff && git --no-pager status --short";

  const [gateRes, ...reviews] = await Promise.all([
    host.run("python3 -B .githooks/check_gates.py pre-commit").wait(),
    ...LENSES.map((lens) =>
      host
        .agent(
          [
            `你是 GlobalFire 架构审查员（视角：${lens.id}）。`,
            `先运行 \`${diffCmd}\` 查看当前工程改动，再读取相关上下文文件（注意不要修改任何文件）。`,
            lens.prompt,
            "按 `文件路径:行号 - 问题描述 - 修复建议` 列出所有阻断/风险项；若无问题明确说明“未发现阻断问题”。用简体中文。",
          ].join("\n"),
          { label: `Review/${lens.id}`, readonly: true },
        )
        .wait(),
    ),
  ]);

  const gateSummary = `## 静态门禁结果 (exit=${gateRes.exit?.code ?? gateRes.exit})\n\`\`\`\n${(gateRes.text || "").trim()}\n\`\`\``;
  const lensText = reviews.map((r, i) =>
    r.status === "completed"
      ? `## 视角：${LENSES[i].id}\n${r.text}`
      : `## 视角：${LENSES[i].id}\n（审查失败 ${r.status}：${r.text || "未知"}）`,
  );

  const merged = await host
    .agent(
      [
        "你是主控架构师 Winston，请合并以下门禁输出与 3 个独立审查视角，给出最终结论（PASS / BLOCK）与去重后的必改清单（简体中文）：",
        gateSummary,
        ...lensText,
      ].join("\n\n"),
      { label: "Review/architect-verdict", readonly: true },
    )
    .wait();

  return merged.status === "completed" ? merged.text : [gateSummary, ...lensText].join("\n\n");
}
