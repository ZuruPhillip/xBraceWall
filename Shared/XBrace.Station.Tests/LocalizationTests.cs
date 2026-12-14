using System.Globalization;
using System.IO;
using System.Resources;
using XBrace.Station.Localization;
using Xunit;

namespace XBrace.Station.Tests;

public sealed class LocalizationTests
{
    [Fact]
    public void ResolvesStationThenSharedResourcesAndMarksMissingKeys()
    {
        var localization = LocalizationService.Instance;
        var directory = Directory.CreateTempSubdirectory("xbrace-language-");
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            localization.Configure(new StationOptions(directory.FullName, new StationResources()));
            localization.SetCulture("en-US");
            Assert.Equal("Test station (en-US)", localization["AppTitle"]);
            Assert.Equal("User management", localization["Menu_Users"]);
            Assert.Equal("#Unknown_Test_Key#", localization["Unknown_Test_Key"]);
            localization.SetCulture("zh-CN");
            Assert.Equal("Test station (zh-CN)", localization["AppTitle"]);
            Assert.Equal("用户管理", localization["Menu_Users"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUiCulture;
            directory.Delete(recursive: true);
        }
    }

    private sealed class StationResources : ResourceManager
    {
        public override string? GetString(string name, CultureInfo? culture) =>
            name == "AppTitle" ? $"Test station ({culture?.Name})" : null;
    }
}
