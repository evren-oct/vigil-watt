using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VigilWatt.Core.Hid;

/// <summary>
/// 功 能： 一个 HID 接口的静态元数据（枚举时收集，不开句柄）。
/// 2026/10/06 15:53:36 xliu
/// </summary>
public sealed class HidDeviceInfo
{
    public required string DevicePath { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public ushort Version { get; init; }
    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }
    public ushort InputReportLength { get; init; }
    public ushort OutputReportLength { get; init; }
    public ushort FeatureReportLength { get; init; }

    /// <summary>输出报文的 report ID（扫描时从 caps 读取）。null = 读不到；0 = 接口不使用 report ID。
    /// HID++ 长接口应是 0x11、短接口应是 0x10——以本字段为准，勿硬编码。</summary>
    public byte? OutputReportId { get; init; }

    public string Product { get; init; } = "";
    public string Manufacturer { get; init; } = "";

    /// <summary>
    /// 序列号。同一只设备的多个接口（无线接收器 / 插线）会报同一个 SN，
    /// 因此它是"这两条接口是不是同一台物理设备"的可靠依据（产品名会被不同批次复用，SN 不会）。
    /// 设备不提供时为空串（采集侧要转成 null，不能当"读失败"）。
    /// </summary>
    public string SerialNumber { get; init; } = "";

    public string VidPid => $"VID_{VendorId:X4}&PID_{ProductId:X4}";

    public override string ToString() =>
        $"{Product} [{VidPid}] usage=0x{UsagePage:X4}/0x{Usage:X4} in={InputReportLength} out={OutputReportLength} feat={FeatureReportLength}" +
        (OutputReportId.HasValue ? $" outId=0x{OutputReportId.Value:X2}" : "");

    /// <summary>打开设备。键盘/鼠标等受保护的 collection 会抛 UnauthorizedAccessException。</summary>
    public HidDeviceHandle Open()
        => OpenCore(NativeHid.GENERIC_READ | NativeHid.GENERIC_WRITE);

    /// <summary>只读打开：采集只用它，避免为了读一份报文去申请写权限（见 docs/project/capture.md）。</summary>
    public HidDeviceHandle OpenRead()
        => OpenCore(NativeHid.GENERIC_READ);

    /// <summary>
    /// 读写打开。**只有采集页在用户显式授权「允许发送」时用它**——常规采集一律 <see cref="OpenRead"/>，
    /// 从访问权限层面保证写不进去（见 docs/project/capture.md）。
    /// </summary>
    public HidDeviceHandle OpenReadWrite()
        => OpenCore(NativeHid.GENERIC_READ | NativeHid.GENERIC_WRITE);

    /// <summary>受保护鼠标集合只允许 Feature 查询，不申请输入读写权限。</summary>
    public HidDeviceHandle OpenFeature() => OpenCore(0);

