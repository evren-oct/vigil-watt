#!/usr/bin/env python3
"""只读审计厂商目录覆盖率。

不启动应用、不打开 HID、不发帧。Rapoo/Betop 从现有 JSON 计算缺口；
Mchose/VGN 没有可核对的官方账本时明确报 blocked，不把散文当覆盖。
"""

from __future__ import annotations

import argparse
import csv
import json
import sys
from collections import Counter
from datetime import date
from pathlib import Path
from typing import Any

ROOT = Path(__file__).resolve().parents[1]
MANIFEST = Path(__file__).with_name("vendor-coverage.json")
DEFAULT_REPORT = ROOT / "docs" / "hardware" / "reference" / "coverage-audit.md"


def load_json(path: Path) -> Any:
    text = path.read_text(encoding="utf-8")
    return json.loads(strip_trailing_commas(text))


def strip_trailing_commas(text: str) -> str:
    """项目目录允许尾随逗号；Python json 不允许，这里只剥字符串外的尾逗号。"""
    output: list[str] = []
    in_string = False
    escaped = False
    index = 0
    while index < len(text):
        char = text[index]
        if in_string:
            output.append(char)
            if escaped:
                escaped = False
            elif char == "\\":
                escaped = True
            elif char == '"':
                in_string = False
            index += 1
            continue

        if char == '"':
            in_string = True
            output.append(char)
            index += 1
            continue

        if char == ",":
            lookahead = index + 1
            while lookahead < len(text) and text[lookahead] in " \t\r\n":
                lookahead += 1
            if lookahead < len(text) and text[lookahead] in "}]":
                index += 1
                continue

        output.append(char)
        index += 1
    return "".join(output)


def load_protocols(path: str | None) -> dict[str, dict[str, Any]]:
    if not path:
        return {}
    data = load_json(ROOT / path)
    protocols = data.get("protocols") or {}
    return protocols if isinstance(protocols, dict) else {}


def hex_key(value: Any) -> str:
    if value is None:
        return ""
    text = str(value).strip().lower()
    if not text:
        return ""
    if text.startswith("0x"):
        text = text[2:]
    return f"0x{int(text, 16):04x}"


def has_supported_capability(entry: dict[str, Any]) -> bool:
    capabilities = entry.get("capabilities") or {}
    return any(str(value).lower() == "supported" for value in capabilities.values())


def supported_capabilities(entry: dict[str, Any]) -> list[str]:
    capabilities = entry.get("capabilities") or {}
    return sorted(
        str(name) for name, value in capabilities.items() if str(value).lower() == "supported"
    )


def capability_evidence_for(
    brand: dict[str, Any], prefix: str, entry: dict[str, Any]
) -> dict[str, str]:
    key = f"{prefix}:{hex_key(entry.get('vid'))}:{hex_key(entry.get('pid'))}"
    evidence = (brand.get("capabilityEvidence") or {}).get(key) or {}
    return evidence if isinstance(evidence, dict) else {}


def capability_evidence_audit(
    brand: dict[str, Any],
    devices: list[dict[str, Any]],
    transports: list[dict[str, Any]] | None = None,
) -> tuple[int, list[str]]:
    total = 0
    missing: list[str] = []
    for prefix, entries in (("device", devices), ("transport", transports or [])):
        for entry in entries:
            capabilities = supported_capabilities(entry)
            evidence = capability_evidence_for(brand, prefix, entry)
            for capability in capabilities:
                total += 1
                if not str(evidence.get(capability) or "").strip():
                    missing.append(f"{prefix}:{hex_key(entry.get('vid'))}:{hex_key(entry.get('pid'))}:{capability}")
    return total, missing


def protocol_is_implemented(protocols: dict[str, dict[str, Any]], name: Any) -> bool:
    if not name:
        return False
    spec = protocols.get(str(name))
    if spec is None:
        return False
    implementation = str(spec.get("implementation") or "data").lower()
    return implementation != "none"


def duplicate_keys(devices: list[dict[str, Any]]) -> list[str]:
    keys = [
        f"{hex_key(device.get('vid'))}:{hex_key(device.get('pid'))}"
        for device in devices
        if device.get("vid") and device.get("pid")
    ]
    return sorted(key for key, count in Counter(keys).items() if count > 1)


