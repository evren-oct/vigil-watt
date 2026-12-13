#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""迈从 K7 Ultra 官方 Feature 0x11/0x06 一次性只读验证。

只匹配 3837:1001/4150、5253:1021；5253:1020 与 A7 V2 Pro+/Ultra+ 共用，
必须产品串含 K7 Ultra 才列出。usagePage 必须是 0xFF01/0xFF0B、Feature 长度至少 21。
发送一条官方 mouseDeviceReadOrder（11 06 00×19 取反），
随后只读 Feature 回包；不扫描命令、不重试写帧。

用法:
  python scripts/probe-mchose-k7-ultra.py            # 只列出候选接口
  python scripts/probe-mchose-k7-ultra.py --yes      # 确认后发一条只读查询
  python scripts/probe-mchose-k7-ultra.py --yes --path "<HID path>"
"""

from __future__ import annotations

import argparse
import sys
import time

import hid

IDENTITIES = {(0x3837, 0x1001), (0x3837, 0x4150), (0x5253, 0x1020), (0x5253, 0x1021)}
SHARED_IDENTITIES = {(0x5253, 0x1020)}
PAGES = {0xFF01, 0xFF0B}
REPORT_ID = 0x11
QUERY = bytes([REPORT_ID, 0xF9] + [0xFF] * 19)
RESPONSE_LENGTH = 21


def is_k7_product(name: str | bytes | None) -> bool:
    if isinstance(name, bytes):
        name = name.decode(errors="replace")
    return bool(name) and "k7 ultra" in name.lower()


def parse_response(frame: bytes) -> dict | None:
    if len(frame) >= 13 and frame[0] == REPORT_ID and frame[1] == 0xF9:
        start = 2
    elif len(frame) >= 12 and frame[0] == 0xF9:
        start = 1
    else:
        return None
    payload = bytes(value ^ 0xFF for value in frame[start:start + 11])
    vid = int.from_bytes(payload[0:2], "little")
    pid = int.from_bytes(payload[2:4], "little")
    firmware = int.from_bytes(payload[4:8], "little")
    flags = payload[8]
    battery = payload[9]
    charge = payload[10]
    if battery > 100:
        return None
    return {
        "vid": vid,
        "pid": pid,
        "firmware": firmware,
        "connected": pid != 0 and battery >= 1,
        "connect_mode": flags & 0x07,
        "connect_status": (flags >> 3) & 0x01,
        "battery": battery,
        "charge": charge,
        "charge_known": charge <= 2,
    }


def candidates() -> list[dict]:
    found = []
    for device in hid.enumerate():
        identity = (device["vendor_id"], device["product_id"])
        if identity not in IDENTITIES:
            continue
        if identity in SHARED_IDENTITIES and not is_k7_product(device.get("product_string")):
            continue
        if device.get("usage_page") not in PAGES:
            continue
        if (device.get("feature_report_length") or 0) < RESPONSE_LENGTH:
            continue
        found.append(device)
    return found


def describe(device: dict) -> str:
    return (
        f"pid=0x{device['product_id']:04X} page=0x{device['usage_page']:04X} "
        f"usage=0x{device['usage']:04X} in={device.get('input_report_length')} "
        f"out={device.get('output_report_length')} feat={device.get('feature_report_length')} "
        f"product={device.get('product_string')!r}"
    )


def path_text(device: dict) -> str:
    path = device.get("path")
    return path.decode(errors="replace") if isinstance(path, bytes) else str(path)


def main() -> int:
    parser = argparse.ArgumentParser(description="迈从 K7 Ultra 官方 Feature 只读验证")
    parser.add_argument("--yes", action="store_true", help="确认发送一条官方只读查询")
    parser.add_argument("--path", help="候选多于一个时指定 HID path")
    args = parser.parse_args()

    found = candidates()
    if not found:
        print("没有找到 K7 Ultra 的 Feature 候选接口（设备未接入或不在 0xFF01/0xFF0B）。")
        return 1

    print(f"=== K7 Ultra 候选接口 {len(found)} 条 ===")
    for device in found:
        print(f"  {path_text(device)}")
        print(f"    {describe(device)}")

    if args.path:
        target = next((d for d in found if path_text(d) == args.path), None)
        if target is None:
            print("--path 不在候选列表里。")
            return 2
    elif len(found) == 1:
        target = found[0]
    else:
        print("候选多于一个；请加 --path 指定要验证的接口。")
        return 2

    if not args.yes:
        print("\n未发送任何帧。确认设备已唤醒后加 --yes 重跑。")
        return 0

    print(f"\n=== 发送一条官方只读查询 11 06 00×19（取反）: {describe(target)} ===")
    handle = hid.device()
    try:
        handle.open_path(target["path"])
        written = handle.send_feature_report(QUERY)
        print(f"send_feature_report -> {written} 字节")
        if written < 0:
            print("发送失败；没有继续读取。")
            return 3
        deadline = time.time() + 0.6
        last_raw = b""
        last_disconnected = None
        while time.time() < deadline:
            time.sleep(0.1)
            try:
                last_raw = bytes(handle.get_feature_report(REPORT_ID, RESPONSE_LENGTH))
            except OSError as exc:
                print(f"get_feature_report 失败: {exc}")
                continue
            print(f"raw: {' '.join(f'{b:02X}' for b in last_raw)}")
            parsed = parse_response(last_raw)
            if parsed:
                if not parsed["connected"]:
                    # 命令回显也会解成未连接；窗口内继续等，和 C# QueryAsync 一致。
                    last_disconnected = parsed
                    continue
                print("=== 解析成功 ===")
                print(f"  VID:PID = {parsed['vid']:04X}:{parsed['pid']:04X}")
                print(f"  固件     = 0x{parsed['firmware']:08X}")
                print(f"  电量     = {parsed['battery']}%")
                charge = f"{parsed['charge']} (0=放电 / 1=充电中 / 2=充满)"
                if not parsed["charge_known"]:
                    charge += "；未知码，保留读数"
                print(f"  充电     = {charge}")
                print(f"  连接     = {parsed['connect_mode']} (0=有线 / 1=2.4G)")
                print(f"  连接状态 = {parsed['connect_status']}")
                return 0
        if last_disconnected:
            print("=== 未连接（窗口内没有有效读数） ===")
            print(f"  自报 VID:PID = {last_disconnected['vid']:04X}:{last_disconnected['pid']:04X}")
            print(f"  电量     = {last_disconnected['battery']}%")
            return 0
        print("0.6 秒内没有解析到有效回包；最后一条原始帧已打印。")
        return 3
    finally:
        try:
            handle.close()
        except Exception:
            pass


if __name__ == "__main__":
    sys.exit(main())
