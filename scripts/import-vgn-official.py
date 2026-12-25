#!/usr/bin/env python3
"""把 Issue #125 的 VGN 官方设备表转成只读账本。

只读取 _device_table.txt，不下载、不打开 HID、不发帧。当前运行代码已知的
F1 V5 / F2 型号标 runtime-active；其余记录保持 candidate，等待协议与接口证据。
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
from collections import Counter
from datetime import date
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_OUT = ROOT / "docs" / "hardware" / "reference" / "vgn-official.json"

RUNTIME = {
    (0x391D, 0x1A23): ("vgn-kc2", "F1 V5 2.4G"),
    (0x391D, 0x1026): ("vgn-kc2", "F1 V5 有线"),
    (0x3554, 0xFB56): ("vgn-y2", "F2 2.4G"),
    (0x3554, 0xFB57): ("vgn-y2", "F2 有线"),
}

KIND = {
    "deviceMouse": "mouse",
    "deviceKeyboard": "keyboard",
    "deviceHeadset": "headset",
}


def parse_row(line: str) -> dict[str, object] | None:
    parts = line.split()
    if len(parts) < 5 or not parts[0].isdigit() or not parts[1].isdigit():
        return None
    vid = int(parts[0])
    pid = int(parts[1])
    family = parts[2]
    report_id = parts[-2]
    device_type = parts[-1]
    model = " ".join(parts[3:-2]).strip() or f"VGN {family} (unnamed)"
    protocol, runtime_name = RUNTIME.get((vid, pid), (None, None))
    return {
        "officialKey": f"vgn:{vid:04x}:{pid:04x}:{model}",
        "model": model,
        "kind": KIND.get(device_type, "unknown"),
        "officialProtocolFamily": family,
        "identities": [{"vid": f"0x{vid:04x}", "pid": f"0x{pid:04x}", "role": "unknown"}],
        "reportId": int(report_id) if report_id.isdigit() else None,
        "coverage": "runtime-active" if protocol else "candidate",
        "runtimeRef": f"protocol:{protocol}" if protocol else None,
        "runtimeName": runtime_name,
        "evidence": [],
        "notes": "" if protocol else "Issue #125 官方设备表；协议与接口指纹尚未接入 VigilWatt",
    }


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for chunk in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--table", required=True, help="_device_table.txt 路径")
    parser.add_argument("--zip", help="protocols.zip 路径，用于记录 SHA256")
    parser.add_argument("--out", default=str(DEFAULT_OUT))
    args = parser.parse_args()

    table = Path(args.table)
    rows = [row for line in table.read_text(encoding="utf-8", errors="replace").splitlines()
            if (row := parse_row(line)) is not None]
    original_keys = [str(row["officialKey"]) for row in rows]
    duplicate_keys = sorted(
        key for key, count in Counter(original_keys).items() if count > 1
    )
    seen: dict[str, int] = {}
    for row in rows:
        key = str(row["officialKey"])
        seen[key] = seen.get(key, 0) + 1
        if seen[key] > 1:
            row["officialKey"] = f"{key}#{seen[key]}"
    source_zip = Path(args.zip) if args.zip else None
    ledger = {
        "schemaVersion": 1,
        "brand": "VGN",
        "source": {
            "issue": "https://github.com/evren-oct/vigil-watt/issues/125",
            "attachment": "protocols.zip",
            "capturedAt": date.today().isoformat(),
            "sha256": sha256(source_zip) if source_zip and source_zip.exists() else "待补",
            "files": ["_device_table.txt", "_overview.md"],
            "license": "Issue #125 未声明许可；仅作设备事实与协议证据，不复制实现代码",
        },
        "runtimeExceptions": [
            {
                "officialKey": "vgn:320f:5088",
                "model": "V98 Pro",
                "kind": "keyboard",
                "identities": [{"vid": "0x320f", "pid": "0x5088", "role": "unknown"}],
                "coverage": "runtime-active",
                "runtimeRef": "protocol:vgn-v98pro-1a",
                "notes": "当前代码已有运行条目；不在 Issue #125 的 155 条设备表中",
            }
        ],
        "records": rows,
    }
    out = Path(args.out)
    out.write_text(json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {out.relative_to(ROOT)}: {len(rows)} records, {len(duplicate_keys)} duplicate keys")
    return 1 if duplicate_keys else 0


if __name__ == "__main__":
    raise SystemExit(main())