def collect_rapoo(brand: dict[str, Any]) -> dict[str, Any]:
    catalog = load_json(ROOT / brand["catalog"])
    protocols = load_protocols(brand.get("protocols"))
    devices = list(catalog.get("devices") or [])
    keys = {
        f"{hex_key(device.get('vid'))}:{hex_key(device.get('pid'))}"
        for device in devices
        if device.get("vid") and device.get("pid")
    }
    unsupported = [
        device for device in devices
        if not protocol_is_implemented(protocols, device.get("protocol"))
    ]
    unsupported_models = {
        str(device.get("model") or f"{device.get('vid')}:{device.get('pid')}")
        for device in unsupported
    }
    unsupported_by_protocol = Counter(str(device.get("protocol") or "(missing)") for device in unsupported)
    model_status = brand.get("modelStatus") or {}
    unaccounted_models = [
        model for model in sorted(unsupported_models)
        if not str((model_status.get(model) or {}).get("status") or "").strip()
    ]
    status_counts = Counter(
        str((model_status.get(model) or {}).get("status") or "unaccounted")
        for model in unsupported_models
    )
    evidence_total, missing_evidence = capability_evidence_audit(brand, devices)
    return {
        "id": brand["id"],
        "display": brand["display"],
        "auditStatus": brand["auditStatus"],
        "officialRecords": len(devices),
        "officialIdentities": len(keys),
        "runtimeEntries": len(devices),
        "runtimeIdentities": len(keys),
        "matched": len(keys),
        "unmapped": 0,
        "runtimeExtra": 0,
        "duplicateKeys": duplicate_keys(devices),
        "models": len({str(device.get("model") or "") for device in devices if device.get("model")}),
        "claimableEntries": len(devices) - len(unsupported),
        "unsupportedEntries": len(unsupported),
        "unsupportedModels": sorted(unsupported_models),
        "unsupportedByProtocol": dict(sorted(unsupported_by_protocol.items())),
        "statusCounts": dict(sorted(status_counts.items())),
        "unaccounted": unaccounted_models,
        "capabilityEvidence": evidence_total,
        "missingEvidence": missing_evidence,
        "completeness": brand.get("completeness", "unknown"),
        "supportedCapabilityEntries": sum(1 for device in devices if has_supported_capability(device)),
        "note": brand.get("note", ""),
    }


def collect_betop(brand: dict[str, Any]) -> dict[str, Any]:
    catalog = load_json(ROOT / brand["catalog"])
    devices = list(catalog.get("devices") or [])
    official = list(catalog.get("officialDevices") or [])
    runtime_ids = {
        f"{hex_key(device.get('vid'))}:{hex_key(device.get('pid'))}"
        for device in devices
        if device.get("vid") and device.get("pid")
    }
    official_ids: set[str] = set()
    for record in official:
        record_pid = record.get("pid")
        for identity in record.get("usbIdentities") or []:
            vid = hex_key(identity.get("vid"))
            pid = hex_key(identity.get("pid") or record_pid)
            if vid and pid:
                official_ids.add(f"{vid}:{pid}")
    missing = sorted(official_ids - runtime_ids)
    extra = sorted(runtime_ids - official_ids)
    identity_status = brand.get("identityStatus") or {}
    unaccounted = [
        key for key in missing
        if not str((identity_status.get(key) or {}).get("status") or "").strip()
    ]
    status_counts = Counter(
        str((identity_status.get(key) or {}).get("status") or "unaccounted")
        for key in missing
    )
    evidence_total, missing_evidence = capability_evidence_audit(brand, devices)
    return {
        "id": brand["id"],
        "display": brand["display"],
        "auditStatus": brand["auditStatus"],
        "officialRecords": len(official),
        "officialIdentities": len(official_ids),
        "runtimeEntries": len(devices),
        "runtimeIdentities": len(runtime_ids),
        "matched": len(official_ids & runtime_ids),
        "unmapped": len(missing),
        "runtimeExtra": len(extra),
        "missing": missing,
        "extra": extra,
        "statusCounts": dict(sorted(status_counts.items())),
        "unaccounted": unaccounted,
        "capabilityEvidence": evidence_total,
        "missingEvidence": missing_evidence,
        "completeness": brand.get("completeness", "unknown"),
        "duplicateKeys": duplicate_keys(devices),
        "supportedCapabilityEntries": sum(1 for device in devices if has_supported_capability(device)),
        "note": brand.get("note", ""),
    }


