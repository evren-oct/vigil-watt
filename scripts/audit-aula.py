"""Reproduce AULA reference tables from the public downloads page and extracted renderer."""
from pathlib import Path
from collections import Counter
from hashlib import sha256
import argparse
import re
import json

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'docs/hardware/reference/aula-sources.json'
CATALOG = ROOT / 'src/VigilWatt.Core/Plugins/Aula/aula-catalog.json'


def extract(page, js):
    records = json.JSONDecoder().raw_decode(page.read_text(encoding='utf8').split('let ds = ', 1)[1])[0]
    downloads = [dict(id=r['id'], name=r['post_title'], links=re.findall('href="(https://cdn2.aulacn.com/[^"]+)', r['meta_value']))
                 for r in records if r['status'] == 1]
    script = js.read_text(encoding='utf8')
    matches = re.findall(r'vendorId:([\de]+),productId:([\de]+),supplierName:"aula",name:"([^"]+)",connectType:"([^"]+)"', script)
    if not matches or len(matches) != script.count('supplierName:"aula"'):
        raise ValueError('Review renderer schema')
    keyboards = [dict(id=f'{int(float(v)):04X}:{int(float(p)):04X}', product=n, link=t)
                 for v, p, n, t in matches]
    return dict(rendererSha256=sha256(js.read_bytes()).hexdigest(), downloads=downloads, keyboards=keyboards)


def check(data):
    catalog = json.loads(CATALOG.read_text(encoding='utf8'))
    models = {(k['id'], k['product'].strip()) for k in data['keyboards'] if k['link'] == '2.4G'}
    seen = set()
    for r in catalog['routes']:
        if r['key'] in seen or not r['evidence'] or not r['interfaces']:
            raise ValueError(r['key'])
        seen.add(r['key'])
        if r['kind'] == 'Keyboard' and (r['id'], r['product']) not in models:
            raise ValueError(r['product'])
    print(len(data['downloads']), 'downloads,', len(data['keyboards']), 'definitions,',
          len({k['id'] for k in data['keyboards']}), 'identities,',
          Counter(r['transport'] for r in catalog['routes']))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--page', type=Path)
    parser.add_argument('--renderer', type=Path)
    parser.add_argument('--write', action='store_true')
    args = parser.parse_args()
    if bool(args.page) != bool(args.renderer) or (args.write and not args.page):
        parser.error('Provide both source files to extract')
    if args.page:
        snapshot = extract(args.page, args.renderer)
        check(snapshot)
        if args.write:
            OUT.write_text(json.dumps(snapshot, ensure_ascii=False, indent=2) + '\n', encoding='utf8')
        elif snapshot != json.loads(OUT.read_text(encoding='utf8')):
            raise SystemExit('AULA snapshot drift')
    else:
        check(json.loads(OUT.read_text(encoding='utf8')))
