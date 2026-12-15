#!/usr/bin/env python3
"""MCHOSE 身份账本门禁（只读）。

拒绝：
- 同一 VID:PID 同时登记为 device 与 transport，或映射到多个型号；
- candidate 型号的 device identity 进入 runtime；
- expected golden 与 runtime 身份同源；
- Plugins/Mchose/ 下按型号写死的 Model/ProductId 分支；
- keyboard-v3 flags 被填成 0x03，或 0x1017 被当成已确认运行时身份。
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
PLUGIN = ROOT / "src" / "VigilWatt.Core" / "Plugins" / "Mchose"
IDENTITIES = PLUGIN / "specs" / "mchose.identities.json"
PROTOCOLS = PLUGIN / "specs" / "mchose.protocols.json"
CATALOG = PLUGIN / "mchose-catalog.json"
GOLDEN = ROOT / "src" / "tests" / "VigilWatt.Core.Tests" / "MchoseIdentityGoldenData.json"


def strip_jsonc(text: str) -> str:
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
        if char == "/" and index + 1 < len(text) and text[index + 1] == "/":
            while index < len(text) and text[index] not in "\r\n":
                index += 1
            continue
        if char == "/" and index + 1 < len(text) and text[index + 1] == "*":
            index += 2
            while index + 1 < len(text) and not (text[index] == "*" and text[index + 1] == "/"):
                index += 1
            index += 2
            continue
        output.append(char)
        index += 1
    return strip_trailing_commas("".join(output))


def strip_trailing_commas(text: str) -> str:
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


def load_jsonc(path: Path) -> dict:
    return json.loads(strip_jsonc(path.read_text(encoding="utf-8")))


def hex_key(value: object) -> str:
    text = str(value or "").strip().lower()
    if text.startswith("0x"):
        text = text[2:]
    return f"0x{int(text, 16):04x}" if text else ""


def main() -> int:
    errors: list[str] = []
    data = load_jsonc(IDENTITIES)
    models = {item["id"]: item for item in data.get("models") or []}
    transports = {item["id"]: item for item in data.get("transports") or []}
    identities = data.get("identities") or []

    if data.get("schemaVersion") != 1:
        errors.append("schemaVersion 必须为 1")
    if len(models) != len(data.get("models") or []):
        errors.append("model id 重复")
    if len(transports) != len(data.get("transports") or []):
        errors.append("transport id 重复")

    device_keys: dict[tuple[str, str], list[dict]] = {}
    transport_keys: dict[tuple[str, str], list[dict]] = {}
    for identity in identities:
        key = (hex_key(identity.get("vid")), hex_key(identity.get("pid")))
        if not all(key):
            errors.append("identity 缺少 vid/pid")
            continue
        if not str(identity.get("source") or "").strip():
            errors.append(f"{key[0]}:{key[1]} identity 缺少 source")
        kind = identity.get("kind")
        if kind == "device":
            model_id = identity.get("modelId")
            if model_id not in models:
                errors.append(f"{key[0]}:{key[1]} device modelId 不存在: {model_id}")
            elif models[model_id].get("status") == "candidate" and identity.get("runtime", True):
                errors.append(f"{key[0]}:{key[1]} 是 candidate 型号却进入 runtime")
            device_keys.setdefault(key, []).append(identity)
        elif kind == "transport":
            if identity.get("transportId") not in transports:
                errors.append(f"{key[0]}:{key[1]} transportId 不存在")
            transport_keys.setdefault(key, []).append(identity)

    for key in sorted(set(device_keys) & set(transport_keys)):
        errors.append(f"{key[0]}:{key[1]} 同时登记为 device 与 transport")

    for key, entries in device_keys.items():
        model_ids = {str(entry.get("modelId") or "") for entry in entries}
        model_ids.discard("")
        if len(model_ids) > 1:
            errors.append(f"{key[0]}:{key[1]} 同时映射到多个型号: {', '.join(sorted(model_ids))}")

    for transport in transports.values():
        tid = transport.get("id")
        if not str(transport.get("source") or "").strip():
            errors.append(f"transport {tid} 缺少 source")
        if transport.get("status") not in {"active", "candidate"}:
            errors.append(f"transport {tid} status 非法")
        if transport.get("status") == "active" and not transport.get("protocols"):
            errors.append(f"transport {tid} active 但没有 protocols")
        shared = transport.get("sharedBy") or []
        if len(shared) > 1 and not transport.get("receiverOnly") and not transport.get("identityCommand"):
            errors.append(f"transport {tid} 共享但没有 identityCommand")

    shared_1015 = [
        item for item in transports.values()
        if hex_key(item.get("vid")) == "0x3837" and hex_key(item.get("pid")) == "0x1015"
    ]
    if not shared_1015:
        errors.append("缺少 0x1015 transport")
    else:
        item = shared_1015[0]
        if sorted(item.get("sharedBy") or []) != sorted(
            ["mchose:g87-v3", "mchose:g98-v3", "mchose:k87-v3"]
        ):
            errors.append("0x1015 sharedBy 必须正好是 G87/G98/K87 V3")
        if hex_key(item.get("identityCommand")) != "0x0900":
            errors.append("0x1015 identityCommand 必须是 0x0900")

    alias = [
        item for item in transports.values()
        if hex_key(item.get("vid")) == "0x3837" and hex_key(item.get("pid")) == "0x1017"
    ]
    if not alias:
        errors.append("缺少 0x1017 待确认条目")
    elif "待确认" not in str(alias[0].get("note") or "") or alias[0].get("status") != "candidate":
        errors.append("0x1017 只能是 candidate，并在 note 写“待确认”")

    catalog = json.loads(CATALOG.read_text(encoding="utf-8"))
    for entry in catalog.get("devices") or []:
        key = f"{hex_key(entry.get('vid'))}:{hex_key(entry.get('pid'))}"
        if key in {"0x41e4:0x2001", "0x3837:0x100c", "0x5253:0x1020", "0x3837:0x4245"}:
            errors.append(f"{key} 不能继续留在 devices[]")
        if "productContains" in entry:
            errors.append(f"{key} 仍在使用 productContains")

    protocols = load_jsonc(PROTOCOLS)
    keyboard_v3 = protocols.get("keyboardV3") or {}
    if keyboard_v3.get("flags") is not None:
        errors.append("keyboardV3.flags 必须保持 null，直到真机确认")

    golden_text = GOLDEN.read_text(encoding="utf-8")
    if re.search(r'"flags"\s*:\s*(3|"0x0?3")', golden_text, re.IGNORECASE):
        errors.append("golden data 不得写死 flags=0x03")
    golden = json.loads(golden_text)
    for case in golden.get("cases") or []:
        if not str(case.get("source") or "").strip():
            errors.append(f"golden {case.get('name')} 缺少 source")
            continue
        key = (hex_key(case.get("vid")), hex_key(case.get("pid")))
        runtime_source = None
        if case.get("reportedVid") and case.get("reportedPid"):
            for transport in transports.values():
                if (hex_key(transport.get("vid")), hex_key(transport.get("pid"))) == key:
                    runtime_source = transport.get("source")
                    break
        else:
            for identity in identities:
                if (hex_key(identity.get("vid")), hex_key(identity.get("pid"))) == key:
                    runtime_source = identity.get("source")
                    break
        if runtime_source and runtime_source == case.get("source"):
            errors.append(f"golden {case.get('name')} 与 runtime 同源: {runtime_source}")

    for path in PLUGIN.rglob("*.cs"):
        for number, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
            if re.search(r'\bModel\s*==\s*"', line) or re.search(r"\bProductId\s*==\s*0x", line):
                errors.append(f"{path.relative_to(ROOT).as_posix()}:{number} 出现按型号分支")

    if errors:
        print("MCHOSE identity check failed:")
        for error in errors:
            print(f"  - {error}")
        return 1

    print(
        f"MCHOSE identity check passed: {len(models)} models, "
        f"{len(identities)} identities, {len(transports)} transports"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