def collect_catalog_without_official(brand: dict[str, Any]) -> dict[str, Any]:
    catalog = load_json(ROOT / brand["catalog"])
    devices = list(catalog.get("devices") or [])
    transports = list(catalog.get("transports") or [])
    evidence_total, missing_evidence = capability_evidence_audit(brand, devices, transports)
    official_sources = []
    for source_path in brand.get("officialSources") or []:
        source = load_json(ROOT / source_path)
        official_sources.append({"path": source_path, "records": len(source.get("records") or [])})
    return {
        "id": brand["id"],
        "display": brand["display"],
        "auditStatus": "blocked",
        "runtimeEntries": len(devices),
        "transports": len(transports),
        "supportedCapabilityEntries": sum(1 for device in devices if has_supported_capability(device)),
        "capabilityEvidence": evidence_total,
        "missingEvidence": missing_evidence,
        "completeness": brand.get("completeness", "unknown"),
        "officialSources": official_sources,
        "duplicateKeys": duplicate_keys(devices),
        "note": brand.get("note", ""),
    }


def collect_code_only(brand: dict[str, Any]) -> dict[str, Any]:
    return {
        "id": brand["id"],
        "display": brand["display"],
        "auditStatus": "blocked",
        "runtimeProtocols": len(brand.get("runtimeProtocols") or []),
        "note": brand.get("note", ""),
    }


def collect_atk(brand: dict[str, Any]) -> dict[str, Any]:
    catalog = load_json(ROOT / brand["catalog"])
    with (ROOT / brand["officialSource"]).open(encoding="utf-8", newline="") as source:
        rows = list(csv.DictReader(source))
    counts = Counter(row["vid_pid"] for row in rows)
    devices = catalog["devices"]
    # HUB 之外的社区样本单独核对，不能增加官方过滤器的命中数。
    community = catalog.get("community", [])
    external = Counter(row["vendor"] + ":" + row["pid"] for row in community)
    keys = Counter(catalog["vendor"] + ":" + row["pid"] for row in devices)
    ids, active = set(counts), set(keys)
    invalid = []
    for device in community:
        key = device["vendor"] + ":" + device["pid"]
        if (key in ids or key in active or external[key] != 1 or device["family"] != "Mouse"
                or not device.get("receiver") or not all(device.get(field)
                    for field in ("product", "collection", "evidence", "model", "group"))):
            invalid.append(key)
    for device in devices:
        key = catalog["vendor"] + ":" + device["pid"]
        matches = [row for row in rows if row["vid_pid"] == key]
        if (len(matches) != 1 or matches[0]["family"] != device["family"]
                or matches[0]["receiver"] != str(device["receiver"])
                or device["family"] not in catalog["rules"]):
            invalid.append(key)
    return {
        "id": brand["id"], "display": brand["display"], "auditStatus": brand["auditStatus"],
        "officialRecords": len(rows), "officialIdentities": len(ids),
        "runtimeEntries": len(devices), "runtimeIdentities": len(active),
        "matched": len(ids & active), "unmapped": len(ids - active),
        "runtimeExtra": len(active - ids), "missingEvidence": invalid,
        "unaccounted": [], "duplicateKeys": [key for key, n in keys.items() if n > 1],
        "statusCounts": dict(Counter(row["family"] for row in devices)),
        "community": sorted(external),
        "conflicts": sorted(key for key, n in counts.items() if n > 1), "note": brand["note"],
    }


def collect_aula(brand: dict[str, Any]) -> dict[str, Any]:
    snapshot = load_json(ROOT / brand["officialSource"])
    catalog = load_json(ROOT / brand["catalog"])
    definitions = snapshot["keyboards"]
    ids = {item["id"] for item in definitions}
    products = {(item["id"], item["product"].strip()) for item in definitions if item["link"] == "2.4G"}
    routes = catalog["routes"]
    counts = Counter(row["key"] for row in routes)
    missing = [r["key"] for r in routes if not r.get("evidence") or not r.get("interfaces")
               or (r["transport"] == "listen") != ("request" not in r)]
    keyboards = [r for r in routes if r["kind"] == "Keyboard"]
    unaccounted = [r["key"] for r in keyboards if (r["id"], r["product"]) not in products]
    for key, names in catalog["reserved"].items():
        if set(names) != {name for identity, name in products if identity == key and name != "2.4G Dongle"}:
            unaccounted.append(key)
    active = [r for r in keyboards if r["transport"] != "listen"]
    active_ids = {r["id"] for r in active}
    return {
        "id": brand["id"], "display": brand["display"], "auditStatus": brand["auditStatus"],
        "officialRecords": len(definitions), "officialIdentities": len(ids),
        "runtimeEntries": len(active), "runtimeIdentities": len(active_ids),
        "matched": len(ids & active_ids), "unmapped": len(ids - active_ids),
        "runtimeExtra": len(active_ids - ids), "missingEvidence": missing,
        "unaccounted": unaccounted, "duplicateKeys": [k for k, n in counts.items() if n > 1],
        "statusCounts": dict(Counter(r["transport"] for r in routes)),
        "downloadEntries": len(snapshot["downloads"]), "note": brand["note"],
    }


