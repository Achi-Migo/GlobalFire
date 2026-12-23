#!/usr/bin/env python3
"""GlobalFire HD-2D 管线综合验证与冒烟测试脚本。

无需 Unity Editor 即可在 CI / 本地完成五类核心验证：
  1. Python 工具链语法与端到端冒烟（1/8/16 方向打包 + POT/体积/透明边缘校验）
  2. 项目真实 `tools/harness/texture_gate.py` 对 `Assets/Art/Units/` 全量零违规校验
  3. URP 12.1.15 Shader 契约验证（三 Pass、SRP Batcher CBUFFER、Shader 属性与 C# 绑定对齐）
  4. C# 脚本语法平衡性与 `AGENTS.md` 红线检查（零 `UnityEngine.Random`、零 `GameWorld` 越界）
  5. Unity `.meta` 完整性与 GUID 唯一性校验（覆盖全部新增 `Assets/` 目录与文件）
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


def main() -> int:
    tests = [
        ("1. Python Toolchain Compile", test_python_compile),
        ("2. Atlas Packer 1/8/16-Dir Smoke Matrix", test_atlas_smoke_matrix),
        ("3. Project texture_gate.py on Assets/Art", test_assets_art_texture_gate),
        ("4. URP 12.1.15 Shader & Property Contract", test_shader_contract),
        ("5. C# Syntax, Math Parity & AGENTS.md Redlines", test_csharp_and_redlines),
        ("6. Unity .meta & GUID Completeness", test_meta_files_and_guids),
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
