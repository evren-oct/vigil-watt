# -*- coding: utf-8 -*-
"""
乌龟海岸 0xFF13 通道采样器：高频 HidD_GetInputReport 读"最新 input 报文"（设备/驱动的回显），
趁 Swarm II 运行时逐帧采样 host←device 流。只读，零写入。
用法：python sample-tb-lastreport.py [秒数，默认 40] [采样间隔ms，默认 8]
"""
import ctypes
import sys
import time
from ctypes import wintypes

hid = ctypes.WinDLL('hid.dll')
setupapi = ctypes.WinDLL('setupapi.dll')
kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)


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


def show(d):
    txt = d.decode('ascii', errors='replace')
    printable = ''.join(c if 32 <= ord(c) < 127 else '·' for c in txt)
    print(f"{time.strftime('%H:%M:%S')} {time.time()%1:.3f} {d.hex(' ')}", flush=True)
    print(f"    |{printable}|", flush=True)


def main():
    seconds = int(sys.argv[1]) if len(sys.argv) > 1 else 40
    gap = int(sys.argv[2]) / 1000 if len(sys.argv) > 2 else 0.008
    path = find_path()
    if not path:
        print("没找到接口", flush=True)
        return
    h = kernel32.CreateFileW(path, 0x80000000, 1 | 2, None, 3, 0, None)  # 只读 + 共享
    if not h or h == -1:
        print(f"打开失败 err={ctypes.get_last_error()}", flush=True)
        return
    print(f"采样 {seconds}s 间隔 {gap*1000:.0f}ms（只在内容变化时打印）……", flush=True)
    last = None
    uniq = 0
    deadline = time.time() + seconds
    while time.time() < deadline:
        buf = ctypes.create_string_buffer(62)
        buf[0] = 0x07
        if hid.HidD_GetInputReport(h, buf, 62):
            d = bytes(buf.raw)
            if d != last:
                last = d
                uniq += 1
                show(d)
        time.sleep(gap)
    print(f"结束，共 {uniq} 个不同报文", flush=True)
    kernel32.CloseHandle(h)


main()
