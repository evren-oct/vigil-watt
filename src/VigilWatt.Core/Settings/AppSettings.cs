using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using VigilWatt.Core.Media;
using VigilWatt.Core.Models;
using VigilWatt.Core.Utils;

namespace VigilWatt.Core.Settings;
/// <summary>
/// 功 能： 应用设置的加载、保存和默认值。
/// 2026/10/06 15:53:36 xliu
/// </summary>

public class AppSettings : IJsonOnDeserializing, IJsonOnDeserialized
{
    public bool SystemMonitorEnabled { get; set; }
    public bool NvidiaQuery { get; set; }
    public bool SensorsEnabled { get; set; }
    public bool RecordTraffic { get; set; }
    public string? PillGpuPath { get; set; }
    public string? TrafficAdapter { get; set; }
    public int[]? PillOrder { get; set; }
    public int MonitorItems { get; set; }
    [JsonIgnore]
    public int ActiveMetrics => PillEnabled == false ? 0 : AvailableMetrics;
    [JsonIgnore]
    private int AvailableMetrics => SystemMonitorEnabled ?
        MonitorItems & (31 | (RecordTraffic ? 32 : 0) | (SensorsEnabled ? 960 : 0)) : 0;

    [JsonIgnore]
    public bool ShowTaskbarPill => PillRequested && (TaskbarBatteryEnabled || ActiveMetrics != 0);
    [JsonIgnore]
    public bool PillRequested => PillEnabled ?? (TaskbarBatteryEnabled || AvailableMetrics != 0);
    public bool? PillEnabled { get; set; }
    public PillOptions PillStyle { get; set; } = new();
    public int PillLayout { get; set; }
    public int PillTextColor { get; set; }

    public static int VisibleMetricCount(int available, IReadOnlyList<int> widths)
    {
        int count = 0;
        foreach (int width in widths)
        {
            if (available < width) break;
            available -= width;
            count++;
        }
        return count;
    }

    public IEnumerable<int> OrderedMetrics() => (PillOrder ?? []).Concat(new[] { 1, 0, 2, 3, 4, 5, 6, 7, 8, 9 })
        .Where(i => i is >= 0 and < 10).Distinct();

    /// <summary>低于该电量弹提醒，0 关闭。</summary>
    public int LowBatteryThreshold { get; set; } = 20;
    public IslandOptions Island { get; set; } = new();

    // 旧版的 Langtu=true 只允许被动监听，不能作为 T87 的查询授权。
    public int LangtuPolicyVersion { get; set; } = 1;

    void IJsonOnDeserializing.OnDeserializing() => LangtuPolicyVersion = 0;

    void IJsonOnDeserialized.OnDeserialized()
    {
        PillEnabled ??= PillRequested;
        TaskbarBatterySelectionV2?.Validate();
        PillStyle = (PillStyle ?? new()).Normalize();
        Island = (Island ?? new()).Normalize();
        if (LangtuPolicyVersion == 1) return;
        if (PluginEnabled != null)
        {
            foreach (string key in PluginEnabled.Keys.Where(k =>
                k.Equals("Langtu", StringComparison.OrdinalIgnoreCase)).ToArray())
                PluginEnabled.Remove(key);
            PluginEnabled["Langtu"] = false;
        }
        LangtuPolicyVersion = 1;
    }

    public bool RemainingTimeEstimateEnabled { get; set; } = true;

    /// <summary>采样间隔（分钟）：无变化时也定时写一条历史。</summary>
    public int SampleIntervalMinutes { get; set; } = 5;

    /// <summary>历史保留天数，过期清理。</summary>
    public int HistoryRetentionDays { get; set; } = 90;

    /// <summary>开机自启。**默认关闭**，且这里只是保存时的快照——真正生效的是 HKCU Run 键（`AutostartService`），改这个字段不会开关自启。</summary>
    public bool Autostart { get; set; }

    public bool WidgetEnabled { get; set; }

    public double WidgetX { get; set; } = 60;

    public double WidgetY { get; set; } = 60;

    /// <summary>小组件一屏最多显示几个设备，超出靠滚轮滚动。合法范围见 <c>VigilWatt.App.Services.WidgetMaxDevicesOptions</c>（1~5，默认 3）；Core 不引用 App，故这里只留数字与默认值，收敛由设置页/小组件负责。</summary>
    public int WidgetMaxDevices { get; set; } = 3;

