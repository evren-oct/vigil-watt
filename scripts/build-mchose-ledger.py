#!/usr/bin/env python3
"""合并 MCHOSE 官方源与文档表，生成可核对的全量账本。

来源分层：
- cardList：官方 CZ 键盘源；当前只作为未合并源保留，不参与本账本记录；
- productKeys：官方运行时 JS 里的 productKey；
- docs/hardware/reference/mchose-catalog.md：BY 密码表、鼠标 Vb、耳机/音箱表。

文档表不是独立官方导出；账本会把来源写清楚，未验证条目一律 candidate。
"""

from __future__ import annotations

import json
import re
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
DOCS = ROOT / "docs" / "hardware" / "reference"
CATALOG_DOC = DOCS / "mchose-catalog.md"
RUNTIME_CATALOG = ROOT / "src" / "VigilWatt.Core" / "Plugins" / "Mchose" / "mchose-catalog.json"
PROTOCOLS = ROOT / "src" / "VigilWatt.Core" / "Plugins" / "Mchose" / "specs" / "mchose.protocols.json"
VENDOR_COVERAGE = ROOT / "scripts" / "vendor-coverage.json"
PRODUCT_KEYS = DOCS / "mchose-official-productkeys.json"
OUT = DOCS / "mchose-official-ledger.json"

PAIR = re.compile(r"0x([0-9a-fA-F]{1,4}):0x([0-9a-fA-F]{1,4})")


def table_rows(lines: list[str]) -> list[list[str]]:
    rows = []
    for line in lines:
        text = line.strip()
        if not text.startswith("|") or set(text.replace("|", "").strip()) <= {"-", " "}:
            continue
        cells = [cell.strip() for cell in text.strip("|").split("|")]
        if cells and cells[0] in {"型号", "型号键"}:
            continue
        rows.append(cells)
    return rows


def between(text: str, start: str, end: str) -> list[str]:
    start_index = text.index(start)
    end_index = text.index(end, start_index + len(start))
    return text[start_index:end_index].splitlines()


def identities(cell: str, role: str = "unknown") -> list[dict]:
    return [
        {"vid": f"0x{vid.lower()}", "pid": f"0x{pid.lower()}", "role": role}
        for vid, pid in PAIR.findall(cell)
    ]


def runtime_data() -> tuple[dict[str, dict], dict[tuple[str, str], dict], dict[str, dict]]:
    catalog = json.loads(RUNTIME_CATALOG.read_text(encoding="utf-8"))
    protocols = json.loads(PROTOCOLS.read_text(encoding="utf-8")).get("protocols") or {}
    coverage = json.loads(VENDOR_COVERAGE.read_text(encoding="utf-8"))
    mchose = next(brand for brand in coverage.get("brands") or [] if brand.get("id") == "Mchose")
    evidence_by_ref = mchose.get("capabilityEvidence") or {}
    models: dict[str, dict] = {}
    transports: dict[tuple[str, str], dict] = {}

    for entry in catalog.get("devices") or []:
        key = (str(entry.get("vid") or "").lower(), str(entry.get("pid") or "").lower())
        if not key[0] or not key[1]:
            continue
        model = str(entry.get("model") or "").strip()
        if not model:
            continue
        capabilities = entry.get("capabilities") or {}
        supported = str(capabilities.get("batteryRead") or "").lower() == "supported"
        protocol = str(entry.get("protocol") or "")
        item = {
            "runtimeRef": f"device:{key[0]}:{key[1]}",
            "coverage": "runtime-active" if supported else "runtime-passive",
            "protocol": protocol,
            "kind": str((protocols.get(protocol) or {}).get("kind") or ""),
        }
        previous = models.get(model.casefold())
        if previous is None or (previous["coverage"] != "runtime-active" and supported):
            models[model.casefold()] = item

    for entry in catalog.get("transports") or []:
        key = (str(entry.get("vid") or "").lower(), str(entry.get("pid") or "").lower())
        if not key[0] or not key[1]:
            continue
        capabilities = entry.get("capabilities") or {}
        supported = str(capabilities.get("batteryRead") or "").lower() == "supported"
        protocol = str(entry.get("protocol") or "")
        transports[key] = {
            "runtimeRef": f"transport:{key[0]}:{key[1]}",
            "coverage": "runtime-active" if supported else "runtime-passive",
            "protocol": protocol,
            "kind": str((protocols.get(protocol) or {}).get("kind") or ""),
        }

    return models, transports, evidence_by_ref


