using VigilWatt.Core.Plugins.Mchose;
using VigilWatt.Core.Plugins.Ganss;
using VigilWatt.Core.Plugins.Ksnake;
using VigilWatt.Core.Plugins.Razer;

namespace VigilWatt.Core.Models;

/// <summary>只生成展示文本，保留插件原名供图库、旧选择和离线去重使用。</summary>
public static class DeviceNameFormatter
{
    public static (string FullName, string ShortName) Format(string raw, string key,
        string chinese, string english, string? alias = null, bool useEnglish = false, bool confirmedModel = false)
    {
        if (!string.IsNullOrWhiteSpace(alias)) return (alias, alias);
        var model = raw.Trim();
        if (model.Length == 0)
        {
            var unknown = useEnglish ? "Unknown device" : "未知设备";
            return (unknown, unknown);
        }

        if (key == "Ganss")
        {
            if (Starts(model, "狼蛛") || Starts(model, "AULA"))
                (chinese, english) = ("狼蛛", "AULA");
            else if (Starts(model, "高斯") || Starts(model, "GANSS"))
                (chinese, english) = ("高斯", "GANSS");
            else if (model == GanssSonix.Model)
            {
                (chinese, english) = ("高斯", "GANSS");
                confirmedModel = true;
            }
            else return (raw, raw);
        }
        if (key == "Atk" && Starts(model, "VXE")) chinese = english = "VXE";
        if (key == "HecateWireless") (chinese, english) = ("漫步者电竞", "HECATE");
        if (key == "Asus") english = "ASUS";
        if (key == "Logitech") english = "Logitech";
        if (key == "Razer") english = "Razer";
        if (chinese.Contains('/') || english.Contains('/')) return (raw, raw);

        bool identified = confirmedModel;
        while (true)
        {
            var prefix = Starts(model, chinese) ? chinese : Starts(model, english) ? english : null;
            if (prefix == null) break;
            identified = true;
            model = model[prefix.Length..].TrimStart();
        }
        if (!identified && key == "Mchose")
        {
            var candidate = model.StartsWith(chinese, StringComparison.Ordinal)
                ? model[chinese.Length..] : model;
            if (MchoseIdentityLedger.Models.Any(m => m.IsActive && m.Model == candidate))
            {
                identified = true;
                model = candidate;
            }
        }
        if (!identified && key == "Ksnake") identified = model == KsnakeX11Codec.Model;
        if (!identified && key == "Razer") identified = RazerCatalog.Instance.HasModel(model);
        if (!identified && key == "Asus" && Starts(model, "ROG")) identified = true;
        var brand = useEnglish || string.IsNullOrWhiteSpace(chinese) ? english : chinese;
        if (!identified || string.IsNullOrWhiteSpace(brand) || model.Length == 0) return (raw, raw);
        return ($"{brand} {model}", model);
    }

    private static bool Starts(string value, string prefix) =>
        prefix.Length > 0 && value.Length > prefix.Length && char.IsWhiteSpace(value[prefix.Length])
        && value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}