    /// <summary>小组件显示方式。取值见 <c>VigilWatt.App.Services.WidgetDisplayMode</c>：Topmost（浮在其它窗口上方）/ Normal（普通窗口）/ Desktop（压在其它窗口下方）；未知取值按 Normal。</summary>
    public string WidgetDisplayMode { get; set; } = "Normal";

    /// <summary>是否把电量贴片钉在任务栏上。默认关闭——它会占住任务栏一小块地方，用户明确要时才开。</summary>
    public bool TaskbarBatteryEnabled { get; set; }

    /// <summary>任务栏贴片显示内容。取值见 <c>VigilWatt.App.Services.TaskbarBatteryMode</c>：All（全部在线设备）/ Lowest（仅最低电量一台）；未知取值按 All。</summary>
    public string TaskbarBatteryMode { get; set; } = "All";

    /// <summary>任务栏贴片最多显示几台设备，超出显示 "+N"。合法范围见 <c>VigilWatt.App.Services.TaskbarBatteryOptions</c>（1~5，默认 3）。</summary>
    public int TaskbarBatteryMaxDevices { get; set; } = 3;

    /// <summary>
    /// 任务栏贴片只显示这些设备（按显示名匹配，大小写不敏感）。空 = 不过滤（显示全部在线设备）。
    /// 存名字而不是设备 Id：Id 由 USB 路径哈希而来，同一只设备插线/换口就变（详见 DeviceManager 的去重说明），
    /// 名字在两种连接方式下是稳定的。
    /// </summary>
    public List<string> TaskbarBatterySelectedDevices { get; set; } = new();
    public TaskbarSelection? TaskbarBatterySelectionV2 { get; set; }

    /// <summary>任务栏贴片相对"托盘左侧默认位"的水平偏移（物理像素，正数向右）。用户拖动后写入，重启沿用。</summary>
    public int TaskbarBatteryOffsetX { get; set; }

    /// <summary>记下 <see cref="TaskbarBatteryOffsetX"/> 时任务栏的 DPI（96=100%）。0 = 旧配置尚未绑定，首次读到任务栏 DPI 时只记数不改像素。</summary>
    public int TaskbarBatteryOffsetDpi { get; set; }

    /// <summary>任务栏贴片显示在哪块屏幕。空或 ":primary:" = 跟随主屏；否则为显示器稳定身份（monitorDevicePath，见 docs/dev/monitor-identity.md）。</summary>
    public string TaskbarBatteryScreen { get; set; } = "";

    /// <summary>上次选中屏幕的友好名（如 "DELL S2719DC"）。只用于那块屏没插时仍能显示它的名字，不参与匹配。</summary>
    public string TaskbarBatteryScreenLabel { get; set; } = "";

    /// <summary>贴片位置是否锁定。**默认 false**：与升级前行为一致；误拖由拖动阈值挡住，想彻底固定再自己打开。</summary>
    public bool TaskbarBatteryLockPosition { get; set; } = false;

    /// <summary>启动后是否只留在托盘（不显示主窗口）。**默认 false**：启动就显示主界面，
    /// 否则双击后看不到窗口，很容易被误判成"没启动起来"。</summary>
    public bool StartMinimized { get; set; } = false;

    /// <summary>窗口背景材质。取值见 <c>VigilWatt.App.Services.WindowBackdrop</c>：Auto（跟随系统能力）/ Mica（云母，仅 Win11，不满足自动降级）/ Acrylic（磨砂，Win10 1809+）/ Solid（纯色分层底）；未知取值按 Auto。</summary>
    public string WindowBackdrop { get; set; } = "Auto";

