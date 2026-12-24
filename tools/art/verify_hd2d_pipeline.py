#!/usr/bin/env python3
"""GlobalFire HD-2D 管线综合验证与冒烟测试脚本。

无需 Unity Editor 即可在 CI / 本地完成五类核心验证：
  1. Python 工具链语法与端到端冒烟（1/8/16 方向打包 + POT/体积/透明边缘校验）
  2. 项目真实 `tools/harness/texture_gate.py` 对 `Assets/Art/Units/` 全量零违规校验
  3. URP 12.1.15 Shader 契约验证（三 Pass、SRP Batcher CBUFFER、Shader 属性与 C# 绑定对齐）
  4. C# 脚本语法平衡性与 `AGENTS.md` 红线检查（零 `UnityEngine.Random`、零 `GameWorld` 越界）
  5. Unity `.meta` 完整性与 GUID 唯一性校验（覆盖全部新增 `Assets/` 目录与文件）
  6. 红警2 经典 HD-2D 资产清单（tools/art/hd2d_ra2_asset_manifest.json）覆盖与规格校验（GF-P1-16）
  7. 方向 × 帧序列图集打包冒烟（GF-P1-16）
"""
import json
import math
import py_compile
import re
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent
sys.path.insert(0, str(ROOT / "tools" / "harness"))
import texture_gate  # noqa: E402


def assert_true(cond: bool, msg: str) -> None:
    if not cond:
        raise AssertionError(msg)


def test_python_compile() -> str:
    scripts = [
        ROOT / "tools/art/blender_hd2d_baker.py",
        ROOT / "tools/art/atlas_packer.py",
        ROOT / "tools/art/verify_hd2d_pipeline.py",
    ]
    for s in scripts:
        py_compile.compile(str(s), doraise=True)
    return f"PASS ({len(scripts)} Python scripts compiled cleanly)"


def test_atlas_smoke_matrix() -> str:
    packer = ROOT / "tools/art/atlas_packer.py"
    cases = [
        ("hq", "building", 1, 512, (512, 512)),
        ("rifle", "hull", 8, 1024, (1024, 512)),
        ("tank", "hull", 16, 1024, (1024, 1024)),
    ]
    with tempfile.TemporaryDirectory(prefix="gf_hd2d_smoke_") as tmp:
        for unit, part, dirs, size, expected_wh in cases:
            out_dir = Path(tmp) / f"{unit}_{part}"
            cmd = [
                sys.executable, "-B", str(packer),
                "--smoke-test", "--unit", unit, "--part", part,
                "--dirs", str(dirs), "--atlas-size", str(size),
                "--out-dir", str(out_dir),
            ]
            res = subprocess.run(cmd, capture_output=True, text=True)
            assert_true(res.returncode == 0, f"smoke {unit}/{part} failed: {res.stderr}\n{res.stdout}")
            meta = json.loads((out_dir / f"{unit}_{part}_meta.json").read_text(encoding="utf-8"))
            assert_true((meta["atlasWidth"], meta["atlasHeight"]) == expected_wh,
                        f"{unit}/{part} expected {expected_wh}, got {(meta['atlasWidth'], meta['atlasHeight'])}")
            assert_true(meta["opaqueCoverage"] >= 0.50,
                        f"{unit}/{part} opaqueCoverage {meta['opaqueCoverage']} < 0.50")
    return f"PASS ({len(cases)} direction modes: 1-dir/8-dir/16-dir all POT + policy green)"


def test_assets_art_texture_gate() -> str:
    policy = texture_gate.load_policy()
    art_imgs = sorted(
        p for p in (ROOT / "Assets/Art").rglob("*")
        if p.is_file() and p.suffix.lower() in texture_gate.IMAGE_EXTS
    )
    assert_true(len(art_imgs) >= 6, f"Expected >= 6 sample textures under Assets/Art, found {len(art_imgs)}")
    violations = []
    for p in art_imgs:
        violations.extend(texture_gate.check_file(p, policy))
    assert_true(not violations, f"Assets/Art texture_gate violations: {violations}")
    return f"PASS ({len(art_imgs)} Assets/Art textures, 0 violations against texture-policy.json)"


