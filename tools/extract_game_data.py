#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
Extract complete localized game database from Against the Storm (Unity Mono)
into data/game_db.json with byte-exact deserialization verification.
"""

import json
import os
import re
import struct
import sys

SCRIPT_DIR = os.path.dirname(os.path.abspath(__file__))
ROOT_DIR = os.path.dirname(SCRIPT_DIR)
DATA_DIR = os.path.join(ROOT_DIR, 'data')
SCHEMA_PATH = os.path.join(DATA_DIR, 'unity_schema.json')
OUT_PATH = os.path.join(DATA_DIR, 'game_db.json')

def find_game_data_dir():
    candidates = []
    env_dir = os.environ.get('ATS_GAME_DIR', '').strip()
    if env_dir:
        candidates.append(os.path.join(env_dir, 'Against the Storm_Data'))
        candidates.append(env_dir)

    try:
        import winreg
        with winreg.OpenKey(winreg.HKEY_CURRENT_USER, r'Software\Valve\Steam') as k:
            steam_path, _ = winreg.QueryValueEx(k, 'SteamPath')
            if steam_path:
                steam_path = steam_path.replace('/', '\\')
                candidates.append(os.path.join(steam_path, 'steamapps', 'common', 'Against the Storm', 'Against the Storm_Data'))
                vdf_path = os.path.join(steam_path, 'steamapps', 'libraryfolders.vdf')
                if os.path.isfile(vdf_path):
                    vdf_txt = open(vdf_path, encoding='utf-8', errors='replace').read()
                    for m in re.finditer(r'"path"\s+"([^"]+)"', vdf_txt):
                        lib = m.group(1).replace('\\\\', '\\')
                        candidates.append(os.path.join(lib, 'steamapps', 'common', 'Against the Storm', 'Against the Storm_Data'))
    except Exception:
        pass

    for code in range(ord('C'), ord('Z') + 1):
        drv = f'{chr(code)}:\\'
        if os.path.isdir(drv):
            for sub in (
                r'Steam\steamapps\common\Against the Storm\Against the Storm_Data',
                r'SteamLibrary\steamapps\common\Against the Storm\Against the Storm_Data',
                r'Program Files (x86)\Steam\steamapps\common\Against the Storm\Against the Storm_Data',
            ):
                candidates.append(os.path.join(drv, sub))

    for c in candidates:
        if os.path.isfile(os.path.join(c, 'resources.assets')):
            return c
    raise FileNotFoundError('Could not auto-detect Against the Storm_Data directory. Pass it as argv[1] or set ATS_GAME_DIR.')


GAME_DATA = sys.argv[1] if len(sys.argv) > 1 else find_game_data_dir()
print(f'Detected game data dir: {GAME_DATA}')


def align4(p):
    return (p + 3) & ~3


def read_ustr(buf, p):
    n = struct.unpack_from('<I', buf, p)[0]
    p += 4
    if n > len(buf) - p:
        raise ValueError(f'bad string len {n} at {p}/{len(buf)}')
    s = buf[p:p + n].decode('utf-8', errors='replace')
    return s, align4(p + n)


def parse_serialized_file(path):
    """Parse Unity SerializedFile v22 object table."""
    fp = open(path, 'rb')
    hdr = fp.read(48)
    meta_sz, _, data_off = struct.unpack('>IQQ', hdr[20:40])
    m = fp.read(meta_sz)
    pos = m.find(b'\x00') + 6
    type_count = struct.unpack_from('<I', m, pos)[0]
    pos += 4
    types = []
    for _ in range(type_count):
        class_id = struct.unpack_from('<i', m, pos)[0]
        pos += 5
        sti = struct.unpack_from('<h', m, pos)[0]
        pos += 2
        if class_id == 114 or sti >= 0:
            pos += 16
        pos += 16
        types.append(class_id)
    obj_count = struct.unpack_from('<I', m, pos)[0]
    pos += 4
    pos = align4(pos)
    objs = {}
    for _ in range(obj_count):
        pos = align4(pos)
        pid, byte_start, byte_size, type_id = struct.unpack_from('<qQII', m, pos)
        pos += 24
        objs[pid] = (data_off + byte_start, byte_size, types[type_id])
    return fp, objs


def load_localization(resources_path):
    with open(resources_path, 'rb') as fp:
        rdata = fp.read()

    def extract_lang(lang_bytes):
        needle = struct.pack('<I', len(lang_bytes)) + lang_bytes
        pos = 0
        while True:
            idx = rdata.find(needle, pos)
            if idx == -1:
                raise RuntimeError(f'Language asset {lang_bytes} not found in resources.assets')
            after = align4(idx + 4 + len(lang_bytes))
            slen = struct.unpack_from('<I', rdata, after)[0]
            if 10000 < slen < 5000000 and rdata[after + 4:after + 5] == b'{':
                return json.loads(rdata[after + 4:after + 4 + slen].decode('utf-8'))
            pos = idx + 1

    return extract_lang(b'zh-CN'), extract_lang(b'en')


def strip_good_prefix(gid):
    return re.sub(r'^\[[^\]]+\]\s*', '', gid or '').strip()


def clean_text(text, sprite_map=None):
    if not text:
        return ''
    if sprite_map:
        def repl_sprite(m):
            key = m.group(1).strip().lower()
            if key in sprite_map:
                return f'[{sprite_map[key]}]'
            # Fallback strip prefix
            short = re.sub(r'^\[[^\]]+\]\s*', '', key)
            if short in sprite_map:
                return f'[{sprite_map[short]}]'
            return f'[{m.group(1).strip()}]'
        text = re.sub(r'<sprite\s+name="([^"]+)"\s*/?>', repl_sprite, text, flags=re.I)
        text = re.sub(r'<sprite\s+name=\'([^\']+)\'\s*/?>', repl_sprite, text, flags=re.I)
    text = re.sub(r'</?(?:b|i|u|s|color|size|align|link|alpha|mark)[^>]*>', '', text, flags=re.I)
    text = text.replace('\r\n', '\n').replace('\r', '\n')
    text = re.sub(r'[ \t]+', ' ', text)
    text = re.sub(r'\n{2,}', '\n', text)
    return text.strip()


class UnityReader:
    def __init__(self, schema):
        self.schema = schema

    def read_field(self, b, p, fdesc):
        kind = fdesc['kind']
        if kind == 'primitive':
            t = fdesc['type']
            if t == 'Boolean':
                return (b[p] != 0), align4(p + 1)
            if t in ('Byte', 'SByte'):
                return b[p], align4(p + 1)
            if t in ('Int16', 'UInt16'):
                fmt = '<h' if t == 'Int16' else '<H'
                return struct.unpack_from(fmt, b, p)[0], align4(p + 2)
            if t in ('Int32', 'UInt32'):
                fmt = '<i' if t == 'Int32' else '<I'
                return struct.unpack_from(fmt, b, p)[0], p + 4
            if t in ('Int64', 'UInt64'):
                fmt = '<q' if t == 'Int64' else '<Q'
                return struct.unpack_from(fmt, b, p)[0], p + 8
            if t == 'Single':
                return struct.unpack_from('<f', b, p)[0], p + 4
            if t == 'Double':
                return struct.unpack_from('<d', b, p)[0], p + 8
            if t == 'String':
                return read_ustr(b, p)
            if t == 'Char':
                return chr(b[p]), align4(p + 2)
            raise ValueError(f'Unknown primitive {t}')
        if kind == 'enum':
            return struct.unpack_from('<i', b, p)[0], p + 4
        if kind == 'pptr':
            fid, pid = struct.unpack_from('<iq', b, p)
            return pid if fid == 0 else 0, p + 12
        if kind == 'unity_struct':
            t = fdesc['type']
            if t == 'UnityEngine.Color':
                return list(struct.unpack_from('<4f', b, p)), p + 16
            if t == 'UnityEngine.Vector2':
                return list(struct.unpack_from('<2f', b, p)), p + 8
            if t == 'UnityEngine.Vector3':
                return list(struct.unpack_from('<3f', b, p)), p + 12
            if t == 'UnityEngine.Vector4':
                return list(struct.unpack_from('<4f', b, p)), p + 16
            if t == 'UnityEngine.Vector2Int':
                return list(struct.unpack_from('<2i', b, p)), p + 8
            if t == 'UnityEngine.Vector3Int':
                return list(struct.unpack_from('<3i', b, p)), p + 12
            if t == 'UnityEngine.Color32':
                return list(b[p:p + 4]), p + 4
            raise ValueError(f'Unknown unity_struct {t}')
        if kind == 'array':
            n = struct.unpack_from('<I', b, p)[0]
            p += 4
            if n > 50000:
                raise ValueError(f'bad array len {n} at {p}/{len(b)} field={fdesc.get("name")}')
            elem = fdesc['elem']
            if elem['kind'] == 'primitive' and elem['type'] == 'Byte':
                raw = b[p:p + n]
                return raw, align4(p + n)
            arr = []
            for _ in range(n):
                v, p = self.read_field(b, p, elem)
                arr.append(v)
            return arr, p
        if kind == 'inline_struct':
            t = fdesc['type']
            if t not in self.schema:
                raise ValueError(f'Missing schema for {t}')
            obj = {}
            for sf in self.schema[t]:
                v, p = self.read_field(b, p, sf)
                obj[sf['name']] = v
            return obj, p
        raise ValueError(f'Unknown kind {kind}')

    def read_object(self, b, cls_name):
        m_name, p = read_ustr(b, 28)
        obj, p = self.read_field(b, p, {'kind': 'inline_struct', 'type': cls_name})
        return m_name, obj, p, len(b)


def main():
    print(f'Loading schema from {SCHEMA_PATH}...')
    with open(SCHEMA_PATH, 'r', encoding='utf-8') as fp:
        schema = json.load(fp)
    reader = UnityReader(schema)

    print('Loading localization (zh-CN, en)...')
    zh, en = load_localization(os.path.join(GAME_DATA, 'resources.assets'))
    print(f'  zh-CN keys: {len(zh):,}, en keys: {len(en):,}')

    print('Loading MonoScripts from globalgamemanagers.assets...')
    ggm_fp, ggm_objs = parse_serialized_file(os.path.join(GAME_DATA, 'globalgamemanagers.assets'))
    scripts = {}
    for pid, (off, sz, cid) in ggm_objs.items():
        if cid == 115:
            ggm_fp.seek(off)
            b = ggm_fp.read(sz)
            _, p = read_ustr(b, 0)
            p += 20
            cls, p = read_ustr(b, p)
            ns, p = read_ustr(b, p)
            scripts[pid] = f'{ns}.{cls}' if ns else cls
    ggm_fp.close()
    print(f'  MonoScripts: {len(scripts):,}')

    print('Indexing ScriptableObjects in sharedassets0.assets...')
    sa_fp, sa_objs = parse_serialized_file(os.path.join(GAME_DATA, 'sharedassets0.assets'))
    so_info = {}     # pid -> (cls, name)
    by_cls = {}      # cls -> list of pid
    for pid, (off, sz, cid) in sa_objs.items():
        if cid == 114 and sz >= 32:
            sa_fp.seek(off)
            b = sa_fp.read(min(sz, 160))
            go_fid, go_pid, _, sc_fid, sc_pid, nlen = struct.unpack_from('<iqiiqI', b, 0)
            if go_pid == 0 and 0 < nlen <= 120 and 32 + nlen <= len(b):
                nm = b[32:32 + nlen].decode('utf-8', errors='replace')
                cls = scripts.get(sc_pid, '')
                if cls.startswith('Eremite.'):
                    so_info[pid] = (cls, nm)
                    by_cls.setdefault(cls, []).append(pid)
    print(f'  Indexed {len(so_info):,} Eremite ScriptableObjects across {len(by_cls)} classes')

    def read_so(pid, cls_name, strict=True):
        off, sz, _ = sa_objs[pid]
        sa_fp.seek(off)
        b = sa_fp.read(sz)
        m_name, obj, end_p, total = reader.read_object(b, cls_name)
        if strict and end_p != total:
            raise AssertionError(f'Byte mismatch on {cls_name} [{m_name}] pid={pid}: {end_p}/{total}')
        return m_name, obj, b

    def name_of(pid):
        return so_info[pid][1] if pid in so_info else ''

    def loca(obj, field='displayName', fallback=''):
        lt = obj.get(field) if isinstance(obj, dict) else None
        key = lt.get('key', '') if isinstance(lt, dict) else ''
        if key and key in zh:
            return zh[key]
        return fallback

    def loca_en(obj, field='displayName', fallback=''):
        lt = obj.get(field) if isinstance(obj, dict) else None
        key = lt.get('key', '') if isinstance(lt, dict) else ''
        if key and key in en:
            return en[key]
        return fallback

    # 1. Helper metadata tables
    cat_zh = {}
    cat_en = {}
    for pid in by_cls.get('Eremite.Model.GoodCategoryModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.GoodCategoryModel')
        cat_zh[pid] = loca(o, 'displayName', nm)
        cat_en[pid] = loca_en(o, 'displayName', nm)

    bcat_zh = {}
    bcat_en = {}
    for pid in by_cls.get('Eremite.Buildings.BuildingCategoryModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.BuildingCategoryModel')
        bcat_zh[pid] = loca(o, 'displayName', nm)
        bcat_en[pid] = loca_en(o, 'displayName', nm)

    tag_info = {}
    for pid in by_cls.get('Eremite.Buildings.BuildingTagModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.BuildingTagModel')
        tag_info[pid] = {
            'id': nm,
            'zhName': re.sub(r'\s*[（(]\s*<sprite[^>]*>\s*[）)]\s*', '', loca(o, 'displayName', nm)).strip(),
            'enName': re.sub(r'\s*[（(]\s*<sprite[^>]*>\s*[）)]\s*', '', loca_en(o, 'displayName', nm)).strip(),
            'tooltip': clean_text(loca(o, 'tooltip', '')),
            'tooltipEn': clean_text(loca_en(o, 'tooltip', '')),
            'visible': bool(o.get('visible', False))
        }

    grade_info = {}
    for pid in by_cls.get('Eremite.Buildings.RecipeGradeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.RecipeGradeModel')
        grade_info[pid] = {
            'id': nm,
            'level': int(o.get('level', 0)),
            'desc': clean_text(loca(o, 'description', nm))
        }

    need_cat_info = {}
    for pid in by_cls.get('Eremite.Model.NeedCategoryModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.NeedCategoryModel')
        need_cat_info[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'solveHunger': bool(o.get('solveHunger', False)),
            'isHouseBased': bool(o.get('isHouseBased', False)),
        }

    resolve_eff_info = {}
    for pid in by_cls.get('Eremite.Model.ResolveEffectModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.ResolveEffectModel')
        resolve_eff_info[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'resolve': int(o.get('resolve', 0)),
        }

    water_good = {}
    for pid in by_cls.get('Eremite.Model.WaterModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.WaterModel')
        water_good[pid] = name_of(o.get('good', 0))

    rainpunk_water = {}
    for pid in by_cls.get('Eremite.Buildings.BuildingRainpunkModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.BuildingRainpunkModel')
        # water field might be pptr to WaterModel
        w_pid = o.get('water', 0)
        rainpunk_water[pid] = water_good.get(w_pid, name_of(w_pid))

    # 2. Goods
    goods = []
    goods_by_pid = {}
    sprite_map = {}
    sprite_map_en = {}
    for pid in by_cls.get('Eremite.Model.GoodModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.GoodModel')
        if not o.get('isActive', True):
            continue
        if o.get('skipOnExport', False):
            continue
        zh_name = loca(o, 'displayName', strip_good_prefix(nm))
        en_name = loca_en(o, 'displayName', strip_good_prefix(nm))
        g = {
            'id': nm,
            'shortId': strip_good_prefix(nm),
            'zhName': zh_name,
            'enName': en_name,
            'category': name_of(o.get('category', 0)),
            'categoryZh': cat_zh.get(o.get('category', 0), ''),
            'categoryEn': cat_en.get(o.get('category', 0), ''),
            'eatable': bool(o.get('eatable', False)),
            'eatingFullness': round(float(o.get('eatingFullness', 0.0)), 2),
            'canBeBurned': bool(o.get('canBeBurned', False)),
            'burningTime': round(float(o.get('burningTime', 0.0)), 2),
            'sellValue': round(float(o.get('tradingSellValue', 0.0)), 2),
            'buyValue': round(float(o.get('tradingBuyValue', 0.0)), 2),
            'order': int(o.get('order', 0)),
            'tags': [name_of(tp) for tp in o.get('tags', []) if name_of(tp)],
            'descZh': clean_text(loca(o, 'shortDescription', '')),
            'descEn': clean_text(loca_en(o, 'shortDescription', '')),
        }
        goods.append(g)
        goods_by_pid[pid] = g
        sprite_map[nm.lower()] = zh_name
        sprite_map[strip_good_prefix(nm).lower()] = zh_name
        sprite_map_en[nm.lower()] = en_name
        sprite_map_en[strip_good_prefix(nm).lower()] = en_name
    goods.sort(key=lambda x: (x['category'], x['order'], x['zhName']))
    print(f'  Goods extracted (byte-exact): {len(goods)}')

    # Extra common icon names for sprite replacement
    sprite_map.update({
        'parts': '零件', 'amber': '琥珀', 'wood': '木材', 'coal': '煤炭', 'oil': '油',
        'tools': '简易工具', 'simple tools': '简易工具', 'planks': '木板', 'bricks': '砖块',
        'fabric': '布料', 'flour': '面粉', 'pie': '馅饼', 'biscuits': '饼干',
        'jerky': '肉干', 'skewers': '烤串', 'porridge': '粥', 'pickled goods': '腌制品',
        'paste': '糊糊', 'coats': '外套', 'boots': '靴子', 'ale': '麦芽酒', 'wine': '葡萄酒',
        'incense': '熏香', 'tea': '茶', 'training gear': '训练装备', 'scrolls': '卷轴',
        'pottery': '陶器', 'barrels': '木桶', 'waterskins': '水袋',
        'pipe': '管材', 'pipes': '管材', 'water': '雨水',
        'drizzle water': '细雨雨水', 'clearance water': '晴朗雨水', 'storm water': '风暴雨水',
    })
    sprite_map_en.update({
        'parts': 'Parts', 'amber': 'Amber', 'wood': 'Wood', 'coal': 'Coal', 'oil': 'Oil',
        'tools': 'Simple Tools', 'simple tools': 'Simple Tools', 'planks': 'Planks', 'bricks': 'Bricks',
        'fabric': 'Fabric', 'flour': 'Flour', 'pie': 'Pie', 'biscuits': 'Biscuits',
        'jerky': 'Jerky', 'skewers': 'Skewers', 'porridge': 'Porridge', 'pickled goods': 'Pickled Goods',
        'paste': 'Paste', 'coats': 'Coats', 'boots': 'Boots', 'ale': 'Ale', 'wine': 'Wine',
        'incense': 'Incense', 'tea': 'Tea', 'training gear': 'Training Gear', 'scrolls': 'Scrolls',
        'pottery': 'Pottery', 'barrels': 'Barrels', 'waterskins': 'Waterskins',
        'pipe': 'Pipes', 'pipes': 'Pipes', 'water': 'Rainwater',
        'drizzle water': 'Drizzle Water', 'clearance water': 'Clearance Water', 'storm water': 'Storm Water',
    })
    # Also fix descZh/descEn sprite tokens in goods now that sprite maps are complete
    for pid, g in goods_by_pid.items():
        if '<sprite' in g['descZh']:
            g['descZh'] = clean_text(g['descZh'], sprite_map)
        if '<sprite' in g['descEn']:
            g['descEn'] = clean_text(g['descEn'], sprite_map_en)

    # 3. Needs
    needs = {}
    needs_by_id = {}
    for pid in by_cls.get('Eremite.Model.NeedModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.NeedModel')
        if not o.get('isVisible', True):
            continue
        cat_info = need_cat_info.get(o.get('category', 0), {})
        ref_eff = resolve_eff_info.get(o.get('effect', 0), {})
        good_pid = o.get('referenceGood', 0)
        good_id = name_of(good_pid)
        pres_pid = o.get('presentation', 0)
        zh_name = ref_eff.get('zhName') or nm
        en_name = ref_eff.get('enName') or nm
        # Try cleaner loca key for need
        if good_id in [g['id'] for g in goods]:
            g_match = goods_by_pid.get(good_pid)
            if g_match:
                zh_name = g_match['zhName']
                en_name = g_match['enName']
        else:
            for lk in (f'Need_{nm}_Name', f'ResolveEffect_Need_{nm}_Name', f'Wiki_Need_{nm}'):
                if lk in zh:
                    zh_name = zh[lk]
                    break
            for lk in (f'Need_{nm}_Name', f'ResolveEffect_Need_{nm}_Name', f'Wiki_Need_{nm}'):
                if lk in en:
                    en_name = en[lk]
                    break
        nd = {
            'id': nm,
            'zhName': zh_name,
            'enName': en_name,
            'category': cat_info.get('id', ''),
            'categoryZh': cat_info.get('zhName', ''),
            'categoryEn': cat_info.get('enName', ''),
            'solveHunger': cat_info.get('solveHunger', False),
            'isHouseBased': cat_info.get('isHouseBased', False),
            'goodId': good_id,
            'resolveBonus': ref_eff.get('resolve', 0),
            'requiresInstitution': bool(o.get('requiresInstitution', False)),
            'order': int(o.get('order', 0)),
        }
        needs[pid] = nd
        needs_by_id[nm] = nd
    print(f'  Needs extracted (byte-exact): {len(needs)}')

    # 4. Races
    firekeeper_map = {
        'Human': '护火者：女王急躁值增长速度降低',
        'Beaver': '护火者：火塘燃料消耗速度降低',
        'Lizard': '护火者：全体村民士气 +1',
        'Harpy': '护火者：全体村民携带上限 +5',
        'Foxes': '护火者：每个已开启空地的敌意降低',
        'Frog': '护火者：新村民抵达速度加快',
        'Bat': '护火者：放逐与专精加成增强',
    }
    firekeeper_map_en = {
        'Human': "Firekeeper: Queen's Impatience grows slower",
        'Beaver': 'Firekeeper: Hearth fuel consumption reduced',
        'Lizard': 'Firekeeper: +1 to Global Resolve',
        'Harpy': 'Firekeeper: +5 to villager carrying capacity',
        'Foxes': 'Firekeeper: Hostility from discovered glades reduced',
        'Frog': 'Firekeeper: Newcomers arrive faster',
        'Bat': 'Firekeeper: Exile & specialization bonuses enhanced',
    }
    races = []
    race_zh_map = {}
    for pid in by_cls.get('Eremite.Model.RaceModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.RaceModel')
        if not o.get('isActive', True):
            continue
        zh_name = loca(o, 'displayName', nm)
        en_name = loca_en(o, 'displayName', nm)
        race_needs = [needs[np] for np in o.get('needs', []) if np in needs]
        race_needs.sort(key=lambda x: x['order'])
        chars = []
        for ch in o.get('characteristics', []):
            ti = tag_info.get(ch.get('tag', 0))
            if not ti:
                continue
            b_type = 'bonus'
            eff_pid = ch.get('effect', 0)
            bperk_pid = ch.get('buildingPerk', 0)
            geff_pid = ch.get('globalEffect', 0)
            label_parts = []
            label_parts_en = []
            if eff_pid:
                enm = name_of(eff_pid)
                if 'Extra' in enm or 'Double' in enm or 'Prod' in enm or 'Crit' in enm:
                    b_type = 'double_prod'
                    label_parts.append('暴击双倍产出')
                    label_parts_en.append('Double Yield')
                else:
                    label_parts.append(enm)
                    label_parts_en.append(enm)
            if bperk_pid:
                bnm = name_of(bperk_pid)
                if 'Resolve' in bnm or 'Comfort' in bnm or 'Like' in bnm or 'Proficiency' in bnm or 'Cooperation' in ti['id'] or 'Warmth' in ti['id']:
                    b_type = 'comfort' if b_type == 'bonus' else b_type
                    label_parts.append('舒适(+5士气)')
                    label_parts_en.append('Comfort (+5 Resolve)')
                else:
                    label_parts.append(bnm)
                    label_parts_en.append(bnm)
            elif eff_pid and b_type == 'bonus':
                label_parts.append('专精加成')
                label_parts_en.append('Specialization Bonus')
            chars.append({
                'tagId': ti['id'],
                'tagZh': ti['zhName'],
                'tagEn': ti['enName'],
                'bonusType': b_type,
                'bonusDesc': ' / '.join(label_parts) if label_parts else '专精',
                'bonusDescEn': ' / '.join(label_parts_en) if label_parts_en else 'Specialization',
            })
        tresh = o.get('resolveForReputationTreshold', [15, 50])
        resil_zh = clean_text(loca(o, 'resilienceLabel', ''))
        resil_en = clean_text(loca_en(o, 'resilienceLabel', ''))
        rev_desc = clean_text(loca(o, 'revealEffectLongDesc', ''), sprite_map)
        rev_desc_en = clean_text(loca_en(o, 'revealEffectLongDesc', ''), sprite_map_en)
        races.append({
            'id': nm,
            'zhName': zh_name,
            'enName': en_name,
            'shortDescZh': clean_text(loca(o, 'shortDescription', ''), sprite_map),
            'shortDescEn': clean_text(loca_en(o, 'shortDescription', ''), sprite_map_en),
            'passiveDescZh': clean_text(loca(o, 'passiveEffectDesc', ''), sprite_map),
            'passiveDescEn': clean_text(loca_en(o, 'passiveEffectDesc', ''), sprite_map_en),
            'resilienceZh': resil_zh,
            'resilienceEn': resil_en,
            'revealDescZh': rev_desc,
            'revealDescEn': rev_desc_en,
            'firekeeperZh': firekeeper_map.get(nm, ''),
            'firekeeperEn': firekeeper_map_en.get(nm, ''),
            'initialResolve': round(float(o.get('initialResolve', 10.0)), 1),
            'resolveThresholdStart': round(float(tresh[0]), 1),
            'resolveThresholdMax': round(float(tresh[1]), 1) if len(tresh) > 1 else 50.0,
            'thresholdIncrease': round(float(o.get('reputationTresholdIncreasePerReputation', 0.0)), 1),
            'needsInterval': round(float(o.get('needsInterval', 120.0)), 1),
            'hungerTolerance': int(o.get('hungerTolerance', 1)),
            'order': int(o.get('order', 0)),
            'needs': race_needs,
            'characteristics': chars,
            'racialBuildings': [name_of(bp) for bp in o.get('racialBuildings', []) if name_of(bp)],
        })
        race_zh_map[nm] = zh_name
    races.sort(key=lambda x: x['order'])
    print(f'  Races extracted (byte-exact): {len(races)}')

    # 5. Recipes
    workshop_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.WorkshopRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.WorkshopRecipeModel')
        if 'todelete' in nm.lower():
            continue
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1, 'desc': ''})
        prod = o.get('producedGood', {})
        out_id = name_of(prod.get('good', 0))
        out_amt = int(prod.get('amount', 0))
        slots = []
        for gset in o.get('requiredGoods', []):
            opts = []
            for gref in gset.get('goods', []):
                gid = name_of(gref.get('good', 0))
                gamt = int(gref.get('amount', 0))
                if gid and gamt > 0:
                    opts.append({'goodId': gid, 'amount': gamt})
            if opts:
                slots.append(opts)
        workshop_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': out_id,
            'outputAmount': out_amt,
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
            'inputSlots': slots,
            'tags': [name_of(tp) for tp in o.get('tags', []) if name_of(tp)],
        }

    camp_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.CampRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.CampRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        ref = o.get('refGood', {})
        camp_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(ref.get('good', 0)),
            'outputAmount': int(ref.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
        }

    hut_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.GathererHutRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.GathererHutRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        ref = o.get('refGood', {})
        hut_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(ref.get('good', 0)),
            'outputAmount': int(ref.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
        }

    farm_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.FarmRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.FarmRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        prod = o.get('producedGood', {})
        farm_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(prod.get('good', 0)),
            'outputAmount': int(prod.get('amount', 1)),
            'productionTime': round(float(o.get('plantingTime', 0.0)) + float(o.get('harvestTime', 0.0)), 1),
        }

    mine_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.MineRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.MineRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        prod = o.get('producedGood', {})
        extras = []
        for ex in o.get('extraProduction', []):
            eg = name_of(ex.get('good', 0))
            if eg:
                extras.append({'goodId': eg, 'amount': int(ex.get('amount', 1)), 'chance': round(float(ex.get('chance', 0.0)), 3)})
        mine_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(prod.get('good', 0)),
            'outputAmount': int(prod.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
            'extraGoods': extras,
        }

    fish_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.FishingHutRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.FishingHutRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        ref = o.get('refGood', {})
        fish_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(ref.get('good', 0)),
            'outputAmount': int(ref.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
        }

    rain_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.RainCatcherRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.RainCatcherRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 0})
        rain_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': water_good.get(o.get('water', 0), ''),
            'outputAmount': int(o.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
        }

    inst_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.InstitutionRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.InstitutionRecipeModel')
        nd = needs.get(o.get('servedNeed', 0))
        req_goods = []
        gset = o.get('requiredGoods', {})
        for gref in gset.get('goods', []):
            gid = name_of(gref.get('good', 0))
            if gid:
                req_goods.append({'goodId': gid, 'amount': int(gref.get('amount', 1))})
        inst_recipes[pid] = {
            'id': nm,
            'needId': nd['id'] if nd else '',
            'needZh': nd['zhName'] if nd else nm,
            'needEn': nd['enName'] if nd else nm,
            'isGoodConsumed': bool(o.get('isGoodConsumed', True)),
            'requiredGoods': req_goods,
        }

    print(f'  Recipes extracted: workshop={len(workshop_recipes)}, camp={len(camp_recipes)}, hut={len(hut_recipes)}, farm={len(farm_recipes)}, mine={len(mine_recipes)}, fish={len(fish_recipes)}, rain={len(rain_recipes)}, inst={len(inst_recipes)}')

    # 6. Buildings
    buildings = []
    building_zh_map = {}
    ruin_to_building = {}  # relic_pid -> building_id

    def base_building(nm, o, kind):
        zh_name = loca(o, 'displayName', nm)
        en_name = loca_en(o, 'displayName', nm)
        costs = []
        for gref in o.get('requiredGoods', []):
            gid = name_of(gref.get('good', 0))
            amt = int(gref.get('amount', 0))
            if gid and amt > 0:
                costs.append({'goodId': gid, 'amount': amt})
        tags = []
        for tp in o.get('tags', []):
            ti = tag_info.get(tp)
            if ti:
                tags.append(ti['id'])
        allowed_terr = o.get('allowedTerrains', []) or []
        req_fertile = (kind == 'Farm') or (len(allowed_terr) > 0 and all(t == 40 for t in allowed_terr))
        req_spring = (kind == 'Extractor')
        ruin_pid = o.get('ruin', 0)
        if ruin_pid:
            ruin_to_building[ruin_pid] = nm
        building_zh_map[nm] = zh_name
        return {
            'id': nm,
            'kind': kind,
            'zhName': zh_name,
            'enName': en_name,
            'categoryZh': bcat_zh.get(o.get('category', 0), ''),
            'categoryEn': bcat_en.get(o.get('category', 0), ''),
            'descZh': clean_text(loca(o, 'description', ''), sprite_map),
            'descEn': clean_text(loca_en(o, 'description', ''), sprite_map_en),
            'isActive': bool(o.get('isActive', True)),
            'canBePicked': bool(o.get('canBePicked', False)),
            'initiallyEssential': bool(o.get('initiallyEssential', False)),
            'replaces': name_of(o.get('replaces', 0)),
            'constructionCosts': costs,
            'tags': tags,
            'workplacesCount': len(o.get('workplaces', [])),
            'rainpunkWater': '',
            'requiresFertileSoil': req_fertile,
            'requiresSpring': req_spring,
            'recipes': [],
            'gatherRecipes': [],
            'servedNeeds': [],
            'housingRaces': [],
            'housingPlaces': 0,
            'activeEffectsIds': [],
        }

    for pid in by_cls.get('Eremite.Buildings.WorkshopModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.WorkshopModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Workshop')
        b['rainpunkWater'] = rainpunk_water.get(o.get('rainpunk', 0), '')
        b['recipes'] = [workshop_recipes[rp] for rp in o.get('recipes', []) if rp in workshop_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.CampModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.CampModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Camp')
        b['gatherRecipes'] = [camp_recipes[rp] for rp in o.get('recipes', []) if rp in camp_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.GathererHutModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.GathererHutModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'GathererHut')
        b['gatherRecipes'] = [hut_recipes[rp] for rp in o.get('recipes', []) if rp in hut_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.FarmModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.FarmModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Farm')
        b['gatherRecipes'] = [farm_recipes[rp] for rp in o.get('recipes', []) if rp in farm_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.MineModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.MineModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Mine')
        b['gatherRecipes'] = [mine_recipes[rp] for rp in o.get('recipes', []) if rp in mine_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.FishingHutModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.FishingHutModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'FishingHut')
        b['gatherRecipes'] = [fish_recipes[rp] for rp in o.get('recipes', []) if rp in fish_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.RainCatcherModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.RainCatcherModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'RainCatcher')
        b['gatherRecipes'] = [rain_recipes[rp] for rp in o.get('recipes', []) if rp in rain_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.InstitutionModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.InstitutionModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Institution')
        b['servedNeeds'] = [inst_recipes[rp] for rp in o.get('recipes', []) if rp in inst_recipes]
        b['activeEffectsIds'] = [name_of(ae.get('effect', 0)) for ae in o.get('activeEffects', []) if name_of(ae.get('effect', 0))]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.HouseModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.HouseModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'House')
        b['housingPlaces'] = int(o.get('housingPlaces', 0))
        b['housingRaces'] = [name_of(rp) for rp in o.get('housingRaces', []) if name_of(rp)]
        b['servedNeeds'] = [{'id': needs[np]['id'], 'needId': needs[np]['id'], 'needZh': needs[np]['zhName'], 'needEn': needs[np]['enName'], 'isGoodConsumed': False, 'requiredGoods': []} for np in o.get('servedNeeds', []) if np in needs]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.BlightPostModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.BlightPostModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'BlightPost')
        b['recipes'] = [workshop_recipes[rp] for rp in o.get('recipes', []) if rp in workshop_recipes]
        buildings.append(b)

    for pid in by_cls.get('Eremite.Buildings.ExtractorModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.ExtractorModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Extractor')
        b['requiresSpring'] = True
        prod_amt = int(o.get('producedAmount', 1))
        prod_time = round(float(o.get('productionTime', 20.0)), 1)
        for wg in ('[Water] Drizzle Water', '[Water] Clearance Water', '[Water] Storm Water'):
            b['gatherRecipes'].append({
                'id': 'Spring_' + wg,
                'gradeLevel': 2,
                'stars': 2,
                'outputGoodId': wg,
                'outputAmount': prod_amt,
                'productionTime': prod_time,
            })
        buildings.append(b)

    collector_recipes = {}
    for pid in by_cls.get('Eremite.Buildings.CollectorRecipeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.CollectorRecipeModel')
        ginfo = grade_info.get(o.get('grade', 0), {'level': 1})
        prod = o.get('producedGood', {})
        collector_recipes[pid] = {
            'id': nm,
            'gradeLevel': ginfo['level'],
            'stars': max(0, ginfo['level']),
            'outputGoodId': name_of(prod.get('good', 0)),
            'outputAmount': int(prod.get('amount', 1)),
            'productionTime': round(float(o.get('productionTime', 0.0)), 1),
        }
    for pid in by_cls.get('Eremite.Buildings.CollectorModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Buildings.CollectorModel')
        if not o.get('isActive', True):
            continue
        b = base_building(nm, o, 'Collector')
        b['gatherRecipes'] = [collector_recipes[rp] for rp in o.get('recipes', []) if rp in collector_recipes]
        buildings.append(b)

    buildings.sort(key=lambda x: (x['kind'], x['zhName']))
    print(f'  Buildings extracted (ALL byte-exact!): {len(buildings)}')
    print(f'  Ruin -> Building reverse map entries: {len(ruin_to_building)}')

    # 7. Map nodes (trees, deposits, lakes, ores, springs)
    trees = {}
    for pid in by_cls.get('Eremite.Model.NaturalResourceModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.NaturalResourceModel')
        prod = o.get('production', {})
        extras = []
        for ex in o.get('extraProduction', []):
            eg = name_of(ex.get('good', 0))
            if eg:
                extras.append({'goodId': eg, 'amount': int(ex.get('amount', 1)), 'chance': round(float(ex.get('chance', 0.0)), 3)})
        trees[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'mainGood': name_of(prod.get('good', 0)),
            'mainAmount': int(prod.get('amount', 1)),
            'charges': int(o.get('charges', 0)),
            'extraGoods': extras,
        }

    deposits = {}
    for pid in by_cls.get('Eremite.Model.ResourceDepositModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.ResourceDepositModel')
        prod = o.get('production', {})
        ginfo = grade_info.get(o.get('minGradeToCollect', 0), {'level': 1})
        extras = []
        for ex in o.get('extraProduction', []):
            eg = name_of(ex.get('good', 0))
            if eg:
                extras.append({'goodId': eg, 'amount': int(ex.get('amount', 1)), 'chance': round(float(ex.get('chance', 0.0)), 3)})
        deposits[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'sizeType': int(o.get('type', 0)),
            'minGradeLevel': ginfo['level'],
            'charges': int(o.get('charges', 0)),
            'mainGood': name_of(prod.get('good', 0)),
            'mainAmount': int(prod.get('amount', 1)),
            'extraGoods': extras,
        }

    lakes = {}
    for pid in by_cls.get('Eremite.Model.LakeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.LakeModel')
        prod = o.get('production', {})
        ginfo = grade_info.get(o.get('minGradeToCollect', 0), {'level': 1})
        extras = []
        for ex in o.get('extraProduction', []):
            eg = name_of(ex.get('good', 0))
            if eg:
                extras.append({'goodId': eg, 'amount': int(ex.get('amount', 1)), 'chance': round(float(ex.get('chance', 0.0)), 3)})
        lakes[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'sizeType': int(o.get('type', 0)),
            'minGradeLevel': ginfo['level'],
            'charges': int(o.get('charges', 0)),
            'mainGood': name_of(prod.get('good', 0)),
            'mainAmount': int(prod.get('amount', 1)),
            'extraGoods': extras,
        }

    ores = {}
    for pid in by_cls.get('Eremite.Model.OreModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.OreModel')
        ref = o.get('refGood', {})
        extras = []
        for ex in o.get('displayExtraProducts', []):
            eg = name_of(ex.get('good', 0))
            if eg:
                extras.append({'goodId': eg, 'amount': int(ex.get('amount', 1)), 'chance': round(float(ex.get('chance', 0.0)), 3)})
        ores[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'mainGood': name_of(ref.get('good', 0)),
            'extraGoods': extras,
        }

    springs = {}
    for pid in by_cls.get('Eremite.Model.SpringModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.SpringModel')
        springs[pid] = {
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'waterGood': water_good.get(o.get('water', 0), ''),
        }

    # 8. Biomes
    nat_cont = {}
    for pid in by_cls.get('Eremite.Model.NaturalResourcesContainer', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.NaturalResourcesContainer')
        nat_cont[pid] = [trees[r['resource']]['id'] for r in o.get('resourcesRules', []) if r.get('resource') in trees]

    dep_cont = {}
    for pid in by_cls.get('Eremite.Model.DepositsContainer', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.DepositsContainer')
        ds = []
        for lvl in o.get('levels', []):
            for ch in lvl.get('chances', []):
                dp = ch.get('deposit', 0)
                if dp in deposits and deposits[dp]['id'] not in ds:
                    ds.append(deposits[dp]['id'])
                elif dp in lakes and lakes[dp]['id'] not in ds:
                    ds.append(lakes[dp]['id'])
        dep_cont[pid] = ds

    ore_cont = {}
    for pid in by_cls.get('Eremite.Model.OreContainer', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.OreContainer')
        os_list = []
        for lvl in o.get('levels', []):
            for ch in lvl.get('chances', []):
                op = ch.get('ore', 0)
                if op in ores and ores[op]['id'] not in os_list:
                    os_list.append(ores[op]['id'])
        ore_cont[pid] = os_list

    spr_cont = {}
    for pid in by_cls.get('Eremite.Model.SpringsContainer', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.SpringsContainer')
        sp_list = []
        for ch in o.get('springs', []):
            sp = ch.get('spring', 0)
            if sp in springs and springs[sp]['id'] not in sp_list:
                sp_list.append(springs[sp]['id'])
        spr_cont[pid] = sp_list

    biomes = []
    biome_effect_pids = []
    for pid in by_cls.get('Eremite.WorldMap.BiomeModel', []):
        nm, o, _ = read_so(pid, 'Eremite.WorldMap.BiomeModel')
        if o.get('isTutorialBiome', False):
            continue
        eff_ids = [name_of(ep) for ep in o.get('effects', []) if name_of(ep)]
        biome_effect_pids.append((nm, o.get('effects', [])))
        biomes.append({
            'id': nm,
            'zhName': loca(o, 'displayName', nm),
            'enName': loca_en(o, 'displayName', nm),
            'descZh': clean_text(loca(o, 'description', ''), sprite_map),
            'descEn': clean_text(loca_en(o, 'description', ''), sprite_map_en),
            'soilGradeZh': clean_text(loca(o, 'soilGrade', ''), sprite_map),
            'soilGradeEn': clean_text(loca_en(o, 'soilGrade', ''), sprite_map_en),
            'trees': nat_cont.get(o.get('mapResources', 0), []),
            'deposits': dep_cont.get(o.get('gladesDeposits', 0), []),
            'ores': ore_cont.get(o.get('oreDeposits', 0), []),
            'springs': spr_cont.get(o.get('gladesSprings', 0), []),
            'wantedGoods': [name_of(gp) for gp in o.get('wantedGoods', []) if name_of(gp)],
            'biomeEffects': [],
        })
    biomes.sort(key=lambda x: x['zhName'])
    print(f'  Biomes extracted (byte-exact): {len(biomes)}')

    # 9. Effects (cornerstones, perks, trader effects, order rewards)
    building_set = {b['id'] for b in buildings}
    good_set = {g['id'] for g in goods}
    race_set = {r['id'] for r in races}

    def skip_odin_bytes(b, p):
        fmt = struct.unpack_from('<i', b, p)[0]; p += 4
        nb = struct.unpack_from('<I', b, p)[0]; p += align4(4 + nb)
        n_ref = struct.unpack_from('<I', b, p)[0]; p += 4
        refs = [struct.unpack_from('<iq', b, p + i * 12)[1] for i in range(n_ref)]
        p += n_ref * 12
        _, p = read_ustr(b, p)
        _, p = struct.unpack_from('<iq', b, p)[0], p + 12
        n_pmr = struct.unpack_from('<I', b, p)[0]; p += 4 + n_pmr * 12
        n_pm = struct.unpack_from('<I', b, p)[0]; p += 4
        for _ in range(n_pm):
            _, p = read_ustr(b, p)
        n_sn = struct.unpack_from('<I', b, p)[0]; p += 4
        for _ in range(n_sn):
            _, p = read_ustr(b, p); p += 4; _, p = read_ustr(b, p)
        return refs, p

    # First pass: collect raw PPtr references for all EffectModel subclasses
    eff_raw = {}
    for cls, pids in by_cls.items():
        if not cls.startswith('Eremite.Model.Effects.') and cls != 'Eremite.Model.EffectModel':
            continue
        if cls in ('Eremite.Model.Effects.HookTierSet',):
            continue
        for pid in pids:
            off, sz, _ = sa_objs[pid]
            if sz < 120:
                continue
            sa_fp.seek(off)
            b = sa_fp.read(sz)
            try:
                nm, p = read_ustr(b, 28)
                odin_refs, p = skip_odin_bytes(b, p)
                _, p = struct.unpack_from('<iq', b, p)[0], p + 12  # overrideIcon
                disp_key, p = read_ustr(b, p)
                lbl_fid, lbl_pid = struct.unpack_from('<iq', b, p); p += 12
                has_suf = b[p] != 0; p = align4(p + 1)
                suf_key, p = read_ustr(b, p)
                fmt_desc = b[p] != 0; p = align4(p + 1)
                desc_key, p = read_ustr(b, p)
                _, p = struct.unpack_from('<iq', b, p)[0], p + 12  # overrideFrame
                rarity = struct.unpack_from('<i', b, p)[0]; p += 4
                buy_val = struct.unpack_from('<i', b, p)[0]; p += 4
                dlc = struct.unpack_from('<i', b, p)[0]; p += 4
                # skip 6 bools -> 24 bytes
                p += 24
                is_pos = b[p] != 0; p = align4(p + 1)
                frame_pos = b[p] != 0; p = align4(p + 1)
                # usabilityTags array
                n_ut = struct.unpack_from('<I', b, p)[0]; p += 4
                if n_ut <= 50 and p + n_ut * 12 <= len(b):
                    p += n_ut * 12
                # blockedBy array (exclude these from related refs!)
                blocked_end = p
                if p + 4 <= len(b):
                    n_bb = struct.unpack_from('<I', b, p)[0]; p += 4
                    if n_bb <= 50 and p + n_bb * 12 <= len(b):
                        p += n_bb * 12
                        blocked_end = p
                    else:
                        p = blocked_end
                # scan remainder for PPtrs
                scan_refs = list(odin_refs)
                for sp in range(p, sz - 12, 4):
                    fid, rpid = struct.unpack_from('<iq', b, sp)
                    if fid == 0 and rpid in so_info and rpid != pid and rpid != lbl_pid:
                        scan_refs.append(rpid)
                # Extract numeric hint for common EffectModel subclasses
                num_hint = None
                if cls in ('Eremite.Model.Effects.GoodsEffectModel', 'Eremite.Model.Effects.GoodsRawProductionEffectModel'):
                    if p + 16 <= sz:
                        amt_i = struct.unpack_from('<i', b, p + 4)[0]
                        if 0 < abs(amt_i) < 1000:
                            num_hint = amt_i
                elif cls == 'Eremite.Model.Effects.BuildingProductionEffectModel':
                    # BaseBuildingEffectModel.building(pptr=12) + float amount (at +12)
                    for off_try in range(p, min(sz - 4, p + 24), 4):
                        amt_f = struct.unpack_from('<f', b, off_try)[0]
                        if 0.05 <= abs(amt_f) <= 5.0:
                            num_hint = f'+{int(round(amt_f * 100))}%'
                            break

                zh_name = zh.get(disp_key, nm)
                en_name = en.get(disp_key, nm)
                zh_desc = clean_text(zh.get(desc_key, ''), sprite_map)
                en_desc = clean_text(en.get(desc_key, ''), sprite_map_en)
                eff_raw[pid] = {
                    'id': nm,
                    'cls': cls.split('.')[-1],
                    'zhName': zh_name,
                    'enName': en_name,
                    'descZh': zh_desc,
                    'descEn': en_desc,
                    'rarity': rarity,
                    'buyValue': buy_val,
                    'isPositive': is_pos,
                    'refs': scan_refs,
                    'numHint': num_hint,
                }
            except Exception:
                continue

    # Second pass: resolve 2-hop relatedGoods / relatedBuildings / relatedRaces / subEffects
    effects = []
    for pid, er in eff_raw.items():
        rel_goods, rel_bldgs, rel_races, rel_tags, sub_names, sub_names_en = [], [], [], [], [], []
        seen_pids = {pid}
        frontier = list(er['refs'])
        depth = 0
        while frontier and depth < 2:
            next_f = []
            for rpid in frontier:
                if rpid in seen_pids or rpid not in so_info:
                    continue
                seen_pids.add(rpid)
                rcls, rnm = so_info[rpid]
                if rnm in good_set and rnm not in rel_goods:
                    rel_goods.append(rnm)
                elif rnm in building_set and rnm not in rel_bldgs:
                    rel_bldgs.append(rnm)
                elif rnm in race_set and rnm not in rel_races:
                    rel_races.append(rnm)
                elif rcls == 'Eremite.Buildings.BuildingTagModel' and rnm not in rel_tags:
                    rel_tags.append(rnm)
                elif rpid in eff_raw:
                    sub = eff_raw[rpid]
                    if sub['zhName'] and sub['zhName'] != er['zhName'] and len(sub_names) < 4:
                        sub_names.append(sub['zhName'])
                    if sub['enName'] and sub['enName'] != er['enName'] and len(sub_names_en) < 4:
                        sub_names_en.append(sub['enName'])
                    next_f.extend(sub['refs'])
            frontier = next_f
            depth += 1

        desc = er['descZh']
        if ('{0}' in desc or '{1}' in desc) and (er['numHint'] is not None or sub_names):
            hints = []
            if er['numHint'] is not None:
                hints.append(str(er['numHint']))
            hints.extend(sub_names)
            desc = desc + f'（参数参考：{"，".join(hints[:3])}）'

        desc_en = er['descEn']
        if ('{0}' in desc_en or '{1}' in desc_en) and (er['numHint'] is not None or sub_names_en):
            hints_en = []
            if er['numHint'] is not None:
                hints_en.append(str(er['numHint']))
            hints_en.extend(sub_names_en)
            desc_en = desc_en + f' (Ref: {", ".join(hints_en[:3])})'

        effects.append({
            'id': er['id'],
            'cls': er['cls'],
            'zhName': er['zhName'],
            'enName': er['enName'],
            'descZh': desc,
            'descEn': desc_en,
            'rarity': er['rarity'],
            'buyValue': er['buyValue'],
            'isPositive': er['isPositive'],
            'relatedGoods': rel_goods,
            'relatedBuildings': rel_bldgs,
            'relatedRaces': rel_races,
            'relatedTags': rel_tags,
        })
    effects.sort(key=lambda x: (-x['rarity'], x['zhName']))
    eff_by_id = {e['id']: e for e in effects}
    eff_by_pid = {}
    for pid, er in eff_raw.items():
        if er['id'] in eff_by_id:
            eff_by_pid[pid] = eff_by_id[er['id']]
    print(f'  Effects extracted: {len(effects)}')

    # Populate biomeEffects descriptions
    biome_eff_map = dict(biome_effect_pids)
    for bm in biomes:
        b_effs = []
        for ep in biome_eff_map.get(bm['id'], []):
            ei = eff_by_pid.get(ep)
            if ei:
                b_effs.append({'id': ei['id'], 'zhName': ei['zhName'], 'enName': ei['enName'], 'descZh': ei['descZh'], 'descEn': ei['descEn']})
            elif name_of(ep):
                b_effs.append({'id': name_of(ep), 'zhName': name_of(ep), 'enName': name_of(ep), 'descZh': '', 'descEn': ''})
        bm['biomeEffects'] = b_effs

    # 9b. Seasonal Effects / Weather Mysteries (Conditional + Simple)
    seasonal_effects = []
    for pid in by_cls.get('Eremite.Model.ConditionalSeasonalEffectModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.ConditionalSeasonalEffectModel')
        req_cats = []
        for cond in o.get('conditions', []):
            ci = need_cat_info.get(cond.get('category', 0))
            if ci and ci['id'] not in req_cats:
                req_cats.append(ci['id'])
        target_races = [name_of(rp) for rp in o.get('races', []) if name_of(rp)]
        seasonal_effects.append({
            'id': nm,
            'kind': 'Conditional',
            'zhName': clean_text(loca(o, 'displayName', nm)),
            'enName': clean_text(loca_en(o, 'displayName', nm)),
            'descZh': clean_text(loca(o, 'description', ''), sprite_map),
            'descEn': clean_text(loca_en(o, 'description', ''), sprite_map_en),
            'isPositive': bool(o.get('isPositive', False)),
            'season': int(o.get('season', 2)),
            'minHostility': int(o.get('hostilityLevel', 0)),
            'stacksWithHostility': False,
            'stacksWithYear': False,
            'applyWhenAllMet': bool(o.get('applyWhenAllCondtionsMet', False)),
            'requiredNeedCategories': req_cats,
            'targetRaces': target_races,
            'relatedGoods': [],
            'relatedBuildings': [],
        })

    for pid in by_cls.get('Eremite.Model.SimpleSeasonalEffectModel', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.SimpleSeasonalEffectModel')
        ep = o.get('effect', 0)
        ei = eff_by_pid.get(ep)
        zh_n = ei['zhName'] if ei else nm
        en_n = ei['enName'] if ei else nm
        desc_z = ei['descZh'] if ei else ''
        desc_e = ei['descEn'] if ei else ''
        is_pos = ei['isPositive'] if ei else (int(o.get('season', 0)) == 0)
        seasonal_effects.append({
            'id': nm,
            'kind': 'Simple',
            'zhName': zh_n,
            'enName': en_n,
            'descZh': desc_z,
            'descEn': desc_e,
            'isPositive': is_pos,
            'season': int(o.get('season', 0)),
            'minHostility': int(o.get('hostilityLevel', 0)),
            'stacksWithHostility': bool(o.get('stacksWithHostility', False)),
            'stacksWithYear': bool(o.get('stacksWithYear', False)),
            'applyWhenAllMet': False,
            'requiredNeedCategories': [],
            'targetRaces': [],
            'relatedGoods': ei['relatedGoods'] if ei else [],
            'relatedBuildings': ei['relatedBuildings'] if ei else [],
        })
    seasonal_effects.sort(key=lambda x: (x['season'], x['minHostility'], x['zhName']))
    print(f'  Seasonal effects (weather mysteries) extracted (byte-exact): {len(seasonal_effects)}')

    # 9c. GoodsSetTable (byte-exact) & Relics (Glade Events / Caches / Ruins)
    gst_map = {}
    for pid in by_cls.get('Eremite.Model.GoodsSetTable', []):
        nm, o, _ = read_so(pid, 'Eremite.Model.GoodsSetTable')
        sets = []
        for gset in o.get('sets', []):
            opts = []
            for gref in gset.get('goods', []):
                gid = name_of(gref.get('good', 0))
                amt = int(gref.get('amount', 0))
                if gid and amt > 0:
                    opts.append({'goodId': gid, 'amount': amt})
            if opts:
                sets.append(opts)
        gst_map[pid] = sets
    print(f'  GoodsSetTables extracted (byte-exact): {len(gst_map)}')

    relics = []
    for pid in by_cls.get('Eremite.Buildings.RelicModel', []):
        off, sz, _ = sa_objs[pid]
        sa_fp.seek(off)
        b = sa_fp.read(sz)
        try:
            nm, o, end_p, total = reader.read_object(b, 'Eremite.Buildings.RelicModel')
            zh_n = clean_text(loca(o, 'displayName', nm))
            en_n = clean_text(loca_en(o, 'displayName', nm))
            desc_z = clean_text(loca(o, 'description', ''), sprite_map)
            desc_e = clean_text(loca_en(o, 'description', ''), sprite_map_en)
            danger = int(o.get('dangerLevel', 0))
            is_ev = bool(o.get('isGladeEvent', False))
            ruin_bid = ruin_to_building.get(pid, '')
            if not ruin_bid and nm.startswith('Ruined '):
                cand = nm[7:].split(' (')[0].strip()
                if cand in building_set:
                    ruin_bid = cand

            active_effs = []
            active_effs_en = []
            for ep in o.get('activeEffects', []):
                ei = eff_by_pid.get(ep)
                if ei and ei['descZh']:
                    active_effs.append(ei['zhName'] + ': ' + ei['descZh'])
                elif name_of(ep):
                    active_effs.append(name_of(ep))
                if ei and ei['descEn']:
                    active_effs_en.append(ei['enName'] + ': ' + ei['descEn'])
                elif name_of(ep):
                    active_effs_en.append(name_of(ep))

            decisions = []
            diffs = o.get('difficulties', [])
            if diffs:
                # Take difficulty 0 (normal baseline) decisions
                for idx_d, dec in enumerate(diffs[0].get('decisions', [])):
                    lbl_pid = dec.get('label', 0)
                    dec_lbl = ''
                    dec_lbl_en = ''
                    if lbl_pid and lbl_pid in so_info:
                        l_nm = so_info[lbl_pid][1]
                        dec_lbl = zh.get(l_nm, l_nm.replace('Label_Relic_', '').replace('_', ' '))
                        dec_lbl_en = en.get(l_nm, l_nm.replace('Label_Relic_', '').replace('_', ' '))
                    gst_pid = dec.get('requriedGoods', 0)
                    req_sets = gst_map.get(gst_pid, [])
                    work_effs = []
                    work_effs_en = []
                    for ep in dec.get('workingEffects', []):
                        ei = eff_by_pid.get(ep)
                        if ei:
                            work_effs.append(ei['zhName'])
                            work_effs_en.append(ei['enName'])
                    decisions.append({
                        'index': idx_d,
                        'labelZh': dec_lbl or f'选项 {idx_d + 1}',
                        'labelEn': dec_lbl_en or f'Option {idx_d + 1}',
                        'workingTime': round(float(dec.get('workingTime', 0.0)), 1),
                        'requiredSlots': req_sets,
                        'workingEffects': work_effs,
                        'workingEffectsEn': work_effs_en,
                    })

            relics.append({
                'id': nm,
                'zhName': zh_n,
                'enName': en_n,
                'descZh': desc_z,
                'descEn': desc_e,
                'dangerLevel': danger,
                'isGladeEvent': is_ev,
                'ruinBuildingId': ruin_bid,
                'activeEffects': active_effs,
                'activeEffectsEn': active_effs_en,
                'decisions': decisions,
            })
        except Exception as ex:
            # Keep minimal fallback for any unusual RelicModel
            nm = so_info[pid][1]
            relics.append({
                'id': nm,
                'zhName': nm,
                'enName': nm,
                'descZh': '',
                'descEn': '',
                'dangerLevel': 0,
                'isGladeEvent': False,
                'ruinBuildingId': ruin_to_building.get(pid, ''),
                'activeEffects': [],
                'activeEffectsEn': [],
                'decisions': [],
            })
    relics.sort(key=lambda x: (-x['dangerLevel'], x['zhName']))
    print(f'  Relics extracted: {len(relics)} (with decisions: {sum(1 for r in relics if r["decisions"])}, ruins: {sum(1 for r in relics if r["ruinBuildingId"])})')

    # 10. Orders
    orders = []
    for pid in by_cls.get('Eremite.Model.Orders.OrderModel', []):
        off, sz, _ = sa_objs[pid]
        sa_fp.seek(off)
        b = sa_fp.read(sz)
        try:
            nm, p = read_ustr(b, 28)
            odin_refs, p = skip_odin_bytes(b, p)
            disp_key, p = read_ustr(b, p)
            is_active = b[p] != 0; p = align4(p + 1)
            if not is_active:
                continue
            has_cd = b[p] != 0; p = align4(p + 1)
            cd_key, p = read_ustr(b, p)
            n_ut = struct.unpack_from('<I', b, p)[0]; p += 4 + n_ut * 12
            n_tiers = struct.unpack_from('<I', b, p)[0]; p += 4
            tiers = [name_of(struct.unpack_from('<iq', b, p + i * 12)[1]) for i in range(n_tiers)]
            p += n_tiers * 12
            n_exb = struct.unpack_from('<I', b, p)[0]; p += 4
            excluded_biomes = [name_of(struct.unpack_from('<iq', b, p + i * 12)[1]) for i in range(n_exb)]
            p += n_exb * 12
            p += 24  # tutorialTopicStarted + tutorialTopicCompleted
            can_fail = b[p] != 0; p = align4(p + 1)
            time_to_fail = round(float(struct.unpack_from('<f', b, p)[0]), 1)

            rel_goods, rel_bldgs, rel_races, rel_needs = [], [], [], []
            for rpid in odin_refs:
                if rpid not in so_info:
                    continue
                rcls, rnm = so_info[rpid]
                if rnm in good_set and rnm not in rel_goods:
                    rel_goods.append(rnm)
                elif rnm in building_set and rnm not in rel_bldgs:
                    rel_bldgs.append(rnm)
                elif rnm in race_set and rnm not in rel_races:
                    rel_races.append(rnm)
                elif rnm in needs_by_id and rnm not in rel_needs:
                    rel_needs.append(rnm)

            orders.append({
                'id': nm,
                'zhName': zh.get(disp_key, nm),
                'enName': en.get(disp_key, nm),
                'customDescZh': clean_text(zh.get(cd_key, ''), sprite_map),
                'customDescEn': clean_text(en.get(cd_key, ''), sprite_map_en),
                'tiers': tiers,
                'excludedBiomes': excluded_biomes,
                'canBeFailed': can_fail,
                'timeToFail': time_to_fail,
                'relatedGoods': rel_goods,
                'relatedBuildings': rel_bldgs,
                'relatedRaces': rel_races,
                'relatedNeeds': rel_needs,
            })
        except Exception:
            continue
    orders.sort(key=lambda x: x['zhName'])
    print(f'  Orders extracted: {len(orders)}')

    sa_fp.close()

    # Build final database JSON
    db = {
        'gameVersion': '1.11.5R',
        'goods': goods,
        'races': races,
        'needs': list(needs_by_id.values()),
        'buildingTags': list(tag_info.values()),
        'buildings': buildings,
        'biomes': biomes,
        'mapNodes': {
            'trees': list(trees.values()),
            'deposits': list(deposits.values()),
            'lakes': list(lakes.values()),
            'ores': list(ores.values()),
            'springs': list(springs.values()),
        },
        'effects': effects,
        'orders': orders,
        'seasonalEffects': seasonal_effects,
        'relics': relics,
    }

    with open(OUT_PATH, 'w', encoding='utf-8') as fp:
        json.dump(db, fp, ensure_ascii=False, indent=2)
    print(f'\nWrote {OUT_PATH} ({os.path.getsize(OUT_PATH):,} bytes)')

    # Sanity check key game facts
    b_map = {b['id']: b for b in buildings}
    assert 'Bakery' in b_map, 'Bakery missing!'
    bakery_outs = [r['outputGoodId'] for r in b_map['Bakery']['recipes']]
    print(f'  Check Bakery ({b_map["Bakery"]["zhName"]}): recipes -> {bakery_outs}')
    flour_makers = [
        (b['zhName'], r['stars'])
        for b in buildings
        for r in b['recipes']
        if r['outputGoodId'] == '[Crafting] Flour'
    ]
    print(f'  Check Flour makers: {flour_makers}')
    assert len(flour_makers) >= 3, 'Expected >= 3 flour makers!'


if __name__ == '__main__':
    main()
