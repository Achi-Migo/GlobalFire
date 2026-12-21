"""Anti-drift visual & requirement contract verifier for GlobalFire Harness."""
import hashlib
import json
from pathlib import Path

CONTRACT_PATH = Path('harness/visual-contract.json')
UNITS_DATA_PATH = Path('Assets/Data/units.json')
TASKS_PATH = Path('harness/tasks.json')

REQUIRED_WORKFLOW = 'vertical-slice-first-then-commercial-8dir-sprites'
REQUIRED_PRODUCT_FORM = '2d-isometric-with-3d-urp-lighting'
APPROVED_STATUSES = {'ceo_approved', 'implemented_in_unity'}
ALLOWED_STATUSES = {'pending_golden_slice', 'ceo_approved', 'implemented_in_unity'}


def _sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def _check_anchor(root: Path, anchor: dict, label: str, errors: list):
    rel = anchor.get('path')
    expected = anchor.get('sha256')
    if not rel or not expected:
        errors.append(f'{label}: 缺少 path 或 sha256')
        return
    p = root / rel
    if not p.is_file():
        errors.append(f'{label}: 锚点文件缺失 -> {rel}')
        return
    actual = _sha256(p)
    if actual != expected:
        errors.append(f'{label}: 锚点哈希被篡改 ({rel}) expected={expected[:12]} actual={actual[:12]}')


