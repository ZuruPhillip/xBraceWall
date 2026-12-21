using ProductionManager.Services;
using Station.Localization;
using Station.Wpf.ManualWall;
using System.Windows;
using System.Windows.Controls;

namespace Station.Wpf.ProjectManagement;

public partial class ManualWallCreatePage : Page
{
    private readonly ManualWallCreationService service;
    private TaskWallForm Form => (TaskWallForm)DataContext;
    private readonly HashSet<ValidationError> errors = [];
    private static string L(string key) => LocalizationService.Instance[key];

    public ManualWallCreatePage(ManualWallCreationService service, IWallCoordinatePreview? preview = null)
    {
        this.service = service;
        InitializeComponent();
        DataContext = new TaskWallForm { PreviewService = preview };
    }

    private async void LoadProjects(object sender, RoutedEventArgs e)
    {
        try
        {
            var current = Form;
            var projects = await service.ListProjectsAsync();
            if (current == Form && !current.Projects.SequenceEqual(projects))
                current.Projects = projects;
        }
        catch (Exception ex) { Status.Text = string.Format(L("Manual_Err_LoadProjects"), ex.GetBaseException().Message); }
    }

    private void InputError(object sender, ValidationErrorEventArgs e)
    {
        if (e.Action == ValidationErrorEventAction.Added) errors.Add(e.Error);
        else errors.Remove(e.Error);
    }

    private void Reset(object sender, RoutedEventArgs e)
    {
        if ((Form.IsDirty || errors.Count > 0) && MessageBox.Show(L("Manual_Msg_SwitchDirty"),
            L("Manual_Btn_Reset"), MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        DataContext = new TaskWallForm { Projects = Form.Projects, PreviewService = Form.PreviewService };
        errors.Clear();
        Status.Text = "";
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (!IsEnabled) return;
        if (errors.Count > 0) { Status.Text = L("Manual_InvalidInput"); return; }
        IsEnabled = false;
        try
        {
            var config = Form.ToConfig();
            var created = await service.CreateAsync(config);
            Status.Text = string.Format(L("Manual_Created"), created.WallCode, created.OrderNo);
            var project = config.ProjectName.Trim();
            DataContext = new TaskWallForm
            {
                PreviewService = Form.PreviewService,
                Projects = Form.Projects.Append(project).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray(),
                Project = project, IsDirty = false
            };
        }
        catch (Exception ex) { Status.Text = ex.GetBaseException().Message; }
        finally { IsEnabled = true; }
    }
}
