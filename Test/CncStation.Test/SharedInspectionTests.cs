using CncStation.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ProductionManager;
using ProductionManager.Services;
using ProductionManager.ManualWall.Versions;
using Newtonsoft.Json.Linq;
using Station.Extensions;
using Station.Security;
using Station.Wpf.ProjectManagement;
using WallInspection.Wpf;
using WallInspection.Wpf.Views;
using Xunit;

namespace CncStation.Test;

public class SharedInspectionTests
{
    [Fact]
    public void PendingFormResizesImportedWallAndKeepsBimIdentityAndFeatures()
    {
        var raw = System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "PendingWall.mjson"));
        var wall = new PendingWallDocument(17, MjsonImportService.ContentHash(raw), "TB006", "Imported file name", "Wall A", 3, "0.0.0", raw);
        var form = new Station.Wpf.ManualWall.TaskWallForm(new BimWallEditorV000(), raw, wall.Project, wall);
        Assert.True(form.CanEditBasicInfo);
        Assert.False(form.IsDirty);
        Assert.Equal((wall.WallCode, wall.WallName, wall.Floor), (form.WallId, form.WallName, form.Floor));
        var before = JObject.Parse(raw);
        Assert.True(JToken.DeepEquals(before, JObject.Parse(form.Build())));
        form.WallName = "Wall B";
        form.Length += 100;
        var after = JObject.Parse(form.Build());
        Assert.Equal(2088, after["aacWallElevation"]!["contour"]!.Max(p => (int)p["x"]!));
        Assert.Empty((JArray)after["aacSlices"]!);
        Assert.Equal("Wall B", (string?)after["wallName"]);
        foreach (var key in new[] { "id", "schema", "openingHoles", "mepDevices", "mepCables" })
            Assert.True(JToken.DeepEquals(before[key], after[key]), key);
        form.SwitchMode(BimWallData.Coordinates.CoordinateSystem.Original);
        form.Columns[0].StartX = 3000;
        Assert.Throws<InvalidOperationException>(() => form.Build());
    }

    [Fact]
    public async Task ProjectHostCanOpenBothSharedPagesWithoutEquipment()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                    { ["ConnectionStrings:Default"] = $"Server=127.0.0.1;Port=1;Database={Station.StationEnvironment.Current.Database}" }).Build();
                var services = new ServiceCollection();
                services.AddLogging().AddSingleton<IConfiguration>(config);
                services.AddXBraceStation<CncDbContext>(config, App.CreateStationOptions());
                services.AddXBraceProduction(config, ProcessCode.Cnc);
                services.AddProjectManagement(s => s.AddWallInspection());
                using var provider = services.BuildServiceProvider();
                using var scope = provider.CreateScope();
                var sp = scope.ServiceProvider;
                var registry = sp.GetRequiredService<PageRegistry>();
                Assert.Equal(Permission.Precheck, registry.Pages.Single(p => p.PageType == typeof(DataCheckPage)).Permission);
                Assert.Equal(Permission.Preview, registry.Pages.Single(p => p.PageType == typeof(MomDataRenderPage)).Permission);
                Assert.Equal(new[] { "Menu_WallList", "Menu_ManualWallCreate", "Menu_ProductionOrders",
                    "Menu_BimRender", "Menu_MomRender", "Menu_DataCheck", "Menu_Users" }, registry.Pages.Select(p => p.MenuKey));
                var create = sp.GetRequiredService<ManualWallCreatePage>();
                var createView = (Station.Wpf.ManualWall.TaskWallFormView)create.FindName("FormView");
                var taskView = new Station.Wpf.ManualWall.TaskWallFormView();
                string Header(Station.Wpf.ManualWall.TaskWallFormView view, string tab) =>
                    (string)((System.Windows.Controls.TabItem)view.FindName(tab)).Header;
                Assert.Equal(Header(taskView, "TopKeyTab"), Header(createView, "BottomKeyTab"));
                Assert.Equal(Header(taskView, "BottomKeyTab"), Header(createView, "TopKeyTab"));
                Assert.NotEqual(Header(createView, "BottomKeyTab"), Header(createView, "TopKeyTab"));
                var form = Assert.IsType<Station.Wpf.ManualWall.TaskWallForm>(create.DataContext);
                Assert.True(form.IsCreating);
                Assert.False(form.IsDirty);
                Assert.StartsWith("MAN-", form.WallId);
                Assert.Throws<InvalidOperationException>(() => form.Build());
                form.WallId = "M1";
                form.WallName = "Test wall";
                form.Length = 3000;
                form.Height = 2400;
                Assert.True(form.IsDirty);
                Assert.Contains("M1_s0", form.JsonPreview);
                Assert.Contains("Test wall", form.JsonPreview);
                Assert.Contains("M1_s0", BimWallData.BimScene.Build(form.JsonPreview));
                form.Floor = 0;
                Assert.Throws<ArgumentException>(() => form.Build());
                form.Floor = 1;
                var existing = new Station.Wpf.ManualWall.TaskWallForm(
                    new ProductionManager.ManualWall.Versions.BimWallEditorV000(), form.Build(), "existing");
                Assert.True(existing.IsEditing);
                Assert.Equal(form.Build(), existing.Build());
                var precheck = sp.GetRequiredService<DataCheckPage>();
                var mom = sp.GetRequiredService<MomDataRenderPage>();
                Assert.NotNull(precheck.DataContext);
                var model = Assert.IsType<WallInspection.Wpf.ViewModels.MomDataRenderViewModel>(mom.DataContext);
                Assert.True(System.IO.File.Exists(model.HtmlFilePath));
                Assert.Null(((Microsoft.Web.WebView2.Wpf.WebView2)mom.FindName("MomWebView")).CoreWebView2);
                done.SetResult();
            }
            catch (Exception ex) { done.TrySetException(ex); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task;
    }
}

