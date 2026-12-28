using VigilWatt.Core.Devices;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证 Core 反射发现完整性，并保留既有插件回归基线。
/// 2026/12/23 21:55:12 20211
/// </summary>
public sealed class PluginDiscoveryTests
{
    // 既有插件是最低回归基线，不限制以后新增插件。
    private static readonly string[] RequiredPluginTypes =
    [
        "AjazzPlugin",
        "AttackSharkPlugin",
        "DareuPlugin",
        "KeychronPlugin",
        "SteelSeriesPlugin",
        "AkgPlugin",
        "AsusPlugin",
        "AtkPlugin",
        "AulaG9Plugin",
        "AulaPlugin",
        "BetopPlugin",
        "CherryPlugin",
        "DarkrimPlugin",
        "DeluxPlugin",
        "DualSensePlugin",
        "EweadnPlugin",
        "MachenikePlugin",
        "GWolvesPlugin",
        "FlydigiPlugin",
        "GameSirPlugin",
        "GanssPlugin",
        "HautePlugin",
        "HecatePlugin",
        "HecateWirelessPlugin",
        "HyperXPlugin",
        "IlovbeePlugin",
        "InphicIn9Plugin",
        "InphicPlugin",
        "InzoneH9Plugin",
        "LangtuT87Plugin",
        "LangtuT98Plugin",
        "LingbaoPlugin",
        "LogitechPlugin",
        "MchosePlugin",
        "MojhonPlugin",
        "PulsarPlugin",
        "RapooPlugin",
        "RazerMainPollPlugin",
        "RazerPlugin",
        "ThunderobotPlugin",
        "AusdomPlugin",
        "KsnakePlugin",
        "ValkyriePlugin",
        "VgnPlugin",
    ];

    [Fact]
    public void SettingsCoverEveryImplementationWithoutNewDefaults()
    {
        var enabled = new VigilWatt.Core.Settings.AppSettings().PluginEnabled;
        var groups = DeviceManager.DiscoverPlugins().GroupBy(plugin => plugin.Name).ToArray();
        Assert.Equal(enabled.Keys.Order(), groups.Select(group => group.Key).Order());
        Assert.Equal(new[] { "Aula", "Inphic", "Langtu", "Razer" },
            groups.Where(group => group.Count() > 1).Select(group => group.Key).Order());
        Assert.Equal(new[] { "Betop", "DualSense", "HyperX", "Ilovbee", "Rapoo" },
            enabled.Where(pair => pair.Value).Select(pair => pair.Key).Order());
    }

    [Fact]
    public void DiscoverPluginsReturnsEveryConcreteCorePlugin()
    {
        var core = typeof(IBatteryPlugin).Assembly;
        var expected = core.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IBatteryPlugin).IsAssignableFrom(type))
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();
        Assert.All(expected, type => Assert.NotNull(type.GetConstructor(Type.EmptyTypes)));

        var plugins = DeviceManager.DiscoverPlugins();
        var discovered = plugins.Select(plugin => plugin.GetType())
            .OrderBy(type => type.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, discovered);
        var discoveredNames = discovered.Select(type => type.Name).ToHashSet(StringComparer.Ordinal);
        Assert.All(RequiredPluginTypes, name => Assert.Contains(name, discoveredNames));
        Assert.All(plugins, plugin =>
        {
            Assert.Same(core, plugin.GetType().Assembly);
            Assert.False(plugin.GetType().IsAbstract);
        });
        Assert.DoesNotContain(plugins, plugin =>
            plugin.GetType() == typeof(BatteryPluginBase) || plugin.GetType() == typeof(RazerPluginBase));
        Assert.Contains(plugins, plugin => plugin is RazerPlugin);
        Assert.Contains(plugins, plugin => plugin is RazerMainPollPlugin);
    }
}
