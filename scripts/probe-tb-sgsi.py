# -*- coding: utf-8 -*-
"""
乌龟海岸 RACE-over-HID 探针：发 SGSI 读状态（含电量 key 0x240），观察应答路径。
I/O 与开源项目 Neap（lykosapps/Neap）一致：HidD_SetOutputReport 写 + HidD_GetInputReport 读。
用法：python probe-tb-sgsi.py
"""
import ctypes
import sys
import threading
import time
from ctypes import wintypes

hid = ctypes.WinDLL('hid.dll')
setupapi = ctypes.WinDLL('setupapi.dll')
kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)

GENERIC_READ = 0x80000000
GENERIC_WRITE = 0x40000000
FILE_SHARE_READ = 0x1
FILE_SHARE_WRITE = 0x2
OPEN_EXISTING = 3


class GUID(ctypes.Structure):
    _fields_ = [('Data1', wintypes.DWORD), ('Data2', wintypes.WORD),
                ('Data3', wintypes.WORD), ('Data4', ctypes.c_ubyte * 8)]


class DID(ctypes.Structure):
    _fields_ = [('cbSize', wintypes.DWORD), ('Guid', GUID),
                ('Flags', wintypes.DWORD), ('Reserved', ctypes.POINTER(wintypes.ULONG))]


setupapi.SetupDiGetClassDevsW.restype = ctypes.c_void_p
setupapi.SetupDiGetClassDevsW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p, ctypes.c_void_p, wintypes.DWORD]
setupapi.SetupDiEnumDeviceInterfaces.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p]
setupapi.SetupDiGetDeviceInterfaceDetailW.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p, ctypes.c_void_p]
kernel32.CreateFileW.restype = ctypes.c_void_p
kernel32.CreateFileW.argtypes = [ctypes.c_wchar_p, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p]
kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
hid.HidD_SetOutputReport.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wintypes.ULONG]
hid.HidD_GetInputReport.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wintypes.ULONG]


def find_path():
    g = GUID(0x4D1E55B2, 0xF16F, 0x11CF, (ctypes.c_ubyte * 8)(0x88, 0xCB, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30))
    hd = setupapi.SetupDiGetClassDevsW(ctypes.byref(g), None, None, 0x12)
    d = DID(); d.cbSize = ctypes.sizeof(DID); i = 0
    while setupapi.SetupDiEnumDeviceInterfaces(hd, None, ctypes.byref(g), i, ctypes.byref(d)):
        n = wintypes.DWORD(0)
        setupapi.SetupDiGetDeviceInterfaceDetailW(hd, ctypes.byref(d), None, 0, ctypes.byref(n), None)
        buf = ctypes.create_string_buffer(n.value)
        ctypes.cast(buf, ctypes.POINTER(wintypes.DWORD))[0] = 8
        if setupapi.SetupDiGetDeviceInterfaceDetailW(hd, ctypes.byref(d), buf, n.value, ctypes.byref(n), None):
            p = ctypes.wstring_at(ctypes.addressof(buf) + 4)
            if 'VID_10F5' in p.upper() and 'COL02' in p.upper():
                return p
        i += 1
    return None


def build_sgsi(counter=1):
    f = bytearray(62)
    f[0] = 0x06                       # 输出 report ID
    f[1] = 0x18; f[2] = 0x00          # 总长 LE = 24
    f[3] = 0x05                       # RACE start
    f[4] = 0x5A                       # 命令
    f[5] = 0x14; f[6] = 0x00          # inner 长 LE = 20
    f[7] = 0x02; f[8] = 0x99          # RACE 命令号 0x9902 (LE)
    f[9] = 0x48
    f[10] = 0x01                      # 无参数动词
    f[11] = 0xFB                      # 消息计数器（大端）
    f[12] = (counter >> 8) & 0xFF
    f[13] = counter & 0xFF
    f[21] = 0x61; f[22] = 0x00        # 读 tag
    f[23:27] = b'SGSI'
    return bytes(f)


def show(tag, d):
    print(f"[{tag}] {d.hex(' ')}", flush=True)
    txt = d.decode('ascii', errors='replace')
    print(f"[{tag} 文本] {''.join(c if 32 <= ord(c) < 127 else '·' for c in txt)}", flush=True)


def get_input_report(h):
    buf = ctypes.create_string_buffer(62)
    buf[0] = 0x07
    t0 = time.time()
    ok = hid.HidD_GetInputReport(h, buf, 62)
    dt = (time.time() - t0) * 1000
    if ok:
        show(f'GetInputReport {dt:.0f}ms', bytes(buf.raw))
    else:
        print(f"[GetInputReport 失败 {dt:.0f}ms] err={ctypes.get_last_error()}", flush=True)


def main():
    path = find_path()
    if not path:
        print("没找到 10F5 厂商集合 col02", flush=True)
        return
    print(f"接口: {path}", flush=True)
    h = kernel32.CreateFileW(path, GENERIC_READ | GENERIC_WRITE,
                             FILE_SHARE_READ | FILE_SHARE_WRITE, None, OPEN_EXISTING, 0, None)
    if not h or h == -1:
        print(f"打开失败 err={ctypes.get_last_error()}", flush=True)
        return

    frame = build_sgsi(counter=1)
    print(f"发送 SGSI: {frame.hex(' ')}", flush=True)
    t0 = time.time()
    if not hid.HidD_SetOutputReport(h, frame, 62):
        print(f"SetOutputReport 失败 err={ctypes.get_last_error()}", flush=True)
        return
    print(f"SetOutputReport OK {(time.time()-t0)*1000:.0f}ms，等 100ms 后开始读……", flush=True)
    time.sleep(0.1)

    # 紧循环全量捕获：写后 1.5s 内无间隔连读（Swarm II 同款节奏 ~2.7k/s），
    # 只记录与上一条不同的报文——应答流一帧接一帧，这样才能收齐而不是只看到最后一帧。
    def worker():
        last = None
        seen = []
        deadline = time.time() + 1.5
        while time.time() < deadline:
            buf = ctypes.create_string_buffer(62)
            buf[0] = 0x07
            if not hid.HidD_GetInputReport(h, buf, 62):
                continue
            d = bytes(buf.raw)
            if d == last:
                continue
            last = d
            seen.append(d)
        print(f"—— 捕获 {len(seen)} 个不同报文 ——", flush=True)
        acc = bytearray()
        for d in seen:
            show('帧', d)
            valid = int.from_bytes(d[1:3], 'little')
            acc += d[3:] if valid else d[1:]
        s = acc.decode('ascii', errors='replace')
        a, b = s.find('{'), s.rfind('}')
        if a >= 0 and b > a:
            print(f"[累积JSON] {s[a:b + 1]}", flush=True)

    threading.Thread(target=worker, daemon=True).start()
    time.sleep(4)
    print("结束", flush=True)
    kernel32.CloseHandle(h)


main()