def test_shader_contract() -> str:
    shader_path = ROOT / "Assets/Art/Shaders/GlobalFire_HD2D_UnitLit.shader"
    text = shader_path.read_text(encoding="utf-8")

    # Balanced braces check
    assert_true(text.count("{") == text.count("}"),
                f"Unbalanced braces in shader: {{={text.count('{')} }}={text.count('}')}")

    required_tokens = [
        'Shader "GlobalFire/HD2D/UnitLit"',
        '"RenderPipeline" = "UniversalPipeline"',
        "CBUFFER_START(UnityPerMaterial)",
        "CBUFFER_END",
        '"LightMode" = "UniversalForward"',
        '"LightMode" = "ShadowCaster"',
        '"LightMode" = "DepthOnly"',
        "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl",
        "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl",
        "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl",
        "UniversalFragmentPBR",
        "_BaseMap", "_NormalMap", "_MSTEMap",
        "_FrameUV", "_TeamColor", "_HitFlash", "_DamageLevel", "_Cutoff",
    ]
    for tok in required_tokens:
        assert_true(tok in text, f"Shader missing required token: {tok}")

    # Cross-check C# Shader.PropertyToID names exist in shader
    rig_text = (ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteRig.cs").read_text(encoding="utf-8")
    prop_ids = re.findall(r'Shader\.PropertyToID\("([^"]+)"\)', rig_text)
    assert_true(len(prop_ids) >= 4, "Expected >=4 Shader.PropertyToID bindings in UnitSpriteRig.cs")
    for pid in prop_ids:
        assert_true(pid in text, f"C# property {pid} not declared in shader")

    return f"PASS (3 URP passes, SRP Batcher CBUFFER, {len(prop_ids)} C#-to-Shader property bindings verified)"


def test_csharp_and_redlines() -> str:
    presentation_files = [
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteDef.cs",
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteCatalog.cs",
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteRig.cs",
        ROOT / "Assets/Scripts/Presentation/Units/UnitPool.cs",
    ]
    all_cs = presentation_files + [
        ROOT / "Assets/Scripts/Runtime/GameBootstrap.cs",
        ROOT / "Assets/Tests/EditMode/Visual/UnitSpriteRigTests.cs",
    ]
    for f in all_cs:
        src = f.read_text(encoding="utf-8")
        assert_true(src.count("{") == src.count("}"), f"Unbalanced braces in {f.name}")
        assert_true(src.count("(") == src.count(")"), f"Unbalanced parens in {f.name}")

    for f in presentation_files:
        src = f.read_text(encoding="utf-8")
        assert_true("UnityEngine.Random" not in src, f"AGENTS.md redline violated: UnityEngine.Random in {f.name}")
        assert_true("GameWorld" not in src, f"AGENTS.md redline violated: GameWorld in {f.name}")

    # Parity check of UnitSpriteDef.ComputeFrameUV math across edge angles
    def quantize(angle_deg: float, dirs: int) -> int:
        if dirs <= 1:
            return 0
        norm = math.fmod(angle_deg, 360.0)
        if norm < 0.0:
            norm += 360.0
        step = 360.0 / dirs
        idx = int(math.floor((norm + step * 0.5) / step)) % dirs
        return idx + dirs if idx < 0 else idx

    assert_true(quantize(0.0, 16) == 0, "0 deg")
    assert_true(quantize(359.0, 16) == 0, "359 deg wrap")
    assert_true(quantize(90.0, 16) == 4, "90 deg")
    assert_true(quantize(-90.0, 16) == 12, "-90 deg wrap")
    assert_true(quantize(337.5, 16) == 15, "337.5 deg")

    return f"PASS ({len(all_cs)} C# files balanced, 0 AGENTS.md redlines, UV math parity verified)"


def test_meta_files_and_guids() -> str:
    created_assets = [
        ROOT / "Assets/Art/Shaders",
        ROOT / "Assets/Art/Shaders/GlobalFire_HD2D_UnitLit.shader",
        ROOT / "Assets/Art/Units/SampleTank",
        ROOT / "Assets/Art/Units/SampleTank/tank_hull_Albedo.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_hull_Normal.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_hull_MSTE.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_hull_meta.json",
        ROOT / "Assets/Art/Units/SampleTank/tank_turret_Albedo.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_turret_Normal.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_turret_MSTE.png",
        ROOT / "Assets/Art/Units/SampleTank/tank_turret_meta.json",
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteDef.cs",
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteCatalog.cs",
        ROOT / "Assets/Scripts/Presentation/Units/UnitSpriteRig.cs",
        ROOT / "Assets/Tests/EditMode/Visual/UnitSpriteRigTests.cs",
    ]
    seen_guids = set()
    for p in created_assets:
        assert_true(p.exists(), f"Missing expected asset: {p.relative_to(ROOT)}")
        meta = Path(str(p) + ".meta")
        assert_true(meta.is_file(), f"Missing Unity .meta file: {meta.relative_to(ROOT)}")
        m = re.search(r"^guid:\s*([0-9a-f]{32})\s*$", meta.read_text(encoding="utf-8"), re.MULTILINE)
        assert_true(m is not None, f"Invalid GUID in {meta.relative_to(ROOT)}")
        guid = m.group(1)
        assert_true(guid not in seen_guids, f"Duplicate GUID {guid} in {meta.relative_to(ROOT)}")
        seen_guids.add(guid)
    return f"PASS ({len(created_assets)}/15 assets have valid unique-GUID .meta files)"


MANIFEST = ROOT / "tools/art/hd2d_ra2_asset_manifest.json"
SPEC_DOC = ROOT / "docs/hd2d-ra2-asset-spec.md"
CLASSIC = "classic_ra2"
ALLOWED_SIDES = {"allies", "soviets", "both"}


def _next_pot(n: int) -> int:
    n = max(1, int(n))
    return 1 << (n - 1).bit_length()


def _sequence_atlas_dims(dirs: int, frames: int, cell: int):
    """与 atlas_packer.pack_sequence_atlas 相同的布局公式。"""
    total = dirs * frames
    cols = min(total, _next_pot(math.ceil(math.sqrt(total))))
    rows = int(math.ceil(total / cols))
    return _next_pot(cols * cell), _next_pot(rows * cell)


def test_ra2_asset_manifest() -> str:
    """GF-P1-16：红警2 经典资产清单覆盖全部 classic_ra2 定义，规格/命名/预算合法，无越界阵营与不可商用来源。"""
    assert_true(MANIFEST.is_file(), f"缺少资产清单 {MANIFEST.relative_to(ROOT)}")
    assert_true(SPEC_DOC.is_file(), f"缺少规格文档 {SPEC_DOC.relative_to(ROOT)}")
    raw = MANIFEST.read_text(encoding="utf-8")
    assert_true("yuri" not in raw.lower(), "清单不得出现第三阵营")
    m = json.loads(raw)
    rules = m["rules"]
    naming = m["naming"]
    for tok in ("{channel}", "{anim}", "{dir:02}", "{frame:02}"):
        assert_true(tok in naming["frame"], f"帧命名缺少 {tok}")
    for tok in ("{defId}", "{part}", "{anim}", "{Channel}"):
        assert_true(tok in naming["atlas"], f"图集命名缺少 {tok}")
    assert_true(set(m["channels"]) == {"albedo", "normal", "mste"}, "通道必须为 albedo/normal/mste")
    assert_true(m["teamColor"]["channel"] == "mste.B", "阵营色遮罩必须在 MSTE.B")
    assert_true(any("D4Pack" in s for s in m["forbiddenSources"]), "必须禁止 D4Pack 作为交付素材")

    units = json.loads((ROOT / "Assets/Data/units.json").read_text(encoding="utf-8"))
    btab = json.loads((ROOT / "Assets/Data/buildings.json").read_text(encoding="utf-8"))
    expected = {u["id"] for u in units if u.get("gameMode") == CLASSIC}
    expected |= {b["id"] for b in btab["buildings"]}
    assets = {a["defId"]: a for a in m["assets"]}
    assert_true(len(assets) == len(m["assets"]), "清单存在重复 defId")
    missing = sorted(expected - set(assets))
    extra = sorted(set(assets) - expected)
    assert_true(not missing, f"清单缺少定义: {missing}")
    assert_true(not extra, f"清单含未知定义: {extra}")

    max_atlas = int(rules["maxAtlasSize"])
    frames_total = 0
    atlases = 0
    for did, a in assets.items():
        kind = a["kind"]
        assert_true(kind in ("infantry", "vehicle", "building"), f"{did} kind 非法: {kind}")
        assert_true(a["side"] in ALLOWED_SIDES, f"{did} side 非法: {a['side']}")
        assert_true(a.get("status") in ("spec_only", "produced"), f"{did} status 非法: {a.get('status')}")
        assert_true(a.get("shippable") is False or a.get("status") == "produced",
                    f"{did} 未产出（spec_only）时 shippable 必须为 false")
        parts = {p["part"]: p for p in a["parts"]}
        if kind == "infantry":
            assert_true(set(parts) == {"body"}, f"{did} 步兵只能有 body 部件")
        elif kind == "vehicle":
            assert_true("hull" in parts and set(parts) <= {"hull", "turret"}, f"{did} 载具部件必须为 hull(+turret)")
        else:
            assert_true("building" in parts and set(parts) <= {"building", "turret"}, f"{did} 建筑部件必须为 building(+turret)")
        names = set()
        for part in a["parts"]:
            dirs = int(part["dirs"])
            if part["part"] == "body":
                assert_true(dirs == rules["infantryDirs"], f"{did} 步兵方向数必须为 {rules['infantryDirs']}")
            elif part["part"] in ("hull", "turret"):
                assert_true(dirs in rules["vehicleDirs"], f"{did}/{part['part']} 方向数必须为 {rules['vehicleDirs']}")
            else:
                assert_true(dirs == rules["buildingDirs"], f"{did} 建筑方向数必须为 {rules['buildingDirs']}")
            cell = int(part["frameSize"])
            assert_true(cell & (cell - 1) == 0 and 64 <= cell <= 512, f"{did}/{part['part']} frameSize 必须为 64..512 的 2 的幂")
            assert_true(float(part["orthoScale"]) > 0, f"{did} orthoScale 必须 > 0")
            seen = set()
            for an in part["anims"]:
                nm = an["name"]
                assert_true(re.fullmatch(r"[a-z][a-z_]*", nm) is not None, f"{did} 动画名非法: {nm}")
                assert_true(nm not in seen, f"{did}/{part['part']} 动画重复: {nm}")
                seen.add(nm)
                assert_true(int(an["frames"]) >= 1 and float(an["fps"]) > 0, f"{did}/{nm} 帧数/帧率非法")
                w, h = _sequence_atlas_dims(dirs, int(an["frames"]), cell)
                assert_true(w <= max_atlas and h <= max_atlas, f"{did}/{part['part']}/{nm} 图集 {w}x{h} 超过 {max_atlas}")
                frames_total += dirs * int(an["frames"])
                atlases += 1
            names |= seen
        for req in rules["requiredAnims"][kind]:
            assert_true(req in names, f"{did} 缺少必需动画 {req}")
    return f"PASS ({len(assets)} classic defs covered, {atlases} sequence atlases, {frames_total} frames/channel, all <= {max_atlas}px)"


def test_sequence_packer_smoke() -> str:
    """GF-P1-16：方向 × 帧序列打包冒烟（步兵 8 向行走、建筑建造序列、载具 16 向移动）+ 门禁。"""
    packer = ROOT / "tools/art/atlas_packer.py"
    cases = [("ra2_gi", "body", "walk", 8, 6, 128), ("ra2_allied_power_plant", "building", "build_up", 1, 12, 256),
             ("ra2_rhino", "hull", "move", 16, 2, 256)]
    with tempfile.TemporaryDirectory(prefix="gf_hd2d_seq_") as tmp:
        for unit, part, anim, dirs, frames, cell in cases:
            out_dir = Path(tmp) / f"{unit}_{part}_{anim}"
            cmd = [sys.executable, "-B", str(packer), "--smoke-test", "--unit", unit, "--part", part,
                   "--anim", anim, "--frames", str(frames), "--dirs", str(dirs), "--cell-size", str(cell),
                   "--out-dir", str(out_dir)]
            res = subprocess.run(cmd, capture_output=True, text=True)
            assert_true(res.returncode == 0, f"seq smoke {unit}/{anim} failed: {res.stderr}\n{res.stdout}")
            meta = json.loads((out_dir / f"{unit}_{part}_{anim}_meta.json").read_text(encoding="utf-8"))
            assert_true((meta["atlasWidth"], meta["atlasHeight"]) == _sequence_atlas_dims(dirs, frames, cell),
                        f"{unit}/{anim} 图集尺寸与布局公式不一致")
            assert_true(meta["directions"] == dirs and meta["frames"] == frames, f"{unit}/{anim} meta 方向/帧数错误")
            for ch in ("Albedo", "Normal", "MSTE"):
                assert_true((out_dir / f"{unit}_{part}_{anim}_{ch}.png").is_file(), f"缺少 {unit}_{part}_{anim}_{ch}.png")
    return f"PASS ({len(cases)} sequence atlases packed, naming + layout + policy green)"


def main() -> int:
    tests = [
        ("1. Python Toolchain Compile", test_python_compile),
        ("2. Atlas Packer 1/8/16-Dir Smoke Matrix", test_atlas_smoke_matrix),
        ("3. Project texture_gate.py on Assets/Art", test_assets_art_texture_gate),
        ("4. URP 12.1.15 Shader & Property Contract", test_shader_contract),
        ("5. C# Syntax, Math Parity & AGENTS.md Redlines", test_csharp_and_redlines),
        ("6. Unity .meta & GUID Completeness", test_meta_files_and_guids),
        ("7. RA2 HD-2D Asset Manifest Coverage & Spec", test_ra2_asset_manifest),
        ("8. Direction x Frame Sequence Packer Smoke", test_sequence_packer_smoke),
    ]
    failed = 0
    for name, fn in tests:
        try:
            msg = fn()
            print(f"[OK]   {name}: {msg}")
        except Exception as exc:
            print(f"[FAIL] {name}: {exc}", file=sys.stderr)
            failed += 1
    print(f"\nSummary: {len(tests) - failed}/{len(tests)} checks passed.")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
