"""Offline V HUB snapshot audit. Never executes vendor JS or opens devices."""
import argparse
import hashlib
import json
import re
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REF = ROOT / "docs/hardware/reference"
WEB = "https://drive.vgnlab.com.cn/assets/index-BGKFYZCo.js"
SHA = "e785219932123b821c6f4b9a5e43b76d89e7057ee6c28d27cf0ccffe559cc4df"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def extract(raw):
    if digest(raw) != SHA:
        raise ValueError("Unexpected V HUB build. Review table boundaries before changing the pin.")
    js = raw.decode("utf8")
    match = re.search(r'deviceList:(\[\{vendorId:.*?\]),deviceHeadphonesList:(\[.*?\])\}\),getters:', js)
    if not match:
        raise ValueError("Missing V HUB tables")
    rows = []
    for table in match.groups():
        # Only literal object keys and boolean tokens outside quoted strings.
        def convert(m):
            token = m[0]
            if token.startswith('"'):
                return token
            if token.startswith('!'):
                return {"!0": "true", "!1": "false"}[token]
            return '"' + token[:-1] + '":'
        rows.extend(json.loads(re.sub(r'"(?:[^"\\]|\\.)*"|!\d|\w+:', convert, table)))
    if len(rows) != 174 or len({key(r) for r in rows}) != 161:
        raise ValueError("Incomplete extraction")
    return rows


DESKTOP = "https://cdn.vgnclub.com/vgn/driver/vhub/VGN_VHUB_4.0.11.zip"
DESKTOP_SHA = "4a703265d0be03b9bf7589b215ea6a5ed62de96627b4f5f699fc0d17c33f3749"


def desktop_rows(raw):
    if digest(raw) != DESKTOP_SHA:
        raise ValueError("Unexpected desktop renderer")
    js = raw.decode("utf8")
    rows = []
    for field in ("deviceList", "deviceEarphoneList"):
        start = js.index(field + ": [") + len(field) + 2
        end = js.index("\n    ]", start) + 6
        table = re.sub(r"//[^\n]*", "", js[start:end])
        table = re.sub(r'(\w+): ', r'"\1": ', table)
        rows.extend(json.loads(re.sub(r",\s*([}\]])", r"\1", table)))
    if len(rows) != 170 or len({key(r) for r in rows}) != 157:
        raise ValueError("Incomplete desktop extraction")
    return rows


def key(row):
    return f"{row['vendorId']:04X}:{row['productId']:04X}"


def name(value):
    value = re.sub(r"^RX(?: |$)", "", value)
    value = re.sub(r"^VGN \S+ \(unnamed\)$", "", value)
    return " ".join(value.casefold().split())


def compare(old, rows):
    remaining = set(range(len(rows)))
    result = []
    for item in old:
        identity, = item["identities"]
        pair = f"{int(identity['vid'], 16):04X}:{int(identity['pid'], 16):04X}"
        candidates = [i for i in sorted(remaining) if key(rows[i]) == pair]
        exact = [i for i in candidates if name(rows[i].get("productName", "")) == name(item["model"])]
        if len(exact) == 1:
            index, status = exact[0], "matched"
        elif len(candidates) == 1 and sum(key(r) == pair for r in rows) == 1 and sum(
                x["identities"] == item["identities"] for x in old) == 1:
            index, status = candidates[0], "name-review"
        else:
            result.append((pair, "ambiguous" if candidates else "old-only", item, None))
            continue
        remaining.remove(index)
        row = rows[index]
        if item["officialProtocolFamily"] != row["customDeviceType"]:
            status += "+family"
        if item["reportId"] != row.get("reportId"):
            status += "+report"
        result.append((pair, status, item, index))
    for i in sorted(remaining):
        result.append((key(rows[i]), "source-unpaired", {}, i))
    return result


def render(rows, old, legacy, source, sha, label, check):
    prefix = "vgn-" + label
    diff = compare(old, rows)
    lines = ["vidPid\tstatus\toldKey\toldFamily\toldReportId\trow1Based\tsourceName\tsourceFamily\tsourceReportId"]
    for pair, status, item, index in diff:
        row = {} if index is None else rows[index]
        values = (pair, status, item.get("officialKey"), item.get("officialProtocolFamily"),
                  item.get("reportId"), None if index is None else index+1, row.get("productName"),
                  row.get("customDeviceType"), row.get("reportId"))
        lines.append("\t".join("-" if v is None or v == "" else str(v) for v in values))
    snapshot = {"source": source, "bundleSha256": sha, "legacySha256LF": digest(legacy),
                "scope": "reference-only", "records": rows}
    for filename, content in [(prefix + ".json", json.dumps(snapshot, ensure_ascii=False, indent=2)),
                              (prefix + "-diff.tsv", "\n".join(lines))]:
        path = REF / filename
        if check:
            if path.read_text(encoding="utf8") != content + "\n":
                raise SystemExit(f"Snapshot drift: {path}")
        else:
            path.write_text(content + "\n", encoding="utf8", newline="\n")
    print(label, Counter(entry[1] for entry in diff))


def cross_check(web, desktop, check):
    lines = ["vidPid\twebRows\tdesktopRows\twebFamilies\tdesktopFamilies\twebReports\tdesktopReports"]
    for pair in sorted({key(r) for r in web + desktop}):
        groups = [[(i, r) for i, r in enumerate(table, 1) if key(r) == pair]
                  for table in (web, desktop)]
        cells = [pair] + [",".join(str(i) for i, _ in group) or "-" for group in groups]
        for field in ("customDeviceType", "reportId"):
            for group in groups:
                cells.append(",".join(sorted({str(r[field]) for _, r in group})) or "-")
        lines.append("\t".join(cells))
    output = "\n".join(lines) + "\n"
    path = REF / "vgn-cross.tsv"
    if check:
        if path.read_text(encoding="utf8") != output:
            raise SystemExit(f"Snapshot drift: {path}")
    else:
        path.write_text(output, encoding="utf8", newline="\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("bundle", type=Path)
    parser.add_argument("--check", action="store_true")
    parser.add_argument("desktop", type=Path)
    args = parser.parse_args()
    rows = extract(args.bundle.read_bytes())
    legacy = (REF / "vgn-official.json").read_bytes().replace(b"\r\n", b"\n")
    old = json.loads(legacy)["records"]
    desktop = desktop_rows(args.desktop.read_bytes())
    cross_check(rows, desktop, args.check)
    render(rows, old, legacy, WEB, SHA, "web", args.check)
    render(desktop, old, legacy, DESKTOP, DESKTOP_SHA, "desktop", args.check)


if __name__ == "__main__":
    main()
