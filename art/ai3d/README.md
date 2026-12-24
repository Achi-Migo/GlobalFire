# art/ai3d — Phase A3：AI 图生3D 源文件（2026-12-24 试验）

每个定义一个目录：`<defId>_concept_a3.jpg`（AI 概念图，图生3D 的输入）、`<defId>_trellis.glb`（TRELLIS 原始输出，带 2048² 贴图）、`ai3d.json`（提示词、生成参数、导入/拆件/阵营色参数）。
母版由 `python3 -B tools/art/art_pipeline.py master --def <defId>` 自动走 `tools/art/blender/masters/gf_ai_mesh.py`（本目录存在 ai3d.json 时），烘焙用 `bake --def <defId> --wire --paint-style ai3d`。

| 项 | 内容 |
| --- | --- |
| 概念图 | Grok Bot GenerateImage，仅文字提示词（全文见各 ai3d.json `conceptPrompt`），无参考图；每个定义 3 个变体，选第 1 个。原创设计，未上传/引用任何红警2/Westwood/EA 素材。 |
| 图生3D | Microsoft TRELLIS（TRELLIS-image-large），Hugging Face 公共 Space `trellis-community/TRELLIS`（https://huggingface.co/spaces/trellis-community/TRELLIS），gradio_client 2.7.2 匿名调用，无账号、无 token、无付费。 |
| 授权 | TRELLIS 代码与权重 MIT（https://github.com/microsoft/TRELLIS/blob/main/LICENSE，2026-12-24 核对），输出可商用。 |
| 参数 | seed 7，ss 7.5/12，slat 3.0/12，mesh_simplify 0.9，texture_size 2048。 |
| 耗时 | 灰熊 71.4 s、发电厂 89.8 s（含排队）；Blender 导入+清理约 10 s；烘焙 72–83 s / 30 s（CPU）。 |

其他候选（2026-12-24 实测/核对）：
- `microsoft/TRELLIS.2`（MIT）：匿名调用被拒——`gradio_client.exceptions.AppError: You have exceeded your ZeroGPU runs limit. Authenticate with a Hugging Face token for more quota - https://huggingface.co/settings/tokens`；第二次：`The requested GPU duration (360s) is larger than the maximum allowed. Subscribe to Hugging Face PRO to allow GPU tasks up to 40 min`。
- Tencent Hunyuan3D-2.1（Space 运行中，未调用）：Tencent Hunyuan 3D 2.1 Community License——**不适用于欧盟、英国、韩国**（Territory 限制）；发布日前一月 MAU > 100 万需另向腾讯申请许可。若游戏面向全球发行，这条授权有风险，暂不采用。
- Stable Fast 3D：许可证页面需要登录（huggingface.co 返回 401），未核实，未使用；TripoSR 官方 Space 当前 RUNTIME_ERROR。