    /// <summary>2.4G 插件开关（品牌级）。会写帧的插件以此作为写入授权；纯被动插件（如 Inphic）只用它控制监控。
    /// 不再有独立的"写入许可"开关（CR-37）。会写帧的插件默认关闭（见各项注释）。</summary>
    public Dictionary<string, bool> PluginEnabled { get; set; } = new()
    {
        ["SteelSeries"] = false,
        ["Asus"] = false,      // Omni 配对身份与键盘电量需要查询，默认关闭
        ["Logitech"] = false,   // 罗技 HID++ 的发现与读数全靠写帧（自建闸门见 CR-01）
        ["Mchose"] = false,   // 迈从 dongle 协议未破解，探测写入可能干扰设备
        ["Rapoo"] = true,     // 雷柏走纯被动心跳读取，零写入，默认开启
        ["Betop"] = true,     // 北通手柄：发官方同款只读状态查询（cmd=0x5），默认开启
        ["Ajazz"] = false,
        ["Thunderobot"] = false,
        ["Inphic"] = false,   // 英菲克：ZHEN 只被动读 report 0x03（零写入），但 IN9 需要发刷新帧，共用这一行开关故按"会写帧"处理（inphic.md §2）
        ["Dareu"] = false,
        ["Incott"] = false,
        ["Darkrim"] = false,  // 寸渊影弑：发官方同款 GetBasicInfo(0x09) 才拿得到电量，会写帧（darkrim.md §1.6）
        ["GameSir"] = false,  // 盖世小鸡：要发心跳帧才能读到电量，属主动通信（gamesir.md §1.4）
        ["Hecate"] = false,   // HECATE/漫步者电竞：主动查询会向设备写帧，默认关闭需手动开启（hecate.md §3）
        ["HecateWireless"] = false, // HECATE Wireless Receiver 35BB:D3FB：17 字节 STATUS/POWER 查询，要写帧，默认关闭（hecate.md §2）
        ["AttackShark"] = false,
        ["Delux"] = false,    // 与英菲克同为 1D57:FA65，只读 0x000A；本机尚未扫到该接收器，默认关
        ["Aula"] = false,     // 狼蛛键盘电量查询需要发帧，默认关闭
        ["Keychron"] = false,
        ["Akg"] = false,      // AKG 接收器电量查询需要发帧，默认关闭
        ["DualSense"] = true, // 索尼手柄蓝牙 HID 只读，不发送报告（见 docs/hardware/devices/dualsense.md）
        ["Ganss"] = false,   // GANSS GS3104T-Pro / 狼蛛 F108 Pro（同硅方案）：发固定查询帧才能读电量（会写），默认关闭
        ["Cherry"] = false,   // CHERRY PIXIU75：64 字节块通道读块 0x1A，要写帧，默认关闭
        ["Pulsar"] = false,   // 派世 X2 V2：17 字节 STATUS/POWER 查询，要写帧，默认关闭
        ["Eweadn"] = false,   // 前行者 X87 键盘 / S9 鼠标：两套协议都要发查询帧，默认关闭（eweadn.md §1）
        ["Machenike"] = false,
        ["Razer"] = false,      // 雷蛇鼠标 Feature 与耳机 PA 电量查询需要发帧，默认关闭（razer.md）
        ["SonyInzone"] = false, // 索尼 INZONE H9 II：0xFF04 控制传输查询，要写帧，默认关闭（inzone-h9.md）
        ["Atk"] = false,        // ATK 8K 接收器（FF02 口 17B）：发 08 04…49 只读查询，要写帧，默认关闭（atk.md）
        ["HyperX"] = true,      // HyperX CF2（03F0:0AC1 FF90 口）：零写入，纯被动监听（hyperx-cf2.md）
        ["Lingbao"] = false,    // 凌豹：M5PRO Max 的 feature 查询与 K98 的会话帧都要写，默认关闭（lingbao.md §1 §2）
        ["Ausdom"] = false,
        ["Ksnake"] = false,
        ["Valkyrie"] = false,
        ["Vgn"] = false,        // VGN 蜻蜓：kc2 配置帧 / y2 电量查询都要写帧，默认关闭（vgn.md）
        ["Haute42Gaming"] = false, // Haute42 Adapter 4DS：只读 feature，零写入，默认关闭（haute42.md）
        ["Mojhon"] = false,     // 墨将烈风2 手柄：发 A5 帧读寄存器 0x04 取电量，要写帧，默认关闭（mojhon.md §6）
        ["Flydigi"] = false,  // 飞智 APEX5：发官方同款心跳（帧出自官方 service_log），会写，默认关闭（flydigi.md §2）
        ["Langtu"] = false,     // 品牌包含需要只读查询的 T87。
        ["Ilovbee"] = true,     // ilovbee b98：只听 2.4G 接收器主动推的 20 字节帧，零写入，默认开启（ilovbee.md §1）
    };

    /// <summary>是否把本机（笔记本）电池也纳入监控。默认关闭——它是"另一类设备"，不像外设那样需要盯着，用户明确要时才开（见设置页「监控本机电量」）。
    /// 注意：纯 bool，老 settings.json 缺该字段时反序列化直接用属性默认值 false，不需要像 <see cref="PluginEnabled"/> 那样手动补键。</summary>
    public bool MonitorSystemBattery { get; set; } = false;

    /// <summary>是否允许联网下载产品图。关闭后只使用本地用户图与已有缓存，不发任何图片请求。</summary>
    public bool DeviceImagesOnline { get; set; } = true;

