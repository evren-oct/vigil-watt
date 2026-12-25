"""Compare local ATK HUB 3.2.38 assets with the runtime catalog, without executing JS."""
import argparse
import csv
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = {
    "filter-D1n9PaaP.js": ("Mouse", "b48764d97e8abd976c29b9ae93455d66668e94e1756a66c680454cb005a98caa"),
    "filter-CbCTsNWP.js": ("Register", "ba1cd8bfee6216302b30009ac07d401b6da29df5ad74cb83397fb0d6db3e1798"),
    "useDevice-BxUJL1w1.js": ("Via", "a33544a35550a7c99255e9c80252acabf1bb2b6763e09e24b1e79f05fa85a6fe"),
}
FILTER = re.compile(r'vendorId:14139,productId:(\d+),usagePage:(\d+),usage:(\d+)(,receiver:!0)?,custom:\{name:"([^"]+)"')


def read_assets(directory):
    rows = set()
    for filename, (family, digest) in ASSETS.items():
        raw = (directory / filename).read_bytes()
        if hashlib.sha256(raw).hexdigest() != digest:
            raise ValueError(f"Unexpected HUB version or content in {filename}")
        source = raw.decode()
        if family == "Via":
            if not re.search(r'vendorId:14139,productId:4434,usagePage:65376,usage:97,custom:\{[^}]*title:"ATK A98 Pro"', source):
                raise ValueError("Missing A98 Pro filter")
            rows.add(("1152", family, "FF60", 97, False, "ATK A98 Pro"))
            continue
        matches = list(FILTER.finditer(source))
        if len(matches) != len(re.findall(r"vendorId:14139,productId:[0-9]+,usagePage:", source)):
            raise ValueError(f"Unclassified filter in {filename}")
        for match in matches:
            pid, page, usage, receiver, name = match.groups()
            # Some filters put the receiver flag after the custom object.
            receiver = receiver or re.match(r'[^{}]*\},receiver:!0\}', source[match.end():match.end()+200])
            rows.add((f"{int(pid):04X}", family, f"{int(page):04X}", int(usage), bool(receiver), name))
    return sorted(rows)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--csv", type=Path)
    args = parser.parse_args()
    rows = read_assets(args.directory)
    catalog = json.loads((ROOT / "src/VigilWatt.Core/Plugins/Atk/atk-catalog.json").read_text(encoding="utf-8"))
    if catalog["vendor"] != "373B":
        raise ValueError("Wrong vendor")
    devices = {row["pid"]: row for row in catalog["devices"]}
    if len(devices) != len(catalog["devices"]):
        raise ValueError("Duplicate runtime PID")
    for pid, device in devices.items():
        matched = [row for row in rows if row[0] == pid]
        if len(matched) != 1:
            raise ValueError(f"Missing or ambiguous identity {pid}")
        _, family, page, usage, receiver, _ = matched[0]
        rule = catalog["rules"][family]
        # Legacy HUB filters select the configuration collection. Battery reads use FF02.
        expected = (65282, 2, 17, 8) if family == "Mouse" else (
            int(page, 16), usage, 64 if family == "Register" else 33, 8 if family == "Register" else 0)
        if (family, receiver) != (device["family"], device["receiver"]) or expected != tuple(
                rule[key] for key in ("page", "usage", "size", "report")):
            raise ValueError(f"Unexpected interface or role {pid}")
        if family == "Register":
            route = ("mi_02&col04", "087D720200010701") if receiver else ("mi_02&col02", "087D720000000701")
            if (device["collection"], device["request"]) != route:
                raise ValueError(f"Wrong register route {pid}")
    if args.csv:
        with args.csv.open("w", encoding="utf-8", newline="") as file:
            writer = csv.writer(file, lineterminator="\n")
            writer.writerow(["vid_pid", "family", "hub_page", "usage", "receiver", "hub_label"])
            for pid, *fields in rows:
                writer.writerow(["373B:" + pid, *fields])
    print(f"{len(rows)} HUB filters, {len(set(row[0] for row in rows))} PIDs, {len(devices)} runtime identities")


if __name__ == "__main__":
    main()
