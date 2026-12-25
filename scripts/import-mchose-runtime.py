#!/usr/bin/env python3
"""从厂商 main-*.js 的本地只读副本提取 MCHOSE 协议事实。

只输出提取事实（协议名、命令、reportId、PID、字段偏移线索）与来源
URL/版本/SHA256，不把完整 JS 写入仓库。
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DEFAULT_OUTPUT = ROOT / "docs" / "hardware" / "reference" / "mchose-runtime-facts.json"


def uniq(values: list[str]) -> list[str]:
    seen: set[str] = set()
    result: list[str] = []
    for value in values:
        if value in seen:
            continue
        seen.add(value)
        result.append(value)
    return result


def main() -> int:
    parser = argparse.ArgumentParser(description="提取 MCHOSE 运行时 JS 的协议事实")
    parser.add_argument("--input", required=True, help="厂商 main-*.js 的本地只读副本")
    parser.add_argument("--output", default=str(DEFAULT_OUTPUT), help="输出 JSON 路径")
    parser.add_argument("--source-url", default="", help="该 JS 的下载 URL")
    parser.add_argument("--version", default="", help="厂商版本号或文件名")
    args = parser.parse_args()

    source = Path(args.input)
    if not source.is_file():
        print(f"输入不存在: {source}")
        return 1
    text = source.read_text(encoding="utf-8", errors="replace")
    sha256 = hashlib.sha256(text.encode("utf-8")).hexdigest()

    commands = uniq(re.findall(r"0x0?9(?:00|01|05|06|0D|18|21|24)", text, re.IGNORECASE))
    report_ids = uniq(re.findall(r"reportId\s*[:=]\s*(0x[0-9A-Fa-f]{1,4}|\d+)", text))
    usage_pages = uniq(re.findall(r"usagePage\s*[:=]\s*(0x[0-9A-Fa-f]{1,4}|\d+)", text))
    pids = uniq(re.findall(r"newMouseWirelessPids\s*[:=]\s*\[([^\]]+)\]", text))
    product_keys = uniq(re.findall(r"MCHOSE[^\"']{0,80}\$\$\$\d+\$\$\$\d+", text))
    protocol_names = uniq(re.findall(r"(?:keyboard-v[0-9]|mchose-0x4d|cz-block|gmouse|mouse-a[0-9])", text))

    facts = {
        "schemaVersion": 1,
        "brand": "MCHOSE",
        "source": {
            "file": source.name,
            "url": args.source_url,
            "version": args.version or source.name,
            "sha256": sha256,
        },
        "facts": {
            "commands": commands,
            "reportIds": report_ids,
            "usagePages": usage_pages,
            "wirelessPidLists": pids,
            "productKeys": product_keys,
            "protocolNames": protocol_names,
        },
        "notes": [
            "本文件只保存提取事实与来源，不保存厂商 JS 正文。",
            "提取结果必须人工对照 docs/hardware/sources.md 后再进入运行目录。",
        ],
    }

    output = Path(args.output)
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps(facts, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {output}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
