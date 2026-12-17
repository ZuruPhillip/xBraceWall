using CommunityToolkit.Mvvm.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;

namespace Station.Wpf.ProjectManagement;

public sealed class PageCheck : ObservableObject
{
    private bool _value;
    public bool Value { get => _value; set => SetProperty(ref _value, value); }
}

public interface ICheckableRow { PageCheck Check { get; } }

// Owns the selection for one result page. It is separate from the focused grid row.
internal sealed class PageChecks
{
    private readonly CheckBox header = new() { ToolTip = "全选当前页" };
    private ICheckableRow[] rows = [];
    public PageChecks(DataGrid grid)
    {
        AutomationProperties.SetName(header, "全选当前页");
        var column = new DataGridTemplateColumn { Header = header, Width = 42, CanUserSort = false, CanUserReorder = false };
        column.CellTemplate = (DataTemplate)System.Windows.Markup.XamlReader.Parse("""
            <DataTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation">
                <CheckBox HorizontalAlignment="Center" VerticalAlignment="Center" AutomationProperties.Name="选择此行"
                          IsChecked="{Binding Check.Value, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}"/>
            </DataTemplate>
            """);
        grid.Columns.Insert(0, column);
        header.IsEnabled = false;
        header.Click += (_, _) =>
        {
            var value = rows.Any(r => !r.Check.Value);
            updating = true;
            try { foreach (var row in rows) row.Check.Value = value; }
            finally { updating = false; Update(); }
        };
    }

    private bool updating;
    public void Reset(IEnumerable<ICheckableRow> next)
    {
        foreach (var row in rows) row.Check.PropertyChanged -= Changed;
        rows = next.ToArray();
        foreach (var row in rows) { row.Check.Value = false; row.Check.PropertyChanged += Changed; }
        Update();
    }
    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args) { if (!updating) Update(); }
    private void Update()
    {
        header.IsEnabled = rows.Length > 0;
        var count = rows.Count(r => r.Check.Value);
        header.IsChecked = count == 0 ? false : count == rows.Length ? true : null;
    }
}
