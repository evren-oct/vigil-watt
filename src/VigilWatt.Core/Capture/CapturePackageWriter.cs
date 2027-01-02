using System.IO.Compression;
using System.Text;

using VigilWatt.Core.Localization;
namespace VigilWatt.Core.Capture;
/// <summary>
/// 功 能： 把会话目录打成 vigilwatt-capture.zip，并生成 README.txt（文件说明、格式、限制、隐私提示）。
/// 2026/10/24 12:40:43 20211
/// 只写白名单里的文件名，且逐个校验条目名，杜绝路径穿越与越界写入。
/// </summary>
public static class CapturePackageWriter
{
    public const string ZipFileName = "vigilwatt-capture.zip";

    /// <summary>诊断包白名单。顺序即压缩包内顺序，便于人看。</summary>
    public static readonly string[] EntryNames =
    [
        "README.txt",
        "report.html",
        "session.json",
        "device.json",
        "records.jsonl",
        "events.jsonl",
        "errors.jsonl",
        "analysis.json",
        "backend.log",
    ];

    public static string Write(string sessionDir, string zipPath, bool overwrite = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        ValidateEntryName(Path.GetFileName(zipPath));

        var mode = overwrite ? FileMode.Create : FileMode.CreateNew;
        using var file = new FileStream(zipPath, mode, FileAccess.Write, FileShare.None);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (var name in EntryNames)
        {
            ValidateEntryName(name);
            var source = Path.Combine(sessionDir, name);
            if (!File.Exists(source)) continue;
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            using var entryStream = entry.Open();
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            input.CopyTo(entryStream);
        }
        return zipPath;
    }