def collect_vgn(brand: dict[str, Any]) -> dict[str, Any]:
    # 两套快照中的同一 USB 身份只算一次，第三方历史账本不参与授权。
    catalog = load_json(ROOT / brand["routeCatalog"])
    routes = catalog["devices"]
    expected = {}
    records = 0
    mice = {}
    for source in ("web", "desktop"):
        snapshot = load_json(ROOT / f"docs/hardware/reference/vgn-{source}.json")["records"]
        records += len(snapshot)
        for n, row in enumerate(snapshot, 1):
            key = f"{row['vendorId']:04X}:{row['productId']:04X}"
            family = row["customDeviceType"]
            info = expected.setdefault(key, {"family": family, "web": [], "desktop": []})
            if family != info["family"]:
                raise ValueError(f"VGN family conflict: {key}")
            info[source].append(n)
            if source == "web" and family in {"vgn-kc2", "vgn-y2", "vgn-f1-pm"}:
                mice[key] = (family, row["productName"])
    legacy = load_json(ROOT / brand["mouseCatalog"])
    if len(legacy) != len(mice) or {m["id"]: (m["family"], m["model"]) for m in legacy} != mice:
        raise ValueError("VGN mouse catalog differs from the audited V HUB snapshot")
    active_mice = {m["id"] for m in legacy if m.get("query")}
    if active_mice != {r["id"] for r in routes if r.get("legacy") and r["id"] in mice}:
        raise ValueError("VGN legacy query mismatch")
    ids = Counter(r["id"] for r in routes)
    counts = Counter()
    families = {}
    failures = []
    for row in routes:
        key = row["id"]
        if any(row[k] != v for k, v in expected.get(key, {}).items()):
            failures.append(key)
        modes = [m for m in ("legacy", "query", "listen") if row.get(m)]
        if len(modes) > 1:
            failures.append(key)
        mode = row.get("query") or row.get("listen")
        rule = catalog["rules"].get(mode, {})
        if mode and not (rule.get("header") and row["path"] and row["page"] and row["usage"]):
            failures.append(key)
        if row.get("query") and not (row.get("evidence") and row.get("batteryRead") == "supported"
                                      and rule.get("request")):
            failures.append(key)
        status = "active" if row.get("query") or row.get("legacy") else "passive" if mode else "reference"
        counts[status] += 1
        families.setdefault(row["family"], set()).add(status)
    by_family = Counter("active" if "active" in s else "passive" if "passive" in s else "reference"
                        for s in families.values())
    return {
        "id": brand["id"], "display": brand["display"], "auditStatus": brand["auditStatus"],
        "officialRecords": records, "officialIdentities": len(expected),
        "runtimeEntries": counts["active"], "runtimeIdentities": counts["active"],
        "matched": counts["active"], "unmapped": len(expected) - counts["active"],
        "unaccounted": sorted(set(expected) - set(ids)), "runtimeExtra": len(set(ids) - set(expected)),
        "duplicateKeys": sorted(k for k, n in ids.items() if n > 1), "missingEvidence": sorted(set(failures)),
        "statusCounts": dict(counts), "protocolTotal": len(families),
        "protocolStatusCounts": dict(by_family), "note": brand["note"],
    }


