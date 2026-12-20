using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using VigilWatt.Core.DeviceIcons;
using VigilWatt.Core.Models;
using VigilWatt.Core.Settings;
using Xunit;

namespace VigilWatt.Core.Tests;

/// <summary>
/// 功 能： 覆盖设备图标目录、独立选择和旧配置回退。
/// 2026/12/19 18:10:00 20211
/// </summary>
public sealed class DeviceIconSelectionTests
{
    [Fact]
    public void Catalog_PinsVersionAndProvidesUniqueStableKeys()
    {
        Assert.Equal("3.31.0", BuiltInDeviceIconCatalog.TablerVersion);
        Assert.Equal(
            BuiltInDeviceIconCatalog.Entries.Count,
            BuiltInDeviceIconCatalog.Entries.Select(icon => icon.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(BuiltInDeviceIconCatalog.Entries, icon =>
        {
            Assert.False(string.IsNullOrWhiteSpace(icon.DisplayName));
            Assert.NotEmpty(icon.Paths);
        });
        Assert.True(BuiltInDeviceIconCatalog.TryGet("device.earbuds", out _));
        Assert.True(BuiltInDeviceIconCatalog.TryGet("device.glasses", out _));
        Assert.True(BuiltInDeviceIconCatalog.TryGet("mark.star", out _));
        Assert.DoesNotContain(
            BuiltInDeviceIconCatalog.Entries,
            icon => icon.Key.Contains("battery", StringComparison.OrdinalIgnoreCase) ||
                    icon.Key.Contains("charging", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ExistingTenIconPathsRemainPinned()
    {
        var expected = new Dictionary<string, string>
        {
            ["device.generic"] = "e65ae54214af3ebf20535ba8b48f1649f06ee74f7d6b3b9c42922398d5ff3813",
            ["device.mouse"] = "68cc4ab31b9237a494e0936ce5d99eb2d24239dd76fdc250413d64ae0cc2b3ab",
            ["device.keyboard"] = "6a1ec4417cbb0e2d2b995c549bf78de99b5bc6d3d4bfa34718f96c6aded3dbd4",
            ["device.headset"] = "3d115b3596bcef9fcd32bc960e11b6b89a0b8c651b9e41ad2ee47853c7f2cbac",
            ["device.speaker"] = "11abe79c07f6a169b6befa23237ecf8135538b56465f953e3b859d6f21c5c6a6",
            ["device.gamepad"] = "fed7503c9d20556db20747c1dc4028b027de50b116571549f93e96cf0c461655",
            ["device.computer"] = "97c6343cbeb4b12deacf75c220c2705b22c587f17143c200a452f312a13e6a37",
            ["device.phone"] = "56bddfb9b987073ec9e23585dd1c749d27f4b687953d28be1fb33ebc4d8fa718",
            ["device.tablet"] = "7843c2f534a34f0794339f777492d5b834070717303a32a36ff451e50e188398",
            ["device.watch"] = "a7c74b4b244c810aebe9adfdbc4512a0ffbde4a31b9d389a85340fbed0fbc831",
        };

        foreach (var (key, hash) in expected)
        {
            Assert.True(BuiltInDeviceIconCatalog.TryGet(key, out var icon));
            var bytes = Encoding.UTF8.GetBytes(string.Join('\n', icon.Paths));
            Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        }
    }

    [Fact]
    public void CatalogPathsOnlyUseCommandsSupportedBySharedParser()
    {
        const string supported = "achlmqsvzACHLMQSVZ";
        var commands = BuiltInDeviceIconCatalog.Entries
            .SelectMany(icon => icon.Paths)
            .SelectMany(path => path.Where(ch => char.IsLetter(ch) && ch != 'e' && ch != 'E'))
            .Distinct()
            .ToArray();

        Assert.All(commands, command => Assert.Contains(command, supported));
    }

    [Fact]
    public void Resolver_ChangesIconWithoutChangingDeviceKind()
    {
        var source = new DeviceStatus
        {
            Id = "headset-1",
            Name = "书房耳机",
            Kind = DeviceKind.Headset,
            Source = DeviceSource.Ble,
        };
        var customizations = new Dictionary<string, DeviceCustomization>
        {
            [source.Id] = new(),
        };
        customizations[source.Id].SetIconSelection(
            DeviceIconSelection.BuiltIn("device.glasses"));

        var key = DeviceIconResolver.ResolveKey(
            source.Id, source.Kind, source.DisplayName, customizations);

        Assert.Equal("device.glasses", key);
        Assert.Equal(DeviceKind.Headset, source.Kind);
        Assert.Equal("headset-1", source.Id);
    }

    [Fact]
    public void Resolver_MigratesEveryLegacyKind()
    {
        foreach (var kind in Enum.GetValues<DeviceKind>())
        {
            var custom = new DeviceCustomization { IconKind = kind };
            var key = DeviceIconResolver.ResolveKey(
                "device", DeviceKind.Headset, "Headset",
                new Dictionary<string, DeviceCustomization> { ["device"] = custom });
            Assert.Equal(BuiltInDeviceIconCatalog.LegacyKey(kind), key);
        }
    }

    [Fact]
    public void Resolver_NewAutoWinsOverLegacyOverride()
    {
        var custom = new DeviceCustomization { IconKind = DeviceKind.Mouse };
        custom.SetIconSelection(DeviceIconSelection.Auto());

        var key = DeviceIconResolver.ResolveKey(
            "device", DeviceKind.Headset, "Headset",
            new Dictionary<string, DeviceCustomization> { ["device"] = custom });

        Assert.Equal("device.headset", key);
    }

    [Fact]
    public void Resolver_UnknownKeyAndCustomFallBackWithoutMutatingSelection()
    {
        var unknown = new DeviceCustomization();
        unknown.SetIconSelection(DeviceIconSelection.BuiltIn("device.future"));
        Assert.Equal(
            "device.headset",
            DeviceIconResolver.ResolveKey(
                "unknown", DeviceKind.Headset, "Headset",
                new Dictionary<string, DeviceCustomization> { ["unknown"] = unknown }));

        var custom = new DeviceCustomization();
        custom.SetIconSelection(DeviceIconSelection.Custom(
            new string('a', 64), DeviceIconColorMode.Battery));
        var resolved = DeviceIconResolver.Resolve(
            "custom", DeviceKind.Keyboard, "Keyboard",
            new Dictionary<string, DeviceCustomization> { ["custom"] = custom });
        Assert.True(resolved.IsCustom);
        Assert.Equal(new string('a', 64), resolved.CustomAssetId);
        Assert.Equal(
            "device.keyboard",
            DeviceIconResolver.ResolveKey(
                "custom", DeviceKind.Keyboard, "Keyboard",
                new Dictionary<string, DeviceCustomization> { ["custom"] = custom }));

        var unknownLegacy = new DeviceCustomization { IconKind = (DeviceKind)999 };
        Assert.Equal(
            "device.tablet",
            DeviceIconResolver.ResolveKey(
                "legacy", DeviceKind.Tablet, "Tablet",
                new Dictionary<string, DeviceCustomization> { ["legacy"] = unknownLegacy }));
    }

    [Fact]
    public void UnknownSourceAndFieldsSurviveRoundTrip()
    {
        const string json = """
            {
              "Name": "Future",
              "IconKind": 1,
              "Icon": {
                "Source": "FutureSource",
                "Key": "device.future",
                "FutureField": { "x": 1 }
              }
            }
            """;

        var custom = JsonSerializer.Deserialize<DeviceCustomization>(json)!;
        var restored = JsonSerializer.Serialize(custom);

        Assert.Equal("FutureSource", custom.Icon?.Source);
        Assert.Contains("\"FutureSource\"", restored);
        Assert.Contains("\"FutureField\"", restored);
        Assert.Contains("\"IconKind\":null", restored.Replace(" ", ""));
        Assert.Equal(
            "device.mouse",
            DeviceIconResolver.ResolveKey(
                "device", DeviceKind.Mouse, "Mouse",
                new Dictionary<string, DeviceCustomization> { ["device"] = custom }));
    }

    [Fact]
    public void MalformedIconDoesNotBreakCustomizationAndKeepsRawJson()
    {
        const string json = """
            {
              "Name": "Keep name",
              "Icon": ["not", "an", "object"],
              "Future": 42
            }
            """;

        var custom = JsonSerializer.Deserialize<DeviceCustomization>(json)!;

        Assert.Equal("Keep name", custom.Name);
        Assert.True(custom.HasUnparsedIcon);
        var restored = JsonSerializer.Serialize(custom);
        Assert.Contains("\"Icon\":[\"not\",\"an\",\"object\"]", restored.Replace(" ", ""));
        Assert.Contains("\"Future\":42", restored.Replace(" ", ""));
    }

    [Fact]
    public void ExplicitSelectionWritesSafeLegacyFallback()
    {
        var custom = new DeviceCustomization { IconKind = DeviceKind.Mouse };
        custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.earbuds"));
        Assert.Null(custom.IconKind);

        custom.SetIconSelection(DeviceIconSelection.BuiltIn("device.keyboard"));
        Assert.Equal(DeviceKind.Keyboard, custom.IconKind);

        custom.SetIconSelection(DeviceIconSelection.Auto());
        Assert.Null(custom.IconKind);

        custom.SetIconSelection(DeviceIconSelection.Custom(
            new string('a', 64), DeviceIconColorMode.Battery));
        Assert.Null(custom.IconKind);
        var json = JsonSerializer.Serialize(custom);
        Assert.Contains("\"Source\":\"Custom\"", json);
        Assert.Contains("\"ColorMode\":\"Battery\"", json);
    }
}