def verify_visual_contract(root: Path = Path('.')) -> str:
    errors = []
    contract_file = root / CONTRACT_PATH
    if not contract_file.is_file():
        raise ValueError(f'缺少视觉防漂移契约: {CONTRACT_PATH}')

    contract = json.loads(contract_file.read_text(encoding='utf-8'))

    # 1. Core HD-2D commercial redesign & anti-drift doctrine invariants
    doctrine = contract.get('doctrine') or {}
    if doctrine.get('productForm') != REQUIRED_PRODUCT_FORM:
        errors.append(f'产品形态遭篡改: doctrine.productForm 必须为 {REQUIRED_PRODUCT_FORM!r}（终局 2D 等距 + 3D URP 舞台）')
    if doctrine.get('commercialRedesignApproved') is not True:
        errors.append('视觉契约配置错误: doctrine.commercialRedesignApproved 必须为 true')
    if doctrine.get('unitsImmutable') is not False:
        errors.append('契约未同步 CEO 2026-12-20 拍板: doctrine.unitsImmutable 应为 false（已放开全面商用焕新）')
    if doctrine.get('packAssetsPlaceholderOnly') is not True:
        errors.append('合规红线遭破坏: doctrine.packAssetsPlaceholderOnly 必须为 true（素材包严禁直接进正式商用版）')
    if doctrine.get('environmentAndVfxUpgradeable') is not True:
        errors.append('契约配置错误: doctrine.environmentAndVfxUpgradeable 必须为 true')
    if doctrine.get('generationWorkflow') != REQUIRED_WORKFLOW:
        errors.append(
            f'工作流遭破坏: doctrine.generationWorkflow 必须为 {REQUIRED_WORKFLOW!r}'
        )
    if not doctrine.get('forbiddenDriftPatterns'):
        errors.append('doctrine.forbiddenDriftPatterns 不能为空')

    # 2. Atmosphere, multi-map weather presets & UI anchors integrity (SHA-256)
    atmos = contract.get('atmosphereAnchors') or []
    if not atmos:
        errors.append('atmosphereAnchors 不能为空（必须锚定 HBK08 2026 AI 封面光影基准）')
    atmos_ids = set()
    for idx, item in enumerate(atmos):
        atmos_ids.add(item.get('id'))
        _check_anchor(root, item, f'atmosphereAnchors[{idx}:{item.get("id", "?")}]', errors)

    weather_presets = contract.get('mapWeatherPresets') or []
    weather_ids = {w.get('id') for w in weather_presets}
    for req_weather in ('sunny_coast', 'storm_thunder'):
        if req_weather not in weather_ids:
            errors.append(f'mapWeatherPresets 必须包含 {req_weather!r}（支持不同地图配置差异化天气场景）')
    for wp in weather_presets:
        ref_id = wp.get('referenceAnchorId')
        if ref_id not in atmos_ids:
            errors.append(f'mapWeatherPresets[{wp.get("id")}]: referenceAnchorId={ref_id!r} 未在 atmosphereAnchors 中登记')

    ui = contract.get('uiContract') or {}
    if ui.get('layout') != 'right-vertical-classic-ra2-hd-sidebar':
        errors.append('uiContract.layout 必须锁定为 right-vertical-classic-ra2-hd-sidebar（经典原版红警2高清保形右侧边栏）')
    if ui.get('forbidGarbledSmallLabels') is not True:
        errors.append('uiContract.forbidGarbledSmallLabels 必须为 true')
    _check_anchor(root, ui.get('referenceAnchor') or {}, 'uiContract.referenceAnchor', errors)

    # 3. Unit invariants coverage & original anchor integrity
    invariants = contract.get('unitInvariants') or []
    by_id = {}
    covered_game_units = set()
    for inv in invariants:
        uid = inv.get('id')
        if not uid or uid in by_id:
            errors.append(f'unitInvariants 存在空或重复 id: {uid}')
            continue
        by_id[uid] = inv
        if inv.get('gameUnitId'):
            covered_game_units.add(inv['gameUnitId'])

        _check_anchor(root, inv.get('originalAnchor') or {}, f'unitInvariants[{uid}].originalAnchor', errors)
        if inv.get('secondaryAnchor'):
            _check_anchor(root, inv['secondaryAnchor'], f'unitInvariants[{uid}].secondaryAnchor', errors)

        if not inv.get('immutableSilhouetteTraits'):
            errors.append(f'unitInvariants[{uid}]: 缺少 immutableSilhouetteTraits（原版不可变特征）')
        if not inv.get('forbiddenChanges'):
            errors.append(f'unitInvariants[{uid}]: 缺少 forbiddenChanges（禁止漂移清单）')

        status = inv.get('remasterStatus')
        if status not in ALLOWED_STATUSES:
            errors.append(f'unitInvariants[{uid}]: 非法 remasterStatus={status!r}')
        elif status in APPROVED_STATUSES:
            ev = inv.get('sideBySideEvidence')
            if not ev or not (root / ev).is_file():
                errors.append(
                    f'unitInvariants[{uid}]: 状态为 {status} 但缺少原版并排对照验收证据文件 ({ev})'
                )

    # Ensure every unit in Assets/Data/units.json is locked by visual-contract.json
    units_file = root / UNITS_DATA_PATH
    if units_file.is_file():
        data_units = json.loads(units_file.read_text(encoding='utf-8'))
        for du in data_units:
            du_id = du.get('id')
            if du_id and du_id not in covered_game_units:
                errors.append(f'Assets/Data/units.json 中的单位 {du_id!r} 未纳入 harness/visual-contract.json 防漂移锁定')

    # 4. Agent squads & task DAG anti-skip enforcement
    squads = contract.get('agentSquads') or []
    squad_ids = {s.get('id') for s in squads}
    required_squads = {
        'architect-lead',
        'ra2-archivist',
        'unit-remaster',
        'terrain-atmosphere',
        'vfx-feedback',
        'ui-hud',
        'qa-anti-drift',
    }
    missing_squads = sorted(required_squads - squad_ids)
    if missing_squads:
        errors.append(f'agentSquads 缺少必需编队: {missing_squads}')

    tasks_file = root / TASKS_PATH
    if tasks_file.is_file():
        tasks = {t['id']: t for t in json.loads(tasks_file.read_text(encoding='utf-8')).get('tasks', [])}
        for downstream in ('A03', 'A04', 'A06'):
            if downstream in tasks and 'A02' not in tasks[downstream].get('dependsOn', []):
                errors.append(f'harness/tasks.json 中 {downstream} 必须依赖 A02（先过黄金切片单位验货，再合成环境/特效）')

    if errors:
        raise ValueError('视觉防漂移门禁失败:\n- ' + '\n- '.join(errors))

    return f'视觉防漂移契约通过（HD-2D 商用焕新，{len(invariants)} 类单位契约，{len(atmos)} 项氛围锚点，{len(squads)} 支 Agent 编队）'