def collect_official_ledger(brand: dict[str, Any]) -> dict[str, Any]:
    ledger = load_json(ROOT / brand["officialLedger"])
    base_records = list(ledger.get("records") or [])
    exceptions = list(ledger.get("runtimeExceptions") or [])
    records = base_records + exceptions
    official_identities = {
        f"{hex_key(identity.get('vid'))}:{hex_key(identity.get('pid'))}"
        for record in base_records
        for identity in (record.get("identities") or [])
        if identity.get("vid") and identity.get("pid")
    }
    identities = {
        f"{hex_key(identity.get('vid'))}:{hex_key(identity.get('pid'))}"
        for record in records
        for identity in (record.get("identities") or [])
        if identity.get("vid") and identity.get("pid")
    }
    status_counts = Counter(str(record.get("coverage") or "unaccounted") for record in base_records)
    exception_counts = Counter(str(record.get("coverage") or "unaccounted") for record in exceptions)
    catalog = load_json(ROOT / brand["catalog"]) if brand.get("catalog") else {}
    runtime_devices = list(catalog.get("devices") or [])
    runtime_transports = list(catalog.get("transports") or [])
    runtime_keys = {
        f"{hex_key(entry.get('vid'))}:{hex_key(entry.get('pid'))}"
        for entry in runtime_devices + runtime_transports
        if entry.get("vid") and entry.get("pid")
    }
    all_status_counts = Counter(str(record.get("coverage") or "unaccounted") for record in records)
    missing = sorted(official_identities - runtime_keys) if runtime_keys else []
    extra = sorted(runtime_keys - identities) if runtime_keys else []
    evidence_map = brand.get("capabilityEvidence") or {}
    evidence_total, missing_evidence = capability_evidence_audit(
        brand, runtime_devices, runtime_transports)
    active_missing = []
    if runtime_keys:
        for record in records:
            if str(record.get("coverage") or "") != "runtime-active":
                continue
            ref = str(record.get("runtimeRef") or "").strip()
            evidence = evidence_map.get(ref) or {}
            if not ref:
                active_missing.append(f"{record.get('officialKey') or record.get('model')}:runtimeRef")
            elif not evidence:
                active_missing.append(f"{record.get('officialKey') or record.get('model')}:evidence")
    missing_evidence.extend(active_missing)
    protocol_counts = {}
    protocol_total = 0
    if brand.get("protocolLedger"):
        protocol_ledger = load_json(ROOT / brand["protocolLedger"])
        protocols = list(protocol_ledger.get("protocols") or [])
        protocol_total = len(protocols)
        protocol_counts = dict(sorted(Counter(str(item.get("status") or "unaccounted") for item in protocols).items()))
    unaccounted = [
        str(record.get("officialKey") or record.get("model") or "?")
        for record in records
        if not str(record.get("coverage") or "").strip()
    ]
    if runtime_keys:
        for record in records:
            ref = str(record.get("runtimeRef") or "").strip()
            if not ref:
                continue
            key = ref.split(":", 1)[-1]
            if key not in runtime_keys:
                unaccounted.append(f"{record.get('officialKey') or record.get('model')}:runtimeRef")
    return {
        "id": brand["id"],
        "display": brand["display"],
        "auditStatus": brand["auditStatus"],
        "officialRecords": len(base_records),
        "runtimeExceptions": len(exceptions),
        "officialIdentities": len(official_identities),
        "runtimeEntries": len(runtime_devices) + len(runtime_transports)
        if runtime_keys else all_status_counts.get("runtime-active", 0),
        "runtimeIdentities": len(runtime_keys)
        if runtime_keys else all_status_counts.get("runtime-active", 0),
        "matched": len(official_identities & runtime_keys)
        if runtime_keys else all_status_counts.get("runtime-active", 0),
        "unmapped": len(missing) if runtime_keys else 0,
        "runtimeExtra": len(extra),
        "missing": missing,
        "extra": extra,
        "statusCounts": dict(sorted(status_counts.items())),
        "runtimeExceptionCounts": dict(sorted(exception_counts.items())),
        "unaccounted": unaccounted,
        "capabilityEvidence": evidence_total,
        "protocolTotal": protocol_total,
        "protocolStatusCounts": protocol_counts,
        "missingEvidence": missing_evidence,
        "completeness": "official-issue-ledger",
        "duplicateKeys": (duplicate_keys(runtime_devices) + duplicate_keys(runtime_transports))
        if runtime_keys else [],
        "note": brand.get("note", ""),
    }


def collect_sessions(brand: dict[str, Any]) -> dict[str, Any]:
    data = load_json(ROOT / brand["catalog"])
    issues = []
    result = dict(id=brand["id"], display=brand["display"], note=brand["note"], auditStatus="ready")
    if brand["id"] == "Razer":
        protocols = load_json(ROOT / brand["protocols"])["protocols"]
        ledger = data["identityLedger"]
        devices = data["devices"]
        keys = [row["vid"] + ":" + row["pid"] for row in devices]
        reference = [row["vid"] + ":" + row["pid"] for row in ledger]
        expected = {key for key, row in zip(reference, ledger) if row["adaptationStatus"] == "supported"}
        issues.extend(sorted(expected.symmetric_difference(keys)))
        if len(set(reference)) != len(reference):
            issues.append("duplicate ledger identity")
        for row, key in zip(devices, keys):
            if row["protocol"] not in protocols or not row["activeOperations"] or key == "1532:0552":
                issues.append(key)
        result.update(referenceIdentities=len(reference),
                      statusCounts=dict(Counter(row["adaptationStatus"] for row in ledger)),
                      transactions=dict(Counter(row["protocol"] for row in devices)),
                      verification=dict(Counter(row["verificationStatus"] for row in ledger)))
    else:
        receivers = data["receivers"]
        direct = data["directDevices"]
        keys = [row["pid"] for row in receivers + direct]
        pids = {row["pid"] for row in receivers}
        for row in receivers:
            if (not row.get("family") or row.get("reportPreference") not in ("short", "long")
                    or not 1 <= row.get("maxSlots", 0) <= 6
                    or (row.get("allowLongRetry") and row["pid"] != "C52B")):
                issues.append(row["pid"])
        for row in direct:
            if row["receiverPid"] not in pids or not row.get("modelId"):
                issues.append(row["pid"])
        result.update(statusCounts={"receiver": len(receivers), "direct": len(direct)},
                      slots=dict(Counter(row["maxSlots"] for row in receivers)),
                      reports=dict(Counter(row["reportPreference"] for row in receivers)))
    result.update(runtimeEntries=len(keys), runtimeIdentities=len(set(keys)), unaccounted=issues,
                  duplicateKeys=[key for key, count in Counter(keys).items() if count > 1])
    return result