    /// <summary>产品图来源偏好。取值见 <see cref="DeviceImageSourceModes"/>：Auto / Domestic / Overseas；未知值按 Auto。</summary>
    public string DeviceImageSourceMode { get; set; } = DeviceImageSourceModes.Auto;

    public Dictionary<string, DeviceCustomization> DeviceCustomizations { get; set; } = new();

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? ExtensionData { get; set; }

    /// <summary>用户"永久移除"的设备（黑名单）：Id → 名称与时间。命中则不认领、不探测、不进列表，只能手动解除。
    /// 与 <see cref="DismissedDevices"/> 是两回事：那个是临时的，设备一上线就失效。
    /// 用并发字典是因为删除发生在 UI 线程、查询发生在插件轮询线程，普通 Dictionary 边读边写会抛。</summary>
    public ConcurrentDictionary<string, BlockedDevice> BlockedDevices { get; set; } = new();

    /// <summary>删除过条目的设备：Id → 删除时刻（Unix ms）。插件每轮会重新上报仍在位的离线条目，
    /// 靠它挡住；设备重新上线时自动清除（用户删的是"离线条目"，设备回来了就该显示）。</summary>
    public ConcurrentDictionary<string, long> DismissedDevices { get; set; } = new();

    /// <summary>用户"忽略"的设备：Id → 名称与时间。只过滤显示与历史写入，插件照常轮询，
    /// 所以恢复后立刻有数据（与 <see cref="BlockedDevices"/> 的分工见 docs/project/code-flow.md §5.2）。
    /// 并发字典：忽略发生在 UI 线程、查询发生在插件轮询线程。</summary>
    public ConcurrentDictionary<string, IgnoredDevice> IgnoredDevices { get; set; } = new();

    /// <summary>日志级别。取值见 <see cref="VigilWatt.Core.Utils.LogLevelNames"/>（Off/Debug/Info/Warn/Error），默认 Info；未知取值按 Info。**重启生效**（启动时赋给 Log.MinLevel）。</summary>
    public string LogLevel { get; set; } = VigilWatt.Core.Utils.LogLevelNames.Default;

    /// <summary>按日日志的保留天数，超期文件在启动/跨天时清理；0 = 不清理。**重启生效**（启动时赋给 Log.RetentionDays）。</summary>
    public int LogRetentionDays { get; set; } = 14;

    /// <summary>默认 true：后台稳态扫描只匹配已登记的 HID 设备；启动首轮、插拔变化与手动刷新时才全量匹配。</summary>
    public bool OnlyMatchRegisteredDevices { get; set; } = true;

    /// <summary>已登记的 HID 设备（VID:PID → 记录）：设备首次入库时写入，供后台扫描过滤无效匹配。</summary>
    public ConcurrentDictionary<string, RegisteredHidDevice> RegisteredHidDevices { get; set; } = new();

