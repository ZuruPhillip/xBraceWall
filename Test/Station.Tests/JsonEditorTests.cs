using System.Text.Json;
using System.Windows.Controls;
using Station.Wpf.JsonEditor;
using Xunit;

namespace Station.Tests;

public class JsonEditorTests
{
    [Fact]
    public void ModuleCanEditAndExportWithoutCncServices()
    {
        var editor = new JsonEditorViewModel(key => key == "speed" ? "速度" : key);
        editor.LoadDocument("""{"speed":1,"axes":["X"]}""");
        Assert.False(editor.HasChanges);
        editor.SearchText = "速度";
        editor.SearchCommand.Execute(null);
        Assert.Equal(1, editor.MatchCount);
        var speed = Assert.Single(editor.TreeNodes.Single().Children!, n => n.IsMatched);
        editor.SelectedNode = speed;
        speed.EditValue = "12";
        editor.ConfirmEditCommand.Execute(null);
        Assert.True(editor.HasChanges);
        Assert.True(editor.TryGetDocument(out var json));
        using var document = JsonDocument.Parse(json);
        Assert.Equal(12, document.RootElement.GetProperty("speed").GetInt32());

        editor.LoadDocument("[1,2]");
        Assert.Null(editor.SelectedNode);
        Assert.Equal(0, editor.MatchCount);
        editor.SelectedNode = editor.TreeNodes.Single().Children![0];
        editor.DeleteNodeCommand.Execute(null);
        Assert.True(editor.TryGetDocument(out json));
        using var array = JsonDocument.Parse(json);
        Assert.Equal(2, Assert.Single(array.RootElement.EnumerateArray()).GetInt32());
        editor.FormattedJsonText = "{\n!";
        Assert.False(editor.TryGetDocument(out json));
        Assert.Empty(json);
        Assert.True(editor.HasError);
        Assert.Equal(2, editor.ErrorLine);
    }

    [Fact]
    public async Task ControlLoadsInIndependentWpfHost()
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var model = new JsonEditorViewModel();
                model.LoadDocument("""{"module":"splice"}""");
                var view = new JsonEditorControl { DataContext = model };
                view.Measure(new System.Windows.Size(900, 600));
                view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Assert.Single(((TreeView)view.FindName("JsonTreeView")).Items);
                Assert.Equal(model.FormattedJsonText, ((TextBox)view.FindName("JsonTextBox")).Text);
                done.SetResult();
            }
            catch (Exception ex) { done.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await done.Task;
    }
}