def summarize(brand: dict[str, Any]) -> dict[str, Any]:
    if brand["id"] in ("Razer", "Logitech"):
        return collect_sessions(brand)
    if brand.get("auditStatus") == "blocked" and not brand.get("catalog"):
        return collect_code_only(brand)
    if brand["id"] == "Atk":
        return collect_atk(brand)
    if brand["id"] == "Aula":
        return collect_aula(brand)
    if brand.get("routeCatalog"):
        return collect_vgn(brand)
    if brand.get("officialLedger"):
        return collect_official_ledger(brand)
    if brand.get("id") == "Rapoo":
        return collect_rapoo(brand)
    if brand.get("id") == "Betop":
        return collect_betop(brand)
    return collect_catalog_without_official(brand)


def status_of(result: dict[str, Any]) -> str:
    if result["auditStatus"] == "blocked":
        return "BLOCKED"
    if (
        result.get("unaccounted")
        or result.get("missingEvidence")
        or result.get("runtimeExtra")
        or result.get("duplicateKeys")
    ):
        return "WARN"
    if result.get("unsupportedEntries") or result.get("statusCounts"):
        return "PARTIAL"
    return "OK"


def print_human(results: list[dict[str, Any]]) -> None:
    for result in results:
        status = status_of(result)
        if status == "BLOCKED":
            details = result.get("note", "")
            if "runtimeEntries" in result:
                details += f" runtime={result['runtimeEntries']} transports={result.get('transports', 0)}"
            print(f"[{status}] {result['display']}: {details}")
            continue

        print(
            f"[{status}] {result['display']}: "
            f"official={result.get('officialRecords', '-')} "
            f"officialIds={result.get('officialIdentities', '-')} "
            f"runtime={result.get('runtimeEntries', '-')} "
            f"runtimeIds={result.get('runtimeIdentities', '-')} "
            f"matched={result.get('matched', '-')} "
            f"unmapped={result.get('unmapped', '-')} "
            f"extra={result.get('runtimeExtra', '-')}"
        )
        if result.get("unsupportedByProtocol"):
            print(f"  unsupported protocols: {result['unsupportedByProtocol']}")
        if result.get("statusCounts"):
            print(f"  status counts: {result['statusCounts']}")
        if result.get("unaccounted"):
            print(f"  unaccounted: {', '.join(result['unaccounted'])}")
        if result.get("missingEvidence"):
            print(f"  missing evidence: {', '.join(result['missingEvidence'])}")
        if result.get("missing"):
            print(f"  missing identities: {', '.join(result['missing'])}")
        if result.get("extra"):
            print(f"  runtime-only identities: {', '.join(result['extra'])}")
        if result.get("duplicateKeys"):
            print(f"  duplicate keys: {', '.join(result['duplicateKeys'])}")


