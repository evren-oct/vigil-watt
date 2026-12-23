using VigilWatt.Core.Devices;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 锁定 Core 反射发现结果，防止漏掉具体插件或把抽象基类实例化。
/// 2026/12/23 21:55:12 20211
/// </summary>
public sealed class PluginDiscoveryTests
{
    private static readonly string[] ExpectedPluginTypes =
    [
        "AjazzPlugin",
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
        "VgnPlugin",
    ];

    [Fact]
    public void DiscoverPluginsReturnsEveryConcreteCorePlugin()
    {
        var plugins = DeviceManager.DiscoverPlugins();

        Assert.Equal(34, plugins.Count);
        Assert.Equal(
            ExpectedPluginTypes.OrderBy(name => name, StringComparer.Ordinal),
            plugins.Select(plugin => plugin.GetType().Name).OrderBy(name => name, StringComparer.Ordinal));
        Assert.All(plugins, plugin =>
        {
            Assert.Same(typeof(IBatteryPlugin).Assembly, plugin.GetType().Assembly);
            Assert.False(plugin.GetType().IsAbstract);
        });
        Assert.DoesNotContain(plugins, plugin =>
            plugin.GetType() == typeof(BatteryPluginBase) || plugin.GetType() == typeof(RazerPluginBase));
        Assert.Contains(plugins, plugin => plugin is RazerPlugin);
        Assert.Contains(plugins, plugin => plugin is RazerMainPollPlugin);
    }
}
