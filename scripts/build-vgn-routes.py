"""Build identity and receive-only routes from pinned R1 snapshots. No USB access."""
from collections import defaultdict
from pathlib import Path
import json
import argparse

ROOT = Path(__file__).resolve().parents[1]
REF = ROOT / "docs/hardware/reference"
OUTPUT = ROOT / "src/VigilWatt.Core/Plugins/Vgn/vgn-catalog.json"

# Exact product-specific evidence, reviewed independently from the official identity list.
# Neither a family match nor a receiver flag grants permission.
QUERIES = {
    "3554:F503": ("f1pro", "vigil-watt#103:b310c95"),
    "3554:F505": ("f1pro", "vigil-watt#172:F505"),
    "3554:F506": ("f1pro", "vigil-watt#172:F506"),
    "391D:1A25": ("ryMouse", "vgn-hub-linux:2b93e87"),
    "391D:1028": ("ryCable", "vgn-hub-linux:2b93e87"),
    "391D:1A04": ("ryMouse", "myfinder:43ea590"),
    "391D:2A05": ("ryKeyboard", "BrimDeck:5b2deaef"),
    "391D:1A2A": ("falcon", "myfinder#912"),
    "258A:024F": ("v3", "myfinder#190"),
    "391D:2A03": ("v4", "myfinder#530"),
}
# Windows frame prefixes include the report ID. No configuration commands.
PREFIX = dict(f1pro="0804000000000000000000000000000049", ryMouse="00F700000000000008", ryKeyboard="00F700000000000008",
              ryCable="008A00000000000075", falcon="A00225", v3="134A01", v4="0987000001")
# A constraint is [offset, min, max] or [offset, min, max, ...permitted values].
# The length includes the report ID, even for an unnumbered Windows Feature.
def rule(header, size, level, *checks, **options):
    return dict(header=header, minSize=size, maxSize=options.pop("maximum", size),
                level=level, checks=checks, **options)


RULES = {
    "ryMouse": rule("0000", 65, 3, [5, 0, 0], feature=True),
    "ryCable": rule("00", 65, 2, [1, 0, 138, 0, 138], feature=True),
    "ryKeyboard": rule("00", 65, 2, [1, 0, 1], [4, 0, 0], [7, 1, 3, 1, 3], [9, 0, 0],
                       feature=True, kind="Keyboard"),
    "falcon": rule("A10225", 64, 3),
    "v3": rule("134A0100", 20, 5, checksum="sum", charge=6, mask=240, charging=16, kind="Keyboard"),
    "v4": rule("098700", 64, 7, [4, 1, 1], [5, 0, 0], [6, 2, 56], kind="Keyboard", requestChecksum="complement"),
    "kc2": rule("B406", 64, 20, levelMask=127),
    "f1pro": rule("080400", 17, 6, [5, 2, 2], checksum="vendor17", charge=7, charging=1),
    "compx": rule("080400", 17, 6, checksum="vendor17", outputSize=17),
    "yjx": rule("005530", 65, 9, [10, 0, 0]),
    "ld": rule("A00225", 33, 3, alternate="falcon"),
    "king": rule("201100", 64, 17, [8, 8, 8]),
    "n87": rule("F03002", 64, 8, [4, 2, 2], [9, 0, 1], checksum="tail", checksumAt=3, kind="Keyboard"),
    "ws": rule("0400001A06", 17, 8, [9, 0, 1], sizes=[17, 64], maximum=64, kind="Keyboard"),
    "siren": rule("020B01", 13, 4, levels={**{str(i): (i+1)*10 for i in range(10)}, "255": 10},
                  kind="Headset", outputSize=65),
    "zhou": rule("5565", 3, 2, maximum=64, rejectEcho=1, kind="Headset", outputSize=64),
}
for name, prefix in PREFIX.items():
    RULES[name]["request"] = prefix
RULES["v3"]["requestChecksum"] = "sum"
PASSIVE = {
    "vgn-kc2": "kc2", "vgn-y2": "compx", "vgn-f1-pm": "compx",
    "yongjiaxin": "yjx", "vgn-ldMs": "ld", "vgn-king": "king",
    "yjxkeyboard": "n87",
}


def catalog():
    groups = defaultdict(list)
    for source in ("web", "desktop"):
        for pos, r in enumerate(json.loads((REF / f"vgn-{source}.json").read_text(encoding="utf8"))["records"], 1):
            key = f"{r['vendorId']:04X}:{r['productId']:04X}"
            groups[key].append((source, pos, r))
    rows = []
    for key, entries in sorted(groups.items()):
        r = entries[0][2]
        family = r['customDeviceType']
        if any(x['customDeviceType'] != family for _, _, x in entries):
            raise ValueError(key)
        names = list(dict.fromkeys(x.get('productName', '').strip() for _, _, x in entries if x.get('productName', '').strip()))
        path = next((x['path'].lower() for src, _, x in entries if src == 'desktop' and x.get('path')), r.get('path', ''))
        page, usage = r.get('usagePage'), r.get('usage')
        if key == '391D:1A2A':
            path = 'mi_00&col03'  # #912, actual 64-byte interface
        if key == '391D:0010':
            page, usage = 140, 1
        if key == '372E:10BB':
            page, usage = 12, 1
        if key == '3554:F503':
            names = ['VGN F1 Pro']
        row = dict(id=key, family=family, models=names, path=path, page=page, usage=usage,
                   web=[n for src, n, _ in entries if src == 'web'],
                   desktop=[n for src, n, _ in entries if src == 'desktop'])
        if key in QUERIES:
            route, evidence = QUERIES[key]
            if key in ("3554:F505", "3554:F506"):
                product = "VGN Dragonfly 4K Receiver" if key == "3554:F505" else "VGN F1 MOBA"
                row.update(product=product, query=route, passiveFallback="compx")
            row.update(query=route, batteryRead='supported', evidence=evidence)
        elif key == '320F:5088':
            row.update(legacy='vgn-v98pro-1a', product='VGN V98 PRO')
        elif key in ('391D:1A23', '391D:1026', '391D:1A21', '3554:FB56', '3554:FB57'):
            row.update(legacy=family)
        elif key == '391D:0010':
            row.update(listen='siren', product='VGN Siren V2 Mixer')
        elif key == '372E:10BB':
            row.update(listen='zhou')
        elif family == 'beiying' and r.get('receiver') and key != '3554:FA09':
            row.update(listen='v3')
        elif family == 'bykeyboard' and r.get('receiver') and key != '391D:2A06':
            row.update(listen='v4')
        elif family == 'weisheng' and key == '373B:1029':
            row.update(listen='ws')
        elif family in PASSIVE:
            row.update(listen=PASSIVE[family])
        if key == '391D:1A2A':
            row.update(product='Falcon 3 Extreme', version=0x0129)
        rows.append(row)
    if len(rows) != 171 or len({r['family'] for r in rows}) != 19 or not QUERIES.keys() <= groups.keys():
        raise ValueError("Review changed V HUB identities")
    return rows


def render():
    items = ',\n'.join('    ' + json.dumps(row, ensure_ascii=False) for row in catalog())
    rules = json.dumps(RULES, ensure_ascii=False, indent=2).replace('\n', '\n  ')
    return '{\n  "rules": ' + rules + ',\n  "devices": [\n' + items + '\n  ]\n}\n'


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--check', action='store_true')
    if parser.parse_args().check:
        if OUTPUT.read_text(encoding='utf8') != render():
            raise SystemExit("VGN catalog drift")
    else:
        OUTPUT.write_text(render(), encoding='utf8', newline='\n')
