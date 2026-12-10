using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using VigilWatt.Core.Utils;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 盯住用户指定的那台设备，它上线就把系统默认输出切到指定端点、离线就切到另一个指定端点。
/// 2026/11/30 03:45:00 Leejangho
/// 没配触发设备时退回按关键字匹配耳机类设备（老口径），保证旧配置不突然失效。
/// </summary>
public static class AudioAutoSwitch
{
    private static readonly object Gate = new();
    private static bool? _triggerOnline;
    private static string? _savedEndpointId;
    private static string? _savedEndpointName;
    private static int _busy;

    /// <summary>上次切换到的端点（用于日志与防重复）。</summary>
    private static string? _switchedEndpointId;

    /// <summary>
    /// 两个秒级节拍，都只催触发设备所属的那一个插件（RequestPollAsync(pluginName)），别的设备不被打扰：
    /// 在线期 1 秒一拍，两次失败即判离线 → 断开约 2 秒切走；离线期 2.5 秒一拍做在线探测 → 接上约 3 秒切过去。
    /// </summary>
    private static System.Threading.Timer? _inUseTimer;
    private static System.Threading.Timer? _probeTimer;
    private static string _pluginName = "";

    public static void OnDeviceUpdated(DeviceStatus device, AppSettings settings)
    {
        if (!settings.AutoSwitchAudio)
        {
            StopTimers();
            return;
        }
        if (!IsTrigger(device, settings)) return;

        string plugin = PluginNameOf(device.Id);
        lock (Gate)
            if (_pluginName.Length == 0 && plugin.Length > 0) _pluginName = plugin;

        bool online = device.IsOnline;
        bool? previous;
        lock (Gate)
        {
            previous = _triggerOnline;
            _triggerOnline = online;
            if (previous == online)
            {
                // 首次更新即离线：没有翻转，但要开始在线探测（否则接上要等 15 秒发现节拍）
                if (previous == false) StartProbeTimer();
                return;
            }
        }

        Log.Debug($"自动切换输出: 触发设备状态翻转 Online={online}（上一态={previous?.ToString() ?? "无"}）");
        if (online)
        {
            StopProbeTimer();
            StartInUseTimer();
            SwitchOnConnect(settings);
        }
        else
        {
            StopInUseTimer();
            SwitchOnDisconnect(settings);
            StartProbeTimer();
        }
    }

