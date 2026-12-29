# -*- coding: utf-8 -*-
"""
通用 HID 被动嗅探（零写入）——只开只读句柄阻塞读 input report，不发任何帧。
用法：python sniff-hid-passive.py <VID&PID 片段，如 VID_10F5&PID_2275> [秒数，默认 30]
自动枚举该设备的全部 HID 接口（含 caps 报告长度），打不开的（系统独占键盘/鼠标集合）跳过。
每接口一个守护线程；主线程计时结束即退出。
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
FILE_SHARE_READ = 0x1
FILE_SHARE_WRITE = 0x2
OPEN_EXISTING = 3


class GUID(ctypes.Structure):
    _fields_ = [('Data1', wintypes.DWORD), ('Data2', wintypes.WORD),
                ('Data3', wintypes.WORD), ('Data4', ctypes.c_ubyte * 8)]


class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
    _fields_ = [('cbSize', wintypes.DWORD), ('InterfaceClassGuid', GUID),
                ('Flags', wintypes.DWORD), ('Reserved', ctypes.POINTER(wintypes.ULONG))]


class HIDP_CAPS(ctypes.Structure):
    _fields_ = [('Usage', wintypes.USHORT), ('UsagePage', wintypes.USHORT),
                ('InputReportByteLength', wintypes.USHORT),
                ('OutputReportByteLength', wintypes.USHORT),
                ('FeatureReportByteLength', wintypes.USHORT),
                ('Reserved', wintypes.USHORT * 17),
                ('NumberLinkCollectionNodes', wintypes.USHORT),
                ('NumberInputButtonCaps', wintypes.USHORT),
                ('NumberInputValueCaps', wintypes.USHORT),
                ('NumberInputDataIndices', wintypes.USHORT),
                ('NumberOutputButtonCaps', wintypes.USHORT),
                ('NumberOutputValueCaps', wintypes.USHORT),
                ('NumberOutputDataIndices', wintypes.USHORT),
                ('NumberFeatureButtonCaps', wintypes.USHORT),
                ('NumberFeatureValueCaps', wintypes.USHORT),
                ('NumberFeatureDataIndices', wintypes.USHORT)]


setupapi.SetupDiGetClassDevsW.restype = ctypes.c_void_p
setupapi.SetupDiGetClassDevsW.argtypes = [ctypes.c_void_p, ctypes.c_wchar_p,
                                          ctypes.c_void_p, wintypes.DWORD]
setupapi.SetupDiEnumDeviceInterfaces.argtypes = [ctypes.c_void_p, ctypes.c_void_p,
                                                 ctypes.c_void_p, wintypes.DWORD,
                                                 ctypes.c_void_p]
setupapi.SetupDiDestroyDeviceInfoList.argtypes = [ctypes.c_void_p]
setupapi.SetupDiGetDeviceInterfaceDetailW.argtypes = [ctypes.c_void_p, ctypes.c_void_p,
                                                      ctypes.c_void_p, wintypes.DWORD,
                                                      ctypes.c_void_p, ctypes.c_void_p]
kernel32.CreateFileW.restype = ctypes.c_void_p
kernel32.CreateFileW.argtypes = [ctypes.c_wchar_p, wintypes.DWORD, wintypes.DWORD,
                                 ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD,
                                 ctypes.c_void_p]
kernel32.ReadFile.restype = wintypes.BOOL
kernel32.ReadFile.argtypes = [ctypes.c_void_p, ctypes.c_void_p, wintypes.DWORD,
                              ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p]
kernel32.CloseHandle.argtypes = [ctypes.c_void_p]
hid.HidD_GetPreparsedData.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_void_p)]
hid.HidP_GetCaps.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
hid.HidD_FreePreparsedData.argtypes = [ctypes.c_void_p]


def enum_paths(needle):
    guid = GUID(0x4D1E55B2, 0xF16F, 0x11CF,
                (ctypes.c_ubyte * 8)(0x88, 0xCB, 0x00, 0x11, 0x11, 0x00, 0x00, 0x30))
    hdev = setupapi.SetupDiGetClassDevsW(ctypes.byref(guid), None, None, 0x12)
    did = SP_DEVICE_INTERFACE_DATA()
    did.cbSize = ctypes.sizeof(SP_DEVICE_INTERFACE_DATA)
    out = []
    i = 0
    while setupapi.SetupDiEnumDeviceInterfaces(hdev, None, ctypes.byref(guid), i,
                                               ctypes.byref(did)):
        need = wintypes.DWORD(0)
        setupapi.SetupDiGetDeviceInterfaceDetailW(hdev, ctypes.byref(did), None, 0,
                                                  ctypes.byref(need), None)
        buf = ctypes.create_string_buffer(need.value)
        ctypes.cast(buf, ctypes.POINTER(wintypes.DWORD))[0] = 8
        if setupapi.SetupDiGetDeviceInterfaceDetailW(hdev, ctypes.byref(did), buf,
                                                     need.value, ctypes.byref(need), None):
            out.append(ctypes.wstring_at(ctypes.addressof(buf) + 4))
        i += 1
    setupapi.SetupDiDestroyDeviceInfoList(hdev)
    return [p for p in out if needle.upper() in p.upper()]


def caps_of(h):
    preparsed = ctypes.c_void_p()
    if not hid.HidD_GetPreparsedData(h, ctypes.byref(preparsed)):
        return None
    caps = HIDP_CAPS()
    ok = hid.HidP_GetCaps(preparsed, ctypes.byref(caps))
    hid.HidD_FreePreparsedData(preparsed)
    return caps if ok else None


def tag_of(path):
    up = path.upper()
    mi = 'MI?'
    idx = up.find('MI_')
    if idx >= 0:
        mi = up[idx:idx + 4]
    col = ''
    idx = up.find('COL')
    if idx >= 0:
        col = up[idx:idx + 5]
    return mi + ('&' + col if col else '')


def listener(h, tag, size):
    buf = ctypes.create_string_buffer(size)
    n = wintypes.DWORD(0)
    while True:
        n.value = 0
        ok = kernel32.ReadFile(h, buf, size, ctypes.byref(n), None)
        if not ok or n.value == 0:
            print(f"[{tag}] ReadFile 失败 err={ctypes.get_last_error()}", flush=True)
            return
        print(f"{time.strftime('%H:%M:%S')} [{tag}] {bytes(buf.raw[:n.value]).hex(' ')}",
              flush=True)


def main():
    if len(sys.argv) < 2:
        print(__doc__)
        return
    needle = sys.argv[1]
    seconds = int(sys.argv[2]) if len(sys.argv) > 2 else 30
    paths = enum_paths(needle)
    if not paths:
        print("没找到匹配的 HID 接口", flush=True)
        return
    for p in paths:
        h = kernel32.CreateFileW(p, GENERIC_READ,
                                 FILE_SHARE_READ | FILE_SHARE_WRITE, None,
                                 OPEN_EXISTING, 0, None)
        if not h or h == -1:
            print(f"[{tag_of(p)}] 打开失败（独占？跳过）: {p}", flush=True)
            continue
        caps = caps_of(h)
        size = caps.InputReportByteLength if caps else 64
        page = f"0x{caps.UsagePage:04X}/0x{caps.Usage:04X}" if caps else "?"
        print(f"[{tag_of(p)}] 监听 {size}B usage={page}: {p}", flush=True)
        threading.Thread(target=listener, args=(h, tag_of(p), size), daemon=True).start()
    print(f"被动嗅探 {seconds} 秒……", flush=True)
    time.sleep(seconds)
    print("结束", flush=True)


main()
