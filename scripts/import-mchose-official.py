#!/usr/bin/env python3
"""把 MCHOSE 官方 cardList 与运行时 JS 的 productKey 抽成只读源数据。"""

from __future__ import annotations

import argparse
import base64
import hashlib
import io
import json
import re
import zipfile
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_OUT = ROOT / "docs" / "hardware" / "reference"

KIND = {1: "keyboard", 2: "mouse", 3: "headset", 4: "speaker", 5: "mouse", 6: "headset"}
PRODUCT_KEY = re.compile(r'MCHOSE[^"\']{0,120}?\$\$\$\d+\$\$\$\d+')
RUNTIME_PRODUCT_KEY = re.compile(r'productKey:"([^"]+)"')


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def decode_card_list(path: Path) -> list[dict]:
    wrapped = json.loads(path.read_text(encoding="utf-8"))
    raw = base64.b64decode(wrapped["__compressBase64__"])
    archive = zipfile.ZipFile(io.BytesIO(raw))
    return json.loads(archive.read("data.json"))["data"]


def card_list_ledger(rows: list[dict], source_path: Path) -> dict:
    records = []
    for row in rows:
        desc = str(row.get("desc") or "").strip()
        model = desc[:-2] if desc.endswith("配置") else desc
        device_type = (row.get("webdriverEnum") or {}).get("deviceType")
        identities = [
            {
                "vid": item.get("vendorId"),
                "pid": item.get("productId"),
                "usagePage": item.get("usagePage"),
                "usage": item.get("usage"),
                "priority": item.get("priority"),
                "role": "unknown",
            }
            for item in (row.get("identities") or [])
        ]
        records.append(
            {
                "officialKey": f"mchose:cardList:{desc}",
                "model": model,
                "kind": KIND.get(device_type, "unknown"),
                "identities": identities,
                "coverage": "candidate",
                "runtimeRef": None,
                "evidence": [],
                "notes": "官方 cardList 条目；尚未逐条映射到运行目录",
            }
        )
    return {
        "schemaVersion": 1,
        "brand": "MCHOSE",
        "source": {
            "product": "M HUB WEB cardList.json",
            "url": "https://cdn.mchose.com.cn/configCenter/custom/cardList.json?hash=8689c3cace",
            "version": "8689c3cace",
            "capturedAt": date.today().isoformat(),
            "sha256": sha256(source_path),
        },
        "records": records,
    }


def extract_product_keys(path: Path) -> dict:
    text = path.read_text(encoding="utf-8", errors="replace")
    keys = sorted(set(PRODUCT_KEY.findall(text)))
    runtime_keys = sorted(set(RUNTIME_PRODUCT_KEY.findall(text)))
    records = []
    for key in keys:
        model, vid, pid = key.rsplit("$$$", 2)
        records.append(
            {
                "productKey": key,
                "model": model,
                "vid": f"0x{int(vid):04x}",
                "pid": f"0x{int(pid):04x}",
                "coverage": "candidate",
                "notes": "从官方运行时 JS 抽取；身份角色与运行映射待核对",
            }
        )
    return {
        "schemaVersion": 1,
        "brand": "MCHOSE",
        "source": {
            "product": "M HUB WEB runtime JS",
            "sha256": sha256(path),
            "capturedAt": date.today().isoformat(),
            "license": "厂商运行时资源，仅抽取 productKey 事实；不复制实现代码",
        },
        "records": records,
        "runtimeProductKeys": runtime_keys,
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--card-list", required=True)
    parser.add_argument("--main-js", required=True)
    parser.add_argument("--out-dir", default=str(DEFAULT_OUT))
    args = parser.parse_args()

    out_dir = Path(args.out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    card_list_path = Path(args.card_list)
    main_js_path = Path(args.main_js)

    card_list = decode_card_list(card_list_path)
    ledger = card_list_ledger(card_list, card_list_path)
    product_keys = extract_product_keys(main_js_path)

    (out_dir / "mchose-official-cardList-data.json").write_text(
        json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    (out_dir / "mchose-official-productkeys.json").write_text(
        json.dumps(product_keys, ensure_ascii=False, indent=2) + "\n", encoding="utf-8"
    )
    print(f"cardList records={len(card_list)} productKeys={len(product_keys['records'])}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