    /// <summary>拒绝空名、绝对路径、`..` 与目录分隔符——压缩包条目只能是纯文件名。</summary>
    public static void ValidateEntryName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(UiText.Get("S_932b5fe01b", UiText.Get("S_932b5fe01b", "压缩包条目名不能为空")), nameof(name));
        if (name.Contains("..", StringComparison.Ordinal)) throw new ArgumentException(UiText.Format("S_093159d19d", "条目名不能包含 ..: {0}", name), nameof(name));
        if (name.IndexOfAny(['/', '\\']) >= 0) throw new ArgumentException(UiText.Format("S_cea8e26855", "条目名不能包含路径分隔符: {0}", name), nameof(name));
        if (Path.IsPathRooted(name)) throw new ArgumentException(UiText.Format("S_0b6b36db67", "条目名不能是绝对路径: {0}", name), nameof(name));
    }

    public static string BuildReadme(CaptureBundle bundle)
    {
        var session = bundle.Session;
        var sb = new StringBuilder();
        sb.AppendLine(UiText.Get("S_a93cc03236", UiText.Get("S_a93cc03236", "VigilWatt 采集诊断包")));
        sb.AppendLine("====================");
        sb.AppendLine();
        sb.AppendLine(UiText.Format("S_45feb3ec32", "会话 ID：{0}", session.Id));
        sb.AppendLine(UiText.Format("S_97fe534f26", UiText.Get("S_97fe534f26", "采集方式：USB/HID（用户选择，未切换）")));
        sb.AppendLine(UiText.Format("S_30b705a487", "开始时间（UTC）：{0}", session.StartedUtc));
        sb.AppendLine(UiText.Format("S_5e1c68e3ec", "操作系统：{0}", session.OsVersion));
        sb.AppendLine(UiText.Format("S_af139aa61d", "应用版本：VigilWatt {0}", session.AppVersion));
        sb.AppendLine(UiText.Format("S_4ac3fda547", "采集后端：{0}", session.Backend));
        sb.AppendLine();
        sb.AppendLine(UiText.Get("S_a786f28a21", UiText.Get("S_a786f28a21", "文件说明")));
        sb.AppendLine("--------");
        sb.AppendLine(UiText.Get("S_1adaf296eb", UiText.Get("S_1adaf296eb", "report.html     可离线打开的完整报告（不依赖网络、无脚本）。")));
        sb.AppendLine(UiText.Get("S_0aa905985e", UiText.Get("S_0aa905985e", "session.json    会话元数据、采集模式、能力预检结果、环境信息。")));
        sb.AppendLine(UiText.Get("S_d71a64028b", UiText.Get("S_d71a64028b", "device.json     目标设备与 HID 接口元信息（VID/PID、序列号、caps、report ID）。")));
        sb.AppendLine(UiText.Get("S_2449df936d", UiText.Get("S_2449df936d", "records.jsonl   原始采集记录，每行一个 JSON 对象。")));
        sb.AppendLine(UiText.Get("S_859d026c25", UiText.Get("S_859d026c25", "events.jsonl    会话事件：用户操作标记、暂停/继续、设备插拔。")));
        sb.AppendLine(UiText.Get("S_b3e81ea4b7", UiText.Get("S_b3e81ea4b7", "errors.jsonl    错误与告警：打开失败、读取失败、设备断开、记录上限。")));
        sb.AppendLine(UiText.Get("S_9f3407c712", UiText.Get("S_9f3407c712", "analysis.json   基础统计、报文分组、首末帧差异、用户标记前后对照。")));
        sb.AppendLine(UiText.Get("S_218cbbee56", UiText.Get("S_218cbbee56", "backend.log     采集后端自身的运行日志（本会话相关）。")));
        sb.AppendLine();
        sb.AppendLine(UiText.Get("S_a8cad69aad", UiText.Get("S_a8cad69aad", "records.jsonl 字段")));
        sb.AppendLine("------------------");
        sb.AppendLine(UiText.Get("S_e9944e59fc", UiText.Get("S_e9944e59fc", "tsMono        相对会话开始的毫秒数（单调时钟，排序用它）")));
        sb.AppendLine(UiText.Get("S_b8a65abb99", UiText.Get("S_b8a65abb99", "tsUtc         墙上时钟 UTC")));
        sb.AppendLine(UiText.Get("S_8251f63401", UiText.Get("S_8251f63401", "layer         通信层级：device-enum / hid-caps / hid-api-input / hid-api-feature")));
        sb.AppendLine(UiText.Get("S_2536a27e8e", UiText.Get("S_2536a27e8e", "recordType    记录类型：hid_input_report / hid_feature_report 等")));
        sb.AppendLine(UiText.Get("S_0a30e129d8", UiText.Get("S_0a30e129d8", "reportId      HID report ID（不适用时省略）")));
        sb.AppendLine(UiText.Get("S_5a91682d6d", UiText.Get("S_5a91682d6d", "api           实际调用的 API：ReadFile / HidD_GetFeature")));
        sb.AppendLine(UiText.Get("S_8bda5eff97", UiText.Get("S_8bda5eff97", "dataBase64    原始字节（规范来源）")));
        sb.AppendLine(UiText.Get("S_c3791e6bd8", UiText.Get("S_c3791e6bd8", "dataHex       由原始字节生成的十六进制展示")));
        sb.AppendLine("status        received / failed");
        sb.AppendLine();
        sb.AppendLine(UiText.Get("S_a8e3dbadc0", UiText.Get("S_a8e3dbadc0", "数据层级与限制")));
        sb.AppendLine("--------------");
        sb.AppendLine(UiText.Get("S_f1886b69dc", UiText.Get("S_f1886b69dc", "· 本包含有 HID 接口枚举信息、caps 摘要、经 HID API 实际读到的报文。")));
        sb.AppendLine(UiText.Get("S_e7cbc1767e", UiText.Get("S_e7cbc1767e", "· 不含原始 HID 报告描述符字节：Windows 用户态没有该 API。")));
        sb.AppendLine(UiText.Get("S_48866dc358", UiText.Get("S_48866dc358", "· 不含 USB 总线级通信：需要 USBPcap 等外部工具，本应用不采集。")));
        sb.AppendLine(UiText.Get("S_6651f691ee", UiText.Get("S_6651f691ee", "· 不含蓝牙 / 2.4G 空中链路：接收器暴露的 HID 数据不等于无线链路数据。")));
        sb.AppendLine(UiText.Get("S_1ce97165de", UiText.Get("S_1ce97165de", "· 没有报文不代表设备没有相关协议，可能只是设备不自发推送。")));
        sb.AppendLine(UiText.Get("S_8044856819", UiText.Get("S_8044856819", "· 各字节的协议含义未经证实，本包不做结论。")));
        sb.AppendLine();
        sb.AppendLine(UiText.Get("S_be9ed843be", UiText.Get("S_be9ed843be", "隐私提示")));
        sb.AppendLine("--------");
        sb.AppendLine(UiText.Get("S_3c02889ad5", UiText.Get("S_3c02889ad5", "本包含有设备序列号、产品名、厂商名与设备路径等可识别信息，未做脱敏。")));
        sb.AppendLine(UiText.Get("S_b09b75a160", UiText.Get("S_b09b75a160", "发送给他人或公开到 Issue 前请自行判断是否需要删除这些字段。")));
        sb.AppendLine(UiText.Get("S_004a8fd1d5", UiText.Get("S_004a8fd1d5", "VigilWatt 不会自动上传本包，也不会在未告知的情况下把内容发送到任何服务器。")));
        return sb.ToString();
    }
}
