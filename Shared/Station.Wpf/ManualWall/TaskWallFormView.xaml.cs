using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BimWallData.Coordinates;
using Station.Localization;

namespace Station.Wpf.ManualWall;

public interface IWallCoordinatePreview : ProductionManager.Services.IRevisionModelBuilder
{
    void Show(Window owner, string json);
}

public partial class TaskWallFormView : System.Windows.Controls.UserControl
{
    private readonly HashSet<ValidationError> errors = [];
    public TaskWallFormView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => errors.Clear();
        Validation.AddErrorHandler(this, (_, e) =>
        {
            if (e.Action == ValidationErrorEventAction.Added) errors.Add(e.Error);
            else errors.Remove(e.Error);
        });
    }

    public void EnsureValidInput()
    {
        if (errors.Count > 0) throw new InvalidOperationException(LocalizationService.Instance["Manual_InvalidInput"]);
    }
    private TaskWallForm Form => (TaskWallForm)DataContext;
    private static string L(string key) => LocalizationService.Instance["Coord_" + key];

    private void ChooseDrawing(object sender, RoutedEventArgs e) => Switch(CoordinateSystem.Drawing);
    private void ChooseOriginal(object sender, RoutedEventArgs e) => Switch(CoordinateSystem.Original);

    private void Switch(CoordinateSystem mode)
    {
        try { EnsureValidInput(); Form.SwitchMode(mode); }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message); }
        finally { Form.RefreshMode(); }
    }

    private void Preview(object sender, RoutedEventArgs e)
    {
        try { EnsureValidInput(); Form.PreviewService?.Show(Window.GetWindow(this), Form.Build()); }
        catch (Exception ex) { MessageBox.Show(ex.GetBaseException().Message); }
    }

    private void Diagram(object sender, RoutedEventArgs e)
    {
        var panel = new StackPanel { Margin = new Thickness(20) };
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (bool drawing in new[] {false, true})
        {
            var canvas = new Canvas { Width = 250, Height = 175, Margin = new Thickness(12) };
            void Label(string text, double x, double y, Brush? color = null)
            {
                var label = new TextBlock { Text = text, Foreground = color ?? Brushes.Black };
                Canvas.SetLeft(label, x); Canvas.SetTop(label, y); canvas.Children.Add(label);
            }
            Label(L(drawing ? "Drawing" : "Original"), 20, 0);
            canvas.Children.Add(new Border { Margin = new Thickness(20,30,0,0), Width=200, Height=120,
                BorderBrush=Brushes.SlateGray, BorderThickness=new Thickness(1) });
            Label("●", drawing ? 55 : 175, drawing ? 42 : 122, Brushes.DodgerBlue);
            Label("↑ Z", 0, 24); Label("O", 5, 142); Label("X →", 205, 151);
            pair.Children.Add(canvas);
        }
        panel.Children.Add(pair);
        panel.Children.Add(new TextBlock { Text=L("Axes"), MaxWidth=540, TextWrapping=TextWrapping.Wrap });
        new Window { Title=L("Diagram"), Owner=Window.GetWindow(this), Content=panel,
            WindowStartupLocation=WindowStartupLocation.CenterOwner, SizeToContent=SizeToContent.WidthAndHeight }.ShowDialog();
    }
}
