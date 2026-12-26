using System.Runtime.CompilerServices;
using VigilWatt.Core.Devices;
using VigilWatt.Core.Plugins;
using VigilWatt.Core.Plugins.Logitech;
using VigilWatt.Core.Plugins.Protocol;
using VigilWatt.Core.Plugins.Razer;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 验证测试程序集消费正式 Core，且生产类型与嵌入资源只有 Core 一份。
/// 2026/12/23 21:55:12 20211
/// </summary>
public sealed class ArchitectureBoundaryTests
{
    private static readonly string[] RequiredCoreResources =
    [
        "VigilWatt.Core.DeviceIcons.device-icons.json",
        "VigilWatt.Core.Plugins.Vgn.vgn-mice.json",
        "VigilWatt.Core.Plugins.Ausdom.ausdom-catalog.json",
        "VigilWatt.Core.Plugins.Ksnake.ksnake-catalog.json",
        "VigilWatt.Core.Plugins.Langtu.langtu-catalog.json",
        "VigilWatt.Core.Plugins.Flydigi.flydigi-catalog.json",
        "VigilWatt.Core.Plugins.Atk.atk-catalog.json",
        "VigilWatt.Core.Plugins.Aula.aula-catalog.json",
        "VigilWatt.Core.Plugins.Vgn.vgn-catalog.json",
        "VigilWatt.Core.Plugins.Betop.betop-catalog.json",
        "VigilWatt.Core.Plugins.Betop.specs.betop.protocols.json",
        "VigilWatt.Core.Plugins.Compx.specs.compx-shared.identities.json",
        "VigilWatt.Core.Plugins.Logitech.logitech-hidpp.json",
        "VigilWatt.Core.Plugins.Mchose.mchose-catalog.json",
        "VigilWatt.Core.Plugins.Mchose.specs.mchose.identities.json",
        "VigilWatt.Core.Plugins.Mchose.specs.mchose-k7-ultra.protocols.json",
        "VigilWatt.Core.Plugins.Razer.razer-catalog.json",
        "VigilWatt.Core.Plugins.Razer.specs.razer.protocols.json",
        "VigilWatt.Core.Plugins.Rapoo.rapoo-catalog.json",
        "VigilWatt.Core.Plugins.Rapoo.specs.rapoo.protocols.json",
        "VigilWatt.Core.Plugins.Mchose.specs.mchose.protocols.json",
    ];

    [Fact]
    public void TestProjectUsesOnlyTheProductionCoreAssembly()
    {
        var core = typeof(DeviceManager).Assembly;
        var tests = typeof(ArchitectureBoundaryTests).Assembly;

        Assert.Equal("VigilWatt.Core", core.GetName().Name);
        Assert.Equal("VigilWatt.Core.Tests", tests.GetName().Name);
        Assert.Contains(tests.GetReferencedAssemblies(), reference => reference.Name == "VigilWatt.Core");
        Assert.DoesNotContain(core.GetReferencedAssemblies(), reference =>
            reference.Name is "VigilWatt.App" or "VigilWatt.Core.Tests");

        Assert.Same(core, typeof(ProtocolSpecLoader).Assembly);
        Assert.Same(core, typeof(HidppCatalog).Assembly);
        Assert.Same(core, typeof(RazerCatalog).Assembly);
        Assert.Same(core, typeof(RazerPlugin).Assembly);
        Assert.Same(core, typeof(RazerMainPollPlugin).Assembly);

        var duplicateTypes = CoreBusinessTypeNames(core.GetTypes())
            .Intersect(CoreBusinessTypeNames(tests.GetTypes()), StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal);
        Assert.Empty(duplicateTypes);

        var coreResources = core.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        var testResources = tests.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        Assert.All(RequiredCoreResources, resource => Assert.Contains(resource, coreResources));
        Assert.Empty(coreResources.Intersect(testResources, StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal));

        Assert.True(typeof(RazerPluginBase).IsAbstract);
        foreach (var adapter in new[] { typeof(RazerPlugin), typeof(RazerMainPollPlugin) })
        {
            Assert.False(adapter.IsAbstract);
            Assert.True(typeof(IBatteryPlugin).IsAssignableFrom(adapter));
            Assert.Same(core, adapter.Assembly);
        }
    }

    // 编译器生成的辅助类型可在不同程序集同名，不属于业务源码重复编译。
    private static IEnumerable<string> CoreBusinessTypeNames(IEnumerable<Type> types)
        => types.Where(type =>
                type.Namespace is string ns
                && (ns == "VigilWatt.Core" || ns.StartsWith("VigilWatt.Core.", StringComparison.Ordinal))
                && !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Select(type => type.FullName)
            .OfType<string>();
}