    private HidDeviceHandle OpenCore(uint access)
    {
        var handle = NativeHid.CreateFileW(
            DevicePath,
            access,
            NativeHid.FILE_SHARE_READ | NativeHid.FILE_SHARE_WRITE,
            IntPtr.Zero,
            NativeHid.OPEN_EXISTING,
            access == 0 ? 0 : NativeHid.FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        int hr = handle.IsInvalid ? Marshal.GetHRForLastWin32Error() : 0;
        if (handle.IsInvalid)
        {
            throw hr switch
            {
                unchecked((int)0x80070005) => new UnauthorizedAccessException($"无权访问 {DevicePath}（系统保护 collection）"),
                _ => new Win32Exception(hr, $"打开 HID 设备失败: {DevicePath}"),
            };
        }

        if (access == 0) return new HidDeviceHandle(this, handle);
        try
        {
            var stream = new FileStream(handle,
                access == NativeHid.GENERIC_READ ? FileAccess.Read : FileAccess.ReadWrite, 0, isAsync: true);
            return new HidDeviceHandle(this, stream);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }
}

/// <summary>已打开的 HID 设备句柄，封装 feature/input/output 报文读写。</summary>
public sealed class HidDeviceHandle : IDisposable
{
    private readonly FileStream? _stream;
    private readonly SafeFileHandle _handle;

    public HidDeviceInfo Info { get; }

    internal HidDeviceHandle(HidDeviceInfo info, FileStream stream)
    {
        Info = info;
        _stream = stream;
        _handle = stream.SafeFileHandle;
    }

    internal HidDeviceHandle(HidDeviceInfo info, SafeFileHandle handle)
    {
        Info = info;
        _handle = handle;
    }

    /// <summary>读 feature report（HidD 同步调用，自带设备层超时）；buffer[0] 是 report ID。</summary>
    public byte[]? GetFeature(byte reportId, int? reportLength = null)
        => GetFeature(reportId, out _, reportLength);

    /// <summary>
    /// 同上，失败时给出 Win32 错误码。<paramref name="reportLength"/> 指定单条报文长度（默认接口最大长度）：
    /// 同一 collection 里常混着长短不同的 report，按最大长度读会拿到错位的数据。
    /// </summary>
    public byte[]? GetFeature(byte reportId, out int error, int? reportLength = null)
    {
        error = 0;
        ushort len = (ushort)(reportLength ?? Info.FeatureReportLength);
        if (len == 0) return null;
        if (len > Info.FeatureReportLength) throw new ArgumentOutOfRangeException(nameof(reportLength));

        var buffer = new byte[len];
        buffer[0] = reportId;
        if (!NativeHid.HidD_GetFeature(_handle, buffer, len))
        {
            error = Marshal.GetLastWin32Error();
            return null;
        }
        return buffer;
    }

    /// <summary>通过控制传输读取指定输入报告；部分设备不向中断输入端点推送状态。</summary>
    public byte[]? GetInputReport(byte reportId)
    {
        ushort length = Info.InputReportLength;
        if (_stream == null || length == 0) return null;
        var buffer = new byte[length];
        buffer[0] = reportId;
        return NativeHid.HidD_GetInputReport(_handle, buffer, length) ? buffer : null;
    }

    /// <summary>
    /// 控制传输写 output report（SET_REPORT）。给"无中断输出端点"的设备用——它们 WriteFile 不可达
    /// （真机：乌龟海岸接收器，官方软件与 Neap 均走此路径）。report[0] 必须是 report ID，不足 OutputReportLength 自动补零。
    /// </summary>
    public bool WriteOutputViaControl(byte[] report)
    {
        ushort len = Info.OutputReportLength;
        if (len == 0 || report.Length == 0 || report.Length > len) return false;
        var buffer = report.Length == len ? report : Enumerable.Concat(report, new byte[len - report.Length]).ToArray();
        return NativeHid.HidD_SetOutputReport(_stream.SafeFileHandle, buffer, len);
    }

    /// <summary>
    /// 控制传输读 input report（GET_REPORT），同步阻塞、自带设备层超时。给"应答不走中断管道"的设备用
    /// （真机：乌龟海岸接收器的 RACE 应答只出现在这条路径，ReadInput 永远静默）。
    /// 返回整帧（含 report ID），失败/长度为 0 返回 null。<b>注意</b>：无新数据时设备/驱动可能回显上一份报告，调用方自行去重。
    /// </summary>
    public byte[]? ReadInputViaControl(byte reportId)
    {
        ushort len = Info.InputReportLength;
        if (len == 0) return null;
        var buffer = new byte[len];
        buffer[0] = reportId;
        if (!NativeHid.HidD_GetInputReport(_stream.SafeFileHandle, buffer, len))
            return null;
        return buffer;
    }

    /// <summary>
    /// 读该接口**输出报文**的 report ID（由 caps 的 ReportID 字段给出）。0 = 该接口不使用 report ID；读不到返回 null。
    /// **绝不能硬编码**（北通 T9 三个厂商集合 1/4/5、鲲鹏20 是 2）：写一个该接口没有的 report ID，驱动直接报 ERROR_INVALID_FUNCTION。
    /// 用户态拿不到原始报告描述符（hid.dll 不导出 HidP_GetReportDescriptor），故走 caps。详见 docs/hardware/brands/betop.md §1.3。
    /// </summary>
    public byte? GetOutputReportId()
    {
        if (!NativeHid.HidD_GetPreparsedData(_handle, out var preparsed)) return null;
        try
        {
            // 输出集合优先；个别接口的输出集合没有 caps（纯 padding），退回输入集合——
            // Report ID 是 HID 全局项，同一接口的各报文类型共用同一组 ID。
            var id = NativeHid.ReadReportId(preparsed, NativeHid.HIDP_REPORT_TYPE.HidP_Output);
            id ??= NativeHid.ReadReportId(preparsed, NativeHid.HIDP_REPORT_TYPE.HidP_Input);
            return id;
        }
        catch
        {
            return null;
        }
        finally
        {
            NativeHid.HidD_FreePreparsedData(preparsed);
        }
    }

    /// <summary>
    /// 发 output report（**控制传输 SET_REPORT**，走 HidD_SetOutputReport）。
    ///
    /// 和 <see cref="WriteOutput"/> 不是一条路：后者写中断 OUT 端点。多数设备两条都能走，
    /// 但索尼 INZONE 这类只认控制传输——写中断端点时设备会把报文**原样回显**，
    /// 看上去像"有应答"，实际是假阳性（2026-10-24 H9 II 实测，见 docs/hardware/devices/inzone-h9.md）。
    /// </summary>
    public bool SendOutputReport(byte[] report)
    {
        if (_stream == null || Info.OutputReportLength == 0) return false;
        var buffer = new byte[Info.OutputReportLength];
        Array.Copy(report, 0, buffer, 0, Math.Min(report.Length, buffer.Length));
        return NativeHid.HidD_SetOutputReport(_handle, buffer, (uint)buffer.Length);
    }

    /// <summary>发 feature report；<paramref name="reportLength"/> 含 report ID，默认接口最大长度。</summary>
    public bool SetFeature(byte reportId, byte[] payload, int? reportLength = null)
    {
        ushort len = (ushort)(reportLength ?? Info.FeatureReportLength);
        if (len == 0) return false;
        if (len > Info.FeatureReportLength) throw new ArgumentOutOfRangeException(nameof(reportLength));

        var buffer = new byte[len];
        buffer[0] = reportId;
        Array.Copy(payload, 0, buffer, 1, Math.Min(payload.Length, len - 1));
        return NativeHid.HidD_SetFeature(_handle, buffer, len);
    }

    /// <summary>
    /// 写 output report（WriteFile，异步带超时）。buffer[0] 是 report ID。
    /// <paramref name="quiet"/> = true 时不把失败记成 WARN——调用方已知该失败是**预期结果**（如探测不属于本协议的通道，写失败正是"不是这条通道"的判据）。
    /// **别用它掩盖真正的写入故障。**
    /// </summary>
    public bool WriteOutput(byte[] report, TimeSpan timeout, bool quiet = false)
    {
        if (_stream == null) return false;
        try
        {
            var writeTask = _stream.WriteAsync(report, 0, report.Length);
            writeTask.Wait(timeout);
            if (!writeTask.IsCompletedSuccessfully)
            {
                int err = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                if (!quiet) Utils.Log.Warn($"WriteOutput 失败 len={report.Length} lastWin32Err={err}");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            if (!quiet) Utils.Log.Warn($"WriteOutput 异常 len={report.Length}: {ex.Message}");
            return false;
        }
    }

    // 单悬空读：超时后旧 ReadAsync 仍挂在驱动队列上（无法取消），重复开新读会导致
    // 设备响应被旧读吃掉。整个句柄生命周期只保留一个 pending read，数据来了在下次调用时取走。
    private Task<int>? _pendingRead;
    private byte[] _readBuffer = Array.Empty<byte>();

    /// <summary>读一个 input report（阻塞等待）。发现路径请用 <see cref="ReadInputAsync"/>，避免堵死线程池。</summary>
    public byte[]? ReadInput(TimeSpan timeout)
        => ReadInputAsync(timeout).GetAwaiter().GetResult();

    /// <summary>读一个 input report（可等待）。超时后旧读继续挂着，下次调用再取走。</summary>
    public async Task<byte[]?> ReadInputAsync(TimeSpan timeout)
    {
        ushort len = Info.InputReportLength;
        if (_stream == null || len == 0) return null;
        try
        {
            if (_pendingRead == null)
            {
                _readBuffer = new byte[len];
                _pendingRead = _stream.ReadAsync(_readBuffer, 0, len);
            }
            var completed = await Task.WhenAny(_pendingRead, Task.Delay(timeout)).ConfigureAwait(false);
            if (completed != _pendingRead)
                return null;
            int n = await _pendingRead.ConfigureAwait(false);
            _pendingRead = null;
            if (n <= 0) return null;
            var result = new byte[n];
            Array.Copy(_readBuffer, result, n);
            return result;
        }
        catch (Exception ex)
        {
            // 读失败多半是设备拔出/句柄失效（预期），记 Debug 即可（CR-21）。
            if (Utils.Log.IsEnabled(Utils.LogLevel.Debug))
                Utils.Log.Debug($"ReadInput 失败: {ex.Message}");
            _pendingRead = null;
            return null;
        }
    }

    public void Dispose()
    {
        if (_stream != null) _stream.Dispose();
        else _handle.Dispose();
    }
}