    [JsonIgnore]
    private static readonly string SettingsPath = Path.Combine(AppPaths.RootDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>进程内缓存：Load 只读一次磁盘（旧版每次 Load 都读文件，插件每轮轮询都会命中）。</summary>
    private static readonly object CacheGate = new();

    /// <summary>Save 的串行闸：轮询线程与 UI 线程可能同时写同一份 .tmp。</summary>
    private static readonly object SaveGate = new();
    private static AppSettings? _cached;

    public static AppSettings Load()
    {
        lock (CacheGate)
        {
            if (_cached != null) return _cached;

            AppSettings? loaded = null;
            LastLoadSucceeded = true;
            try
            {
                if (File.Exists(SettingsPath))
                    loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), JsonOpts);
            }
            catch (Exception ex)
            {
                LastLoadSucceeded = false;
                Log.Warn($"settings.json 读取失败，用默认配置: {ex.Message}");
            }

            _cached = loaded ?? new AppSettings { PillEnabled = false };
            _cached.DeviceCustomizations ??= new Dictionary<string, DeviceCustomization>();
            _cached.BlockedDevices ??= new ConcurrentDictionary<string, BlockedDevice>();
            _cached.DismissedDevices ??= new ConcurrentDictionary<string, long>();
            _cached.IgnoredDevices ??= new ConcurrentDictionary<string, IgnoredDevice>();
            _cached.RegisteredHidDevices ??= new ConcurrentDictionary<string, RegisteredHidDevice>();
            _cached.DeviceImageSourceMode = DeviceImageSourceModes.Normalize(_cached.DeviceImageSourceMode);

            // 老 settings.json 缺新插件的开关键时补默认值：反序列化会用 JSON 里的字典**整体替换**默认字典，
            // 缺键的插件会被 DeviceManager/设置页的 TryGetValue 判成"关闭"，新增插件（如 Betop）装上去默认不工作、用户还以为是功能没实现。
            // 这里按默认表补齐缺失键（缺键才补，不覆盖用户已保存的值）。
            var defaults = new AppSettings();
            if (_cached.PluginEnabled == null)
                _cached.PluginEnabled = defaults.PluginEnabled;
            else
                foreach (var (name, on) in defaults.PluginEnabled)
                    _cached.PluginEnabled.TryAdd(name, on);

            // 反向清理：插件被删掉后遗留的键（如已删除的 Elan 插件）留在配置里只会误导人以为它还在。
            // 默认表就是"当前存在的插件"的唯一清单，不在这张表里的键一律丢弃；下次保存时从 settings.json 消失。
            // 对降级场景无害：老版本会按自己的默认表重新补键。
            if (_cached.PluginEnabled != null)
                foreach (var stale in _cached.PluginEnabled.Keys
                             .Where(k => !defaults.PluginEnabled.ContainsKey(k)).ToList())
                    _cached.PluginEnabled.Remove(stale);

            return _cached;
        }
    }

    /// <summary>
    /// 原子写：先写同目录临时文件并**刷盘**，再整体 rename 覆盖（CR-20）。
    /// 旧实现直接 <c>File.WriteAllText</c> 覆盖原文件，进程写一半崩溃/断电会留下截断的 JSON，
    /// 下次 <see cref="Load"/> 反序列化失败就**静默回落默认值**——用户全部设置丢失且无任何提示。
    /// 同卷 rename 在 NTFS 上是原子替换；返回是否真的落盘（删除设备要"先写名单再动状态"，写失败必须能回滚）。
    /// </summary>
    public bool Save()
    {
        // 删除设备会在轮询线程上"上线即解除标记"顺带 Save，与 UI 线程撞同一份 .tmp 会互相踩掉
        lock (SaveGate)
        {
            return SaveLocked(SettingsPath, this, out _);
        }
    }

    /// <summary>
    /// 功 能： 基于最新有效磁盘配置提交单台设备外观补丁。
    /// 2026/12/19 18:05:00 20211
    /// </summary>
    public bool TryUpdateDeviceCustomization(
        string deviceId, Func<DeviceCustomization, bool> update, out string error, string? rawName = null)
    {
        lock (SaveGate)
            return TryUpdateDeviceCustomizationLocked(SettingsPath, this, deviceId, update, out error, rawName);
    }

    public bool TrySaveTaskbarSelection(TaskbarSelection selection, List<string> legacy)
        => TrySaveTaskbarSelectionAt(SettingsPath, selection, legacy);

    internal bool TrySaveTaskbarSelectionAt(string path, TaskbarSelection selection, List<string> legacy)
    {
        lock (SaveGate)
        {
            LastSaveError = "";
            try
            {
                selection.Validate();
                var candidate = File.Exists(path) ? ReadSnapshot(path) : Clone(this);
                candidate.TaskbarBatterySelectionV2 = selection;
                candidate.TaskbarBatterySelectedDevices = legacy;
                WriteSnapshot(path, candidate);
                TaskbarBatterySelectionV2 = selection;
                TaskbarBatterySelectedDevices = legacy;
                return true;
            }
            catch (Exception ex)
            {
                LastSaveError = $"{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }
    }

    // 只在原子替换成功后发布相同补丁，避免后台保存捕获未确认的采集授权。
    public bool TryPatch(Action<AppSettings> patch) => TryPatchAt(SettingsPath, patch);

    internal bool TryPatchAt(string path, Action<AppSettings> patch)
    {
        lock (SaveGate)
        {
            LastSaveError = "";
            try
            {
                var snapshot = File.Exists(path) ? ReadSnapshot(path) : Clone(this);
                patch(snapshot);
                WriteSnapshot(path, snapshot);
                patch(this);
                return true;
            }
            catch (Exception ex)
            {
                LastSaveError = ex.Message;
                Log.Error("设置保存失败", ex);
                return false;
            }
        }
    }

    public bool TrySaveIsland(IslandOptions options) => TrySaveIslandAt(SettingsPath, options);

    internal bool TrySaveIslandAt(string path, IslandOptions options)
    {
        lock (SaveGate)
        {
            LastSaveError = "";
            try
            {
                var snapshot = File.Exists(path) ? ReadSnapshot(path) : Clone(this);
                snapshot.Island = options.Normalize() with { Extra = snapshot.Island.Extra };
                WriteSnapshot(path, snapshot);
                Island = snapshot.Island;
                return true;
            }
            catch (Exception ex)
            {
                LastSaveError = $"{ex.GetType().Name}: {ex.Message}";
                Log.Error("灵动岛设置保存失败", ex);
                return false;
            }
        }
    }

    internal static bool SaveAt(string path, AppSettings settings, out string error)
    {
        lock (SaveGate)
            return SaveLocked(path, settings, out error);
    }

    internal static bool TryUpdateDeviceCustomizationAt(
        string path, AppSettings live, string deviceId,
        Func<DeviceCustomization, bool> update, out string error)
    {
        lock (SaveGate)
            return TryUpdateDeviceCustomizationLocked(path, live, deviceId, update, out error);
    }

    private static bool SaveLocked(string path, AppSettings settings, out string error)
    {
        LastSaveError = "";
        error = "";
        try
        {
            ValidateExistingSnapshot(path);
            WriteSnapshot(path, settings);
            lock (CacheGate) _cached = settings;
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            LastSaveError = error;
            Log.Error("settings.json 保存失败", ex);
            return false;
        }
    }

    private static bool TryUpdateDeviceCustomizationLocked(
        string path, AppSettings live, string deviceId,
        Func<DeviceCustomization, bool> update, out string error, string? rawName = null)
    {
        LastSaveError = "";
        error = "";
        try
        {
            AppSettings candidate;
            if (File.Exists(path))
                candidate = ReadSnapshot(path);
            else
                candidate = Clone(live);
            candidate.DeviceCustomizations ??= new Dictionary<string, DeviceCustomization>();

            var target = candidate.DeviceCustomizations.TryGetValue(deviceId, out var existing) && existing != null
                ? existing
                : new DeviceCustomization();
            var oldAlias = target.Name;
            if (update(target))
                candidate.DeviceCustomizations[deviceId] = target;
            else
                candidate.DeviceCustomizations.Remove(deviceId);

            live.DeviceCustomizations ??= new Dictionary<string, DeviceCustomization>();
            var next = new Dictionary<string, DeviceCustomization>(
                live.DeviceCustomizations, StringComparer.Ordinal);
            if (candidate.DeviceCustomizations.TryGetValue(deviceId, out var committed))
                next[deviceId] = committed;
            else
                next.Remove(deviceId);

            if (rawName != null)
            {
                var before = string.IsNullOrWhiteSpace(oldAlias) ? rawName : oldAlias;
                var after = DeviceCustomizationResolver.DisplayName(deviceId, rawName, next);
                var previous = TaskbarSelection.Read(candidate);
                var migrated = previous.Rename(deviceId, before, after);
                if (migrated != previous) candidate.TaskbarBatterySelectionV2 = migrated;
            }
            WriteSnapshot(path, candidate);
            live.TaskbarBatterySelectionV2 = candidate.TaskbarBatterySelectionV2;
            live.DeviceCustomizations = next;
            lock (CacheGate) _cached = live;
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            LastSaveError = error;
            Log.Error("设备外观配置保存失败", ex);
            return false;
        }
    }

    private static AppSettings ReadSnapshot(string path)
    {
        var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOpts)
            ?? throw new InvalidDataException("settings.json 内容为空。");
        loaded.DeviceCustomizations ??= new Dictionary<string, DeviceCustomization>();
        return loaded;
    }

    private static AppSettings Clone(AppSettings source)
    {
        var json = JsonSerializer.Serialize(source, JsonOpts);
        return JsonSerializer.Deserialize<AppSettings>(json, JsonOpts)
            ?? throw new InvalidDataException("当前设置快照无法复制。");
    }

    private static void ValidateExistingSnapshot(string path)
    {
        if (File.Exists(path)) _ = ReadSnapshot(path);
    }

    private static void WriteSnapshot(string path, AppSettings settings)
    {
        var tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(settings, JsonOpts));
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); }
            catch { /* 清不掉临时文件不致命，保留原始错误。 */ }
        }
    }

    /// <summary>最近一次 <see cref="Save"/> 失败的原因（空串 = 没失败过）。
    /// 存在的理由：失败原因要能显示给用户——只写进日志时，日志本身写不进去就彻底失明了。</summary>
    public static string LastSaveError { get; private set; } = "";
    public static bool LastLoadSucceeded { get; private set; } = true;
}