def render_report(results: list[dict[str, Any]]) -> str:
    generated = date.today().isoformat()
    lines = [
        "# 厂商目录覆盖审计",
        "",
        f"> 生成：{generated}；来源：[check-vendor-coverage.py](../../../scripts/check-vendor-coverage.py)。",
        "> 覆盖是目录与证据的核对，不是设备验证状态；逐台状态仍看 `docs/hardware/support-matrix.md`。",
        "> `PARTIAL` = 未实现/候选已记账；`WARN` = 有未归属身份或缺证据；`BLOCKED` = 缺官方账本。",
        "",
        "## 汇总",
        "",
        "| 品牌 | 状态 | 官方记录 | 官方身份 | 运行条目 | 运行身份 | 已匹配 | 未匹配 | 说明 |",
        "|---|---|---:|---:|---:|---:|---:|---:|---|",
    ]
    for result in results:
        status = status_of(result)
        if status == "BLOCKED":
            lines.append(
                f"| {result['display']} | BLOCKED | — | — | {result.get('runtimeEntries', '—')} | — | — | — | "
                f"{result.get('note', '')} |"
            )
        else:
            lines.append(
                f"| {result['display']} | {status} | {result.get('officialRecords', '—')} | "
                f"{result.get('officialIdentities', '—')} | {result.get('runtimeEntries', '—')} | "
                f"{result.get('runtimeIdentities', '—')} | {result.get('matched', '—')} | "
                f"{result.get('unmapped', '—')} | {result.get('note', '')} |"
            )

    for result in results:
        lines.extend(["", f"## {result['display']}"])
        if result["auditStatus"] == "blocked":
            lines.append(f"- 状态：BLOCKED。{result.get('note', '')}")
            if "runtimeEntries" in result:
                lines.append(f"- 运行目录：{result['runtimeEntries']} 条 devices，{result.get('transports', 0)} 条 transports。")
            if "runtimeProtocols" in result:
                lines.append(f"- 运行协议：{result['runtimeProtocols']} 套。")
            if result.get("officialSources"):
                source_text = ", ".join(
                    f"{item['path']} ({item['records']})" for item in result["officialSources"]
                )
                lines.append(f"- 已导入官方源：{source_text}。")
            if result.get("capabilityEvidence"):
                lines.append(
                    f"- `supported` 能力：{result['capabilityEvidence']} 项；缺证据 {len(result.get('missingEvidence') or [])} 项。"
                )
            continue

        if result["id"] == "Rapoo":
            lines.extend(
                [
                    f"- 官方口径按目录计：{result['officialRecords']} 个 VID:PID / {result['models']} 台型号。",
                    f"- 可认领条目：{result['claimableEntries']}；未实现协议：{result['unsupportedEntries']} 条 / {len(result['unsupportedModels'])} 台型号。",
                    f"- 未实现协议分布：`{result['unsupportedByProtocol']}`。",
                    f"- 未实现型号状态：`{result['statusCounts']}`；未归属：{len(result['unaccounted'])}。",
                    f"- 只有 `telink-3228c` 的 VT2 ULTRA V2 可能需要主动查询；其余底座/无电量通道应按 `unsupported` 或 `transport` 记账。",
                    f"- `supported` 能力：{result['capabilityEvidence']} 项；缺证据 {len(result['missingEvidence'])} 项。",
                    f"- 目录完整性：`{result['completeness']}`；目录内账目不等于厂商目录无漏项。",
                ]
            )
        elif result["id"] == "Betop":
            lines.extend(
                [
                    f"- 官方账本：{result['officialRecords']} 条 PID / {result['officialIdentities']} 条身份。",
                    f"- 运行目录：{result['runtimeEntries']} 条 / {result['runtimeIdentities']} 条身份；已匹配 {result['matched']} 条。",
                    f"- 未匹配官方身份：{result['unmapped']} 条。",
                    f"- 未匹配状态：`{result['statusCounts']}`；未归属：{len(result['unaccounted'])}。",
                    f"- `supported` 能力：{result['capabilityEvidence']} 项；缺证据 {len(result['missingEvidence'])} 项。",
                ]
            )
            if result.get("missing"):
                lines.append(f"- 未匹配列表：{', '.join(f'`{item}`' for item in result['missing'])}。")
            if result.get("extra"):
                lines.append(f"- 运行目录额外身份：{', '.join(f'`{item}`' for item in result['extra'])}。")
        elif result["id"] == "Atk":
            lines.extend([
                f"- 运行目录按协议统计为 `{result['statusCounts']}`。",
                f"- 另有社区实测身份 `{'、'.join(result['community'])}`，单独校验，不计入 HUB 命中数。",
                f"- 官方过滤器重号为 `{result['conflicts']}`。未登记身份不发查询，详见 ATK 品牌文档 §11。",
            ])
        elif result["id"] == "Aula":
            lines.extend([
                f"- 官方下载页 {result['downloadEntries']} 条是软件条目，不能按设备计数。",
                f"- 本轮新增键鼠规则分布为 `{result['statusCounts']}`，不含原有路径、SC360 别名和 G9 监听。",
                "- 共享接收器按产品串和集合分流。未匹配身份含有线键盘和只登记型号。",
            ])
        elif result["id"] == "Vgn":
            lines.extend(
                [
                    f"- V HUB 网页和桌面端共 {result['officialRecords']} 条，去重后 {result['officialIdentities']} 组 VID:PID。",
                    f"- 按身份统计：`{result['statusCounts']}`。仅主动查询计入上表运行身份，未匹配数含被动和仅登记。",
                    f"- 按每族可用的最高读取方式统计：{result['protocolTotal']} 类，`{result['protocolStatusCounts']}`。",
                    "- 共享接收器仍需产品串、集合等条件。仅接收不保证有帧，详见 VGN 品牌文档。",
                ]
            )
        elif result["id"] == "Razer":
            lines.extend([f"- 参考身份 {result['referenceIdentities']}，分类为 `{result['statusCounts']}`。",
                          f"- 账本验证状态为 `{result['verification']}`，独立于运行许可。",
                          f"- 运行事务分布为 `{result['transactions']}`。"])
        elif result["id"] == "Logitech":
            lines.extend([f"- 接口角色为 `{result['statusCounts']}`。",
                          f"- 最大槽位和报告偏好分布分别为 `{result['slots']}` 和 `{result['reports']}`。"])
        elif result["id"] == "Mchose":
            lines.extend(
                [
                    f"- 官方合并账本：{result['officialRecords']} 条 / {result['officialIdentities']} 个唯一 VID:PID。",
                    f"- 覆盖状态：`{result['statusCounts']}`；未归属：{len(result.get('unaccounted') or [])}。",
                    f"- 运行目录例外：{result.get('runtimeExceptions', 0)} 条，状态 `{result.get('runtimeExceptionCounts', {})}`。",
                    "- K7 Ultra：已按官方实现证据标 `supported`（`device:0x3837:0x1001`），处于 `runtime-active`；`0x5253:1020` 与 A7 V2 Pro+/Ultra+ 共用，需产品串确认；真机复测待做。",
                    f"- `supported` 能力：{result.get('capabilityEvidence', 0)} 项；缺证据 {len(result.get('missingEvidence') or [])} 项。",
                ]
            )
        if result.get("unaccounted"):
            lines.append(f"- 未归属：{', '.join(f'`{item}`' for item in result['unaccounted'])}。")
        if result.get("missingEvidence"):
            lines.append(f"- 缺证据：{', '.join(f'`{item}`' for item in result['missingEvidence'])}。")
        if result.get("duplicateKeys"):
            lines.append(f"- 重复运行键：{', '.join(f'`{item}`' for item in result['duplicateKeys'])}。")

    lines.extend(
        [
            "",
            "## 使用方式",
            "",
            "```powershell",
            "python scripts/check-vendor-coverage.py --all",
            "python scripts/check-vendor-coverage.py --brand Betop --strict",
            "```",
            "",
            "默认模式只报告；`--strict` 对未归属身份、缺证据、重复键和 BLOCKED 品牌返回非零；已记账 candidate 不算硬错误。",
        ]
    )
    return "\n".join(lines) + "\n"


