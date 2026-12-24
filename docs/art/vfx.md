# GlobalFire 战斗特效（VFX）说明

> 范围：表现层战斗特效，全部由 `PresentationFrame` 帧差推断，不读写模拟、不用 `UnityEngine.Random`（变化量全部是 hash(单位 id, tick, k)）。

## 1. 组成

| 部分 | 位置 |
|---|---|
| 粒子层（11 个池化 ParticleSystem，总上限 0 粒子） | `Assets/Scripts/Presentation/Feedback/VfxParticles.cs` |
| 特效配方（武器 / 命中 / 死亡 / 建筑摧毁 / 燃烧 / 建造尘土 / 采矿闪光 / 磁暴待机电弧 / 指令标记） | `Assets/Scripts/Presentation/Feedback/BattleFeedback.Vfx.cs` |
| 每个 defId 的特效配置（武器类型、枪口/命中/冒烟高度、死亡规模、占地半径） | `Assets/Art/VFX/Resources/VFX/vfx_profiles.json`（`VfxProfiles.cs` 读取） |
| 着色器 `GlobalFire/VFX/Particle`（URP 无光照、预乘 alpha、翻页帧混合） | `Assets/Art/VFX/Resources/VFX/GF_VFX_Particle.shader` |
| 程序化贴图（翻页火球 / 烟 / 火焰、碎片、焦痕、冲击波、火花、闪光、电弧、光束、指令标记） | `Assets/Art/VFX/Resources/VFX/vfx_*.png`，由 `tools/art/vfx/gen_vfx_textures.py` 生成 |

旧的球体/圆环网格特效保留在 `BattleFeedback.cs`，只在 VFX 着色器或贴图缺失时作为回退。

## 2. 贴图约定

- **预乘 alpha**：rgb = 自发光/受光颜色 × 覆盖度，a = 遮挡度；统一用 `Blend One OneMinusSrcAlpha`。同一张图既能画发光的火（a≈0，相当于叠加）又能画遮挡的烟。
- 手绘感：烟和火球是"球体并集高度场 + fbm 细节"，左上暖色主光，光照量化成 4 档软色阶（类似预渲染手绘的色块）。
- 不含任何第三方素材，脚本固定随机种子，重跑输出一致。重新生成：`python3 -B tools/art/vfx/gen_vfx_textures.py --preview <预览.png>`。
- 二进制走 Git LFS（`.gitattributes`：`Assets/Art/VFX/**/*.png`）。

## 3. 预算

- 每层粒子上限见 `VfxParticles.Caps`；满了由 Unity 丢弃新粒子，不会分配新对象。
- 延迟事件队列（命中、建筑连环爆炸、烟柱）上限 96 条，满了丢弃新事件。
- 点光源仍用原来的 6 盏光源池（`MaxFlashLights`）。
- 光束/电弧仍用原来的 48 条 LineRenderer 池。

## 4. 验证截图

`flock /tmp/gf-unity.lock python3 -B tools/art/vfx/vfx_capture.py battle <输出目录>`（中心交战现场，需先构建 Linux 版）；
`... vfx_capture.py seq <输出目录>`（固定 30 fps 的爆炸 / 建筑摧毁 / 磁暴 / 炮击 / 建造尘土 / 指令标记帧序列 + 联系表）。
这两个夹具只在设置环境变量 `GFVFXPROOF` 并用 `-gfvisual center` 启动时生效，正常对局不会触发。
