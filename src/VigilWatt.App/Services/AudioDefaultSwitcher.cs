using System.Runtime.InteropServices;
using VigilWatt.Core.Utils;
using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 枚举音频输出端点、读写系统默认输出设备。
/// 2026/11/30 03:15:00 Leejangho
/// 本机 Win11 build 26300 实测：IPolicyConfig 的老 CLSID 全部 E_NOINTERFACE，
/// 只有 CPolicyConfigVistaClient + IPolicyConfigVista 可用；枚举改用 WinRT，避开 IMMDeviceEnumerator 的 QI 问题。
/// </summary>
public static class AudioDefaultSwitcher
{
    /// <summary>策略配置类。CPolicyConfigClient(870af99c…) 在新版 Windows 上已不暴露这些接口。</summary>
    private static readonly Guid ClsidPolicyConfig = new("294935CE-F637-4E7C-A41B-AB255460B862");

    private const string MMDevApiMarker = "#MMDEVAPI#";
    private const int RoleConsole = 0, RoleMultimedia = 1, RoleCommunication = 2;
    private const int SOk = 0;
    private const int ClsCtxAll = 23;

    /// <summary>一条音频输出端点。Id 是 `{0.0.0.00000000}.{guid}` 形式，可直接喂给 SetDefaultEndpoint。</summary>
    public sealed record AudioEndpoint(string Id, string Name);

    private static readonly object Gate = new();

    /// <summary>最后一次 SetDefault 的 HRESULT；成功为 0。仅用于日志排障。</summary>
    public static int LastHResult { get; private set; } = unchecked((int)0x80004005);

    /// <summary>列出当前激活的输出端点。</summary>
    public static List<AudioEndpoint> ListRenderEndpoints()
    {
        try
        {
            var all = DeviceInformation.FindAllAsync(MediaDevice.GetAudioRenderSelector())
                .AsTask().GetAwaiter().GetResult();
            return all.Select(d => new AudioEndpoint(ToMmDeviceId(d.Id), d.Name)).ToList();
        }
        catch (Exception ex)
        {
            Log.Warn($"枚举音频输出失败: {ex.Message}");
            return [];
        }
    }

    /// <summary>当前默认输出（Console 角色）。</summary>
    public static AudioEndpoint? GetDefault()
    {
        try
        {
            string id = ToMmDeviceId(MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default));
            if (string.IsNullOrEmpty(id)) return null;
            var name = ListRenderEndpoints().FirstOrDefault(e => e.Id == id)?.Name ?? "";
            return new AudioEndpoint(id, name);
        }
        catch (Exception ex)
        {
            Log.Warn($"读取默认音频输出失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>把某端点设为系统默认输出（Console + Multimedia + Communication 三个角色都设）。</summary>
    public static bool SetDefault(string endpointId)
    {
        int hr = SetDefaultCore(endpointId);
        LastHResult = hr;
        return hr == SOk;
    }

    /// <summary>COM 调用放独立 STA 线程：线程池是 MTA，策略配置对象在 MTA 下不可用。</summary>
    private static int SetDefaultCore(string endpointId)
    {
        int result = unchecked((int)0x80004005);
        var thread = new Thread(() =>
        {
            lock (Gate)
            {
                IntPtr raw = IntPtr.Zero;
                try
                {
                    var clsid = ClsidPolicyConfig;
                    var iid = typeof(IPolicyConfigVista).GUID;
                    int hr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxAll, ref iid, out raw);
                    if (hr != SOk)
                    {
                        result = hr;
                        return;
                    }

                    var config = (IPolicyConfigVista)Marshal.GetObjectForIUnknown(raw);
                    int console = config.SetDefaultEndpoint(endpointId, RoleConsole);
                    if (console != SOk)
                    {
                        result = console;
                        return;
                    }
                    // Console 已成即达成目的；另两个角色个别系统上不支持，不当作失败
                    try
                    {
                        config.SetDefaultEndpoint(endpointId, RoleMultimedia);
                        config.SetDefaultEndpoint(endpointId, RoleCommunication);
                    }
                    catch (Exception)
                    {
                        // 忽略
                    }
                    result = SOk;
                }
                catch (Exception ex)
                {
                    result = ex.HResult;
                }
                finally
                {
                    if (raw != IntPtr.Zero) Marshal.Release(raw);
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(10))) return unchecked((int)0x800705B4);   // WAIT_TIMEOUT
        return result;
    }

    /// <summary>
    /// `\\?\SWD#MMDEVAPI#{0.0.0.00000000}.{guid}#{…}` → `{0.0.0.00000000}.{guid}`。
    /// 已是短格式就原样返回。
    /// </summary>
    private static string ToMmDeviceId(string deviceId)
    {
        if (string.IsNullOrEmpty(deviceId)) return deviceId;
        int start = deviceId.IndexOf(MMDevApiMarker, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return deviceId;
        start += MMDevApiMarker.Length;
        int end = deviceId.IndexOf('#', start);
        return end < 0 ? deviceId[start..] : deviceId[start..end];
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, int clsCtx, ref Guid iid, out IntPtr ppv);

    /// <summary>
    /// IPolicyConfigVista：vtable 前 9 槽是各种 Get/Set，第 10 槽才是 SetDefaultEndpoint。
    /// 槽位顺序必须与系统实现完全一致，少写一个占位就会调到错误的函数上。
    /// </summary>
    [ComImport, Guid("568b9108-44bf-40b4-9006-86afe5b5a620"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfigVista
    {
        [PreserveSig] int GetMixFormat(string name, out IntPtr fmt);
        [PreserveSig] int GetDeviceFormat(string name, int bDefault, out IntPtr fmt);
        [PreserveSig] int SetDeviceFormat(string name, IntPtr endpoint, IntPtr mix);
        [PreserveSig] int GetProcessingPeriod(string name, int bDefault, out IntPtr defaultPeriod, out IntPtr minPeriod);
        [PreserveSig] int SetProcessingPeriod(string name, IntPtr period);
        [PreserveSig] int GetShareMode(string name, out IntPtr mode);
        [PreserveSig] int SetShareMode(string name, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string name, int bFxStore, IntPtr key, out IntPtr value);
        [PreserveSig] int SetPropertyValue(string name, int bFxStore, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint(string name, int role);
        [PreserveSig] int SetEndpointVisibility(string name, int visible);
    }
}