def main() -> int:
    text = CATALOG_DOC.read_text(encoding="utf-8")
    records: list[dict] = []
    runtime_models, runtime_transports, evidence_by_ref = runtime_data()

    def add(family: str, model: str, kind: str, ids: list[dict],
            official_key: str | None = None, **extra) -> None:
        matched = runtime_models.get(model.casefold())
        if matched is None and model.casefold().startswith("2.4g wireless"):
            matched = next(
                (runtime_transports[(identity["vid"], identity["pid"])] for identity in ids
                 if (identity["vid"], identity["pid"]) in runtime_transports),
                None,
            )
        if matched is not None and kind == "unknown":
            kind = matched.get("kind") or kind
        evidence = []
        if matched is not None:
            evidence = [f"{name}: {text}" for name, text in
                        (evidence_by_ref.get(matched["runtimeRef"]) or {}).items()]
        record = {
            "officialKey": official_key or f"mchose:{family}:{model}:{len(records) + 1}",
            "model": model,
            "kind": kind,
            "officialProtocolFamily": family,
            "identities": ids,
            "coverage": matched["coverage"] if matched else "candidate",
            "runtimeRef": matched["runtimeRef"] if matched else None,
            "evidence": evidence,
            "notes": ("" if evidence else "运行态缺能力证据") if matched
                     else "厂商资料/文档记录；运行身份、接口与证据未闭环",
        }
        record.update(extra)
        records.append(record)

    for cells in table_rows(between(text, "### 1.1", "### 1.2")):
        if len(cells) >= 2:
            add("CZ", cells[0], "keyboard", identities(cells[1]))

    for cells in table_rows(between(text, "### 1.2", "### 1.3")):
        if len(cells) >= 2:
            add("BY", cells[0], "keyboard", [], sessionPassword=cells[1].strip("`"))

    for cells in table_rows(between(text, "### 1.3", "### 1.4")):
        if len(cells) >= 2:
            pids = re.findall(r"0x[0-9a-fA-F]{1,4}", cells[1])
            ids = []
            for index, pid in enumerate(pids):
                ids.append({"vid": "0x3837", "pid": pid.lower(), "role": "body" if index == 0 else "dongle"})
            add("Vb", cells[0], "mouse", ids)

    for cells in table_rows(between(text, "### 1.4", "## 2")):
        if len(cells) >= 2:
            ids = identities(cells[1])
            for model in [item.strip() for item in cells[0].split("/") if item.strip()]:
                add("headset", model, "headset", ids)

    existing = {record["model"].casefold() for record in records}
    product_keys = json.loads(PRODUCT_KEYS.read_text(encoding="utf-8"))
    for item in product_keys.get("records") or []:
        model = str(item["model"]).replace("MCHOSE ", "", 1).strip()
        if model.casefold() == "k7 ultra":
            model = "K7 Ultra"
        identity = {"vid": item["vid"].lower(), "pid": item["pid"].lower(), "role": "unknown"}
        if model.casefold() in existing:
            for record in records:
                if record["model"].casefold() == model.casefold():
                    if identity not in record["identities"]:
                        record["identities"].append(identity)
                    break
        else:
            add("productKey", model, "unknown", [identity], official_key=item["productKey"])
            existing.add(model.casefold())

    official_ids = {
        (identity["vid"], identity["pid"])
        for record in records
        for identity in record["identities"]
    }
    runtime_exceptions = []
    catalog = json.loads(RUNTIME_CATALOG.read_text(encoding="utf-8"))
    protocols = json.loads(PROTOCOLS.read_text(encoding="utf-8")).get("protocols") or {}
    runtime_catalog = {}
    for kind, entries in (("device", catalog.get("devices") or []),
                          ("transport", catalog.get("transports") or [])):
        for entry in entries:
            key = (str(entry.get("vid") or "").lower(), str(entry.get("pid") or "").lower())
            if not key[0] or not key[1] or key in official_ids:
                continue
            capabilities = entry.get("capabilities") or {}
            supported = str(capabilities.get("batteryRead") or "").lower() == "supported"
            protocol = str(entry.get("protocol") or "")
            runtime_ref = f"{kind}:{key[0]}:{key[1]}"
            candidate = {
                "supported": supported,
                "runtimeRef": runtime_ref,
                "model": str(entry.get("model") or ""),
                "protocol": protocol,
                "kind": kind,
            }
            previous = runtime_catalog.get(key)
            if previous is None or (supported and not previous["supported"]):
                if previous and previous.get("model"):
                    candidate["model"] = previous["model"]
                runtime_catalog[key] = candidate
            elif candidate["model"] and not previous.get("model"):
                previous["model"] = candidate["model"]

    for key, item in runtime_catalog.items():
        runtime_ref = item["runtimeRef"]
        evidence = [f"{name}: {text}" for name, text in
                    (evidence_by_ref.get(runtime_ref) or {}).items()]
        runtime_exceptions.append({
            "officialKey": f"runtime:{runtime_ref}",
            "model": item["model"] or f"{key[0]}:{key[1]}",
            "kind": str((protocols.get(item["protocol"]) or {}).get("kind") or "unknown"),
            "officialProtocolFamily": "runtime-only",
            "identities": [{"vid": key[0], "pid": key[1], "role": "unknown"}],
            "coverage": "runtime-active" if item["supported"] else "runtime-passive",
            "runtimeRef": runtime_ref,
            "evidence": evidence,
            "notes": "运行目录有、官方账本未收录",
        })

    counts = Counter(record["coverage"] for record in records)
    exception_counts = Counter(record["coverage"] for record in runtime_exceptions)
    ledger = {
        "schemaVersion": 1,
        "brand": "MCHOSE",
        "source": {
            "historicalCount": 97,
            "files": [
                "docs/hardware/reference/mchose-official-productkeys.json",
                "docs/hardware/reference/mchose-catalog.md",
                "src/VigilWatt.Core/Plugins/Mchose/specs/mchose-k7-ultra.protocols.json",
                "scripts/vendor-coverage.json",
            ],
            "unmergedSources": [
                "docs/hardware/reference/mchose-official-cardList-data.json",
            ],
            "completeness": "productKeys+docs+runtime",
        },
        "records": records,
        "runtimeExceptions": runtime_exceptions,
        "statusCounts": dict(sorted(counts.items())),
        "runtimeExceptionCounts": dict(sorted(exception_counts.items())),
    }
    OUT.write_text(json.dumps(ledger, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"wrote {OUT.relative_to(ROOT)}: {len(records)} records, {dict(counts)}, "
          f"{len(runtime_exceptions)} runtime exceptions {dict(exception_counts)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