def main() -> int:
    parser = argparse.ArgumentParser(description="只读审计厂商目录覆盖率")
    parser.add_argument("--brand", help="品牌 id，例如 Rapoo、Betop、Mchose、Vgn")
    parser.add_argument("--all", action="store_true", help="审计清单中的全部品牌")
    parser.add_argument("--strict", action="store_true", help="缺口或 BLOCKED 时返回 1")
    parser.add_argument("--json", action="store_true", help="输出 JSON")
    parser.add_argument(
        "--write-report",
        nargs="?",
        const=str(DEFAULT_REPORT),
        help="写 Markdown 报告；不传路径时写 docs/hardware/reference/coverage-audit.md",
    )
    args = parser.parse_args()

    manifest = load_json(MANIFEST)
    brands = list(manifest.get("brands") or [])
    if args.brand:
        wanted = args.brand.lower()
        brands = [brand for brand in brands if str(brand.get("id", "")).lower() == wanted]
        if not brands:
            print(f"未知品牌: {args.brand}", file=sys.stderr)
            return 1
    elif not args.all:
        print("需要 --brand 或 --all", file=sys.stderr)
        return 1

    results = [summarize(brand) for brand in brands]
    if args.json:
        print(json.dumps(results, ensure_ascii=False, indent=2))
    else:
        print_human(results)

    if args.write_report:
        report_path = Path(args.write_report)
        if not report_path.is_absolute():
            report_path = ROOT / report_path
        report_path.parent.mkdir(parents=True, exist_ok=True)
        report_path.write_text(render_report(results), encoding="utf-8")
        print(f"报告已写入: {report_path.relative_to(ROOT)}")

    if not args.strict:
        return 0
    failed = any(
        result["auditStatus"] == "blocked"
        or result.get("unaccounted")
        or result.get("missingEvidence")
        or result.get("runtimeExtra")
        or result.get("duplicateKeys")
        for result in results
    )
    return 1 if failed else 0


if __name__ == "__main__":
    raise SystemExit(main())
