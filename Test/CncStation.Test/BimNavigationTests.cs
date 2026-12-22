using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ProductionManager.Services;
using Station.Security;
using Station.Wpf.Bim;
using Station.Wpf.ViewModels;
using System.Windows.Controls;
using Xunit;

namespace CncStation.Test;

public class BimNavigationTests
{
    [Fact]
    public async Task BothHostsUseAllWallsByDefaultAndReuseAuthorizedPreview()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var services = new ServiceCollection();
                services.AddSingleton(new BimWallReader(null!, null!)); // No database queries in this navigation test.
                services.AddSingleton<WorkstationSession>();
                services.AddSingleton<PageRegistry>();
                services.AddSingleton<MainPageViewModel>(sp => new(sp, NullLogger<MainPageViewModel>.Instance,
                    sp.GetRequiredService<WorkstationSession>(), sp.GetRequiredService<PageRegistry>()));
                services.AddBimPreview();
                services.AddStationPage<CncStation.Views.WallListPage>("WallList", Permission.Walls);
                services.AddStationPage<StationWorkPage>("CncWork", Permission.Walls);
                using var sp = services.BuildServiceProvider();
                var session = sp.GetRequiredService<WorkstationSession>();
                var tabs = sp.GetRequiredService<MainPageViewModel>();
                tabs.AddOrActivateTab(nameof(BimDataRenderPage));
                Assert.Empty(tabs.Tabs);
                session.Start(new(1, "viewer", "Viewer", WorkstationRole.ReadOnly, 1, false));
                var list = sp.GetRequiredService<BimWallList>();
                var splice = new Station.Wpf.Bim.StationWorkPage(list);
                Assert.Same(list, splice.Content);
                Assert.Contains(sp.GetRequiredService<PageRegistry>().Pages, p => p.Key == "WallListPage" && p.MenuKey == "Menu_WallList");
                Assert.Contains(sp.GetRequiredService<PageRegistry>().Pages, p => p.Key == "StationWorkPage" && p.MenuKey == "Menu_CncWork");
                Assert.Equal(20, ((ComboBox)list.FindName("Size")).SelectedItem);
                Assert.Null(list.FindName("Open"));
                Assert.True(((RadioButton)list.FindName("All")).IsChecked);
                Assert.False(((RadioButton)list.FindName("Tasks")).IsChecked);
                Page? first = null;
                tabs.AddOrActivateTab(nameof(BimDataRenderPage), p => first = p);
                tabs.AddOrActivateTab(nameof(BimDataRenderPage), p => Assert.Same(first, p));
                var preview = Assert.IsType<BimDataRenderPage>(first);
                Assert.False(((Button)preview.FindName("LoadButton")).IsEnabled);
                Assert.Equal(5, ((StackPanel)preview.FindName("Layers")).Children.OfType<System.Windows.Controls.Primitives.ToggleButton>().Count());
                var match = new BimWallRow(17, "TB006", "04D635FD-4430-9E4C-DFE8-66805449F046_1", "Wall A", 2,
                    "0.0.2", ProductionManager.WallVersionStatus.Released, 1,
                    new DateTime(2026, 12, 16, 10, 43, 0), ProductionManager.ProcessTaskStatus.Ready);
                var choices = (ComboBox)preview.FindName("ProjectChoice");
                ((TextBox)preview.FindName("Wall")).Text = match.WallCode;
                var original = match with { Schema = "0.0.0", Revision = 1, VersionId = 16 };
                var prefixed = match with { Schema = "v0.0.1" };
                choices.ItemsSource = new[] { original, prefixed, match };
                Assert.Null(preview.FindName("DetailStage"));
                var version = (TextBlock)preview.FindName("DetailVersion");
                choices.SelectedItem = original;
                Assert.Equal("v0.0.0", version.Text);
                choices.SelectedItem = prefixed;
                Assert.Equal("v0.0.1", version.Text);
                choices.SelectedItem = match;
                Assert.Equal("v0.0.2", version.Text);
                Assert.True(((Button)preview.FindName("LoadButton")).IsEnabled);
                Assert.Equal(match.WallCode, ((TextBlock)preview.FindName("DetailWallId")).Text);
                Assert.Equal("2026-12-16 10:43", ((TextBlock)preview.FindName("DetailImportTime")).Text);
                Assert.Null(((Microsoft.Web.WebView2.Wpf.WebView2)preview.FindName("Browser")).CoreWebView2);
                Assert.Single(tabs.Tabs);
                var form = new Station.Wpf.ManualWall.TaskWallFormView();
                Assert.NotNull(form.FindName("ColumnGrid"));
                var capture = Environment.GetEnvironmentVariable("XBRACE_BIM_LAYOUT_CAPTURE");
                if (capture != null)
                {
                    // The capture process has no station configuration or local language preference path.
                    foreach (var language in new[] { "zh-CN", "en-US" })
                    {
                        Station.Localization.LocalizationService.Instance.SetCulture(language);
                        preview.Measure(new System.Windows.Size(1344, 700));
                        preview.Arrange(new System.Windows.Rect(0, 0, 1344, 700));
                        preview.UpdateLayout();
                        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1344, 700, 96, 96,
                            System.Windows.Media.PixelFormats.Pbgra32);
                        bitmap.Render(preview);
                        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                        using var output = System.IO.File.Create(System.IO.Path.Combine(capture, language + ".png"));
                        png.Save(output);
                    }
                }
                done.SetResult();
            }
            catch (Exception e) { done.TrySetException(e); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task;
    }
}