    /// <summary>配了触发设备就只认它；没配则退回"耳机类 + 名字含关键字"的老口径。</summary>
    private static bool IsTrigger(DeviceStatus device, AppSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.AutoSwitchTriggerDeviceId))
            return string.Equals(device.Id, settings.AutoSwitchTriggerDeviceId, StringComparison.OrdinalIgnoreCase);

        return device.Kind == DeviceKind.Headset
            && !string.IsNullOrWhiteSpace(settings.AutoSwitchAudioPattern)
            && device.DisplayName.Contains(settings.AutoSwitchAudioPattern, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>设备 Id 形如 <c>asusrog:0C3049…</c>，前半段就是插件名（RequestPollAsync 忽略大小写比较）。</summary>
    private static string PluginNameOf(string deviceId)
    {
        int at = deviceId.IndexOf(':');
        return at > 0 ? deviceId[..at] : "";
    }

    private static void SwitchOnConnect(AppSettings settings)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                for (int attempt = 1; attempt <= 6; attempt++)
                {
                    var current = AudioDefaultSwitcher.GetDefault();
                    var endpoints = AudioDefaultSwitcher.ListRenderEndpoints();
                    var target = ResolveTarget(endpoints, settings.AutoSwitchOnConnectEndpointId,
                        settings.AutoSwitchAudioPattern, fallbackToPattern: true);

                    if (target == null)
                    {
                        Log.Once(LogLevel.Info, "audio-switch-no-endpoint",
                            $"自动切换输出: 找不到目标输出设备（第 {attempt}/6 次等待）");
                        Thread.Sleep(1000);
                        continue;
                    }

                    if (current != null && current.Id == target.Id)
                    {
                        lock (Gate) _switchedEndpointId = target.Id;
                        Log.Once(LogLevel.Info, "audio-switch-already",
                            $"自动切换输出: 默认输出已是 {target.Name}");
                        return;
                    }

                    if (!AudioDefaultSwitcher.SetDefault(target.Id))
                    {
                        Log.Warn($"自动切换输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {target.Name}");
                        return;
                    }

                    lock (Gate)
                    {
                        if (current != null)
                        {
                            _savedEndpointId = current.Id;
                            _savedEndpointName = current.Name;
                        }
                        _switchedEndpointId = target.Id;
                    }
                    Log.Info($"自动切换输出: {current?.Name ?? "(未知)"} → {target.Name}");
                    return;
                }
                Log.Info("自动切换输出: 等了 6 秒仍没出现目标输出设备，放弃本轮");
            }
            catch (Exception ex)
            {
                Log.Warn($"自动切换输出异常: {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        });
    }

    /// <summary>按设置里选定的端点 Id 找目标；没选就按关键字找（老口径），可选是否允许这种回落。</summary>
    private static AudioDefaultSwitcher.AudioEndpoint? ResolveTarget(
        List<AudioDefaultSwitcher.AudioEndpoint> endpoints, string? configuredId,
        string? pattern, bool fallbackToPattern)
    {
        if (!string.IsNullOrWhiteSpace(configuredId))
        {
            var hit = endpoints.FirstOrDefault(e =>
                string.Equals(e.Id, configuredId, StringComparison.OrdinalIgnoreCase));
            if (hit != null) return hit;
            // 选定的设备当前不在（被拔了/被禁用）：不再瞎猜别的设备
            return null;
        }

        if (!fallbackToPattern || string.IsNullOrWhiteSpace(pattern)) return null;
        return endpoints.FirstOrDefault(e =>
            e.Name.Contains(pattern, StringComparison.OrdinalIgnoreCase));
    }

    private static void SwitchOnDisconnect(AppSettings settings)
    {
        string? endpointId, endpointName;
        lock (Gate)
        {
            endpointId = _savedEndpointId;
            endpointName = _savedEndpointName;
            _savedEndpointId = null;
            _savedEndpointName = null;
            _switchedEndpointId = null;
        }

        var endpoints = AudioDefaultSwitcher.ListRenderEndpoints();

        // 1) 用户显式指定的"断开时切到"
        var explicitTarget = ResolveTarget(endpoints, settings.AutoSwitchOffConnectEndpointId, null, false);
        if (explicitTarget != null)
        {
            if (AudioDefaultSwitcher.SetDefault(explicitTarget.Id))
                Log.Info($"自动切回输出: {explicitTarget.Name}");
            else
                Log.Warn($"自动切回输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {explicitTarget.Name}");
            return;
        }

        // 2) 老口径：切回切换前那台设备
        if (!settings.AutoSwitchBackAudio)
        {
            Log.Debug("自动切回输出: 未指定目标且已关闭\"切回原设备\"，不动作");
            return;
        }

        if (endpointId != null && endpoints.Any(e => e.Id == endpointId))
        {
            if (AudioDefaultSwitcher.SetDefault(endpointId))
                Log.Info($"自动切回输出: {endpointName}");
            else
                Log.Warn($"自动切回输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {endpointName}");
            return;
        }

        // 3) 没有可信的"原设备"：退到第一个不匹配关键字（即不是触发设备）的活跃端点
        var fallback = endpoints.FirstOrDefault(e =>
            string.IsNullOrWhiteSpace(settings.AutoSwitchAudioPattern)
            || !e.Name.Contains(settings.AutoSwitchAudioPattern, StringComparison.OrdinalIgnoreCase));
        if (fallback == null)
        {
            Log.Info("自动切回输出: 没有其它可用输出设备，保持现状");
            return;
        }
        if (AudioDefaultSwitcher.SetDefault(fallback.Id))
            Log.Info($"自动切回输出: 原设备未知，退到 {fallback.Name}");
        else
            Log.Warn($"自动切回输出失败 (hr=0x{AudioDefaultSwitcher.LastHResult:X8}): {fallback.Name}");
    }

    private static void StopTimers()
    {
        StopInUseTimer();
        StopProbeTimer();
    }

    private static void StartInUseTimer()
    {
        lock (Gate)
        {
            _inUseTimer ??= new System.Threading.Timer(_ => KickPoll(), null,
                TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }
    }

    private static void StopInUseTimer()
    {
        lock (Gate)
        {
            _inUseTimer?.Dispose();
            _inUseTimer = null;
        }
    }

    /// <summary>触发设备离线期间的在线探测节拍：催一轮单插件轮询，探测成功即认领上线。</summary>
    private static void StartProbeTimer()
    {
        lock (Gate)
        {
            _probeTimer ??= new System.Threading.Timer(_ => KickPoll(), null,
                TimeSpan.FromSeconds(2.5), TimeSpan.FromSeconds(2.5));
        }
    }

    private static void StopProbeTimer()
    {
        lock (Gate)
        {
            _probeTimer?.Dispose();
            _probeTimer = null;
        }
    }

    private static void KickPoll()
    {
        try
        {
            string plugin = _pluginName.Length > 0 ? _pluginName : "Asus";
            App.Services.Manager.RequestPollAsync(plugin);
        }
        catch (Exception ex)
        {
            Log.Debug($"自动切换看门狗轮询失败: {ex.Message}");
        }
    }
}
