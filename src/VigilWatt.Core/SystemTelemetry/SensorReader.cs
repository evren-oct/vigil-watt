using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace VigilWatt.Core.SystemTelemetry;

/// <summary>
/// 功 能： 仅获取本机 LibreHardwareMonitor 的显示快照，不接受远程地址或控制命令。
/// 2026/12/26 21:50:00 Codex
/// </summary>
public static class SensorReader
{
    public sealed record Reading(string Id, string Label, string Device, bool Power, double Value)
    {
        public string Display => $"{Value:0.#} {(Power ? "W" : "°C")}";
    }

    private static readonly HttpClient Client = new(new HttpClientHandler
        { AllowAutoRedirect = false, UseProxy = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 2097152 };

    public static async Task<Reading[]> ReadAsync(CancellationToken token)
    {
        var json = await Client.GetStringAsync("http://127.0.0.1:8085/data.json", token).ConfigureAwait(false);
        return Parse(json);
    }

    public static async Task<Reading[]> NvidiaAsync(CancellationToken token)
    {
        string exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(exe) || token.IsCancellationRequested) return [];
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(exe, "--query-gpu=index,temperature.gpu,power.draw --format=csv,noheader,nounits")
            {
                WorkingDirectory = Environment.SystemDirectory, UseShellExecute = false,
                RedirectStandardOutput = true, CreateNoWindow = true
            }
        };
        try
        {
            if (!process.Start()) return [];
            string output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? ParseNvidia(output) : [];
        }
        catch (Exception)
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception) { /* Only our child may be terminated. */ }
            return [];
        }
    }

    public static Reading[] Combine(Reading[] local, Reading[] driver)
    {
        // 两个来源的序号不可互认，只补本机服务完全缺失的指标类别，保留来源。
        var present = local.Where(x => x.Id.StartsWith("/gpu-nvidia/", StringComparison.Ordinal))
            .Select(x => x.Power).ToHashSet();
        return local.Concat(driver.Where(x => !present.Contains(x.Power))).ToArray();
    }

    public static Reading[] ParseNvidia(string csv)
    {
        var values = new List<Reading>();
        foreach (var line in csv.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var fields = line.Split(',', StringSplitOptions.TrimEntries);
            if (fields.Length != 3 || !uint.TryParse(fields[0], out uint index)) continue;
            if (double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var temp)
                && temp is >= -100 and <= 200)
                values.Add(new($"SMI/{index}/temperature.gpu", "GPU Core", "GPU", false, temp));
            if (double.TryParse(fields[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var watts)
                && watts is >= 0 and <= 5000)
                values.Add(new($"SMI/{index}/power.draw", "NVIDIA Power Draw", "GPU", true, watts));
        }
        return values.ToArray();
    }

    public static Reading[] Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var result = new List<Reading>();
        Visit(doc.RootElement);
        return result.ToArray();

        void Visit(JsonElement node)
        {
            if (node.TryGetProperty("Children", out var children))
                foreach (var child in children.EnumerateArray()) Visit(child);
            if (!node.TryGetProperty("SensorId", out var sensor) || sensor.GetString() is not string id) return;
            string? name = node.GetProperty("Text").GetString();
            string? type = node.GetProperty("Type").GetString();
            string? raw = node.GetProperty("Value").GetString()?.Trim();
            string[] parts = id.Split('/');
            if (parts.Length != 5 || raw == null || name == null || !int.TryParse(parts[2], out _)) return;
            string? device = parts[1] switch
            {
                "intelcpu" or "amdcpu" => "CPU",
                "gpu-nvidia" or "gpu-amd" or "gpu-intel" => "GPU",
                _ => null
            };
            bool allowed = (device, type) switch
            {
                ("CPU", "Temperature") => name is "CPU Package" or "Core (Tdie)" or "Core (Tctl/Tdie)",
                ("CPU", "Power") => name is "CPU Package" or "Package",
                ("GPU", "Temperature") => name is "GPU Core",
                ("GPU", "Power") => name is "GPU Package" or "GPU Board" or "GPU Total Board Power",
                _ => false
            };
            if (!allowed || device == null) return;
            bool power = type == "Power";
            string suffix = power ? "W" : "°C";
            if (!raw.EndsWith(suffix, StringComparison.Ordinal) ||
                !double.TryParse(raw[..^suffix.Length].Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) || !double.IsFinite(value) ||
                (power ? value is < 0 or > 5000 : value is < -100 or > 200)) return;
            result.Add(new(id, name, device, power, value));
        }
    }
}
