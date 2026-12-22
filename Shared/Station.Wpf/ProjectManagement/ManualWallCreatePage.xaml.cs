using ProductionManager.Services;
using ProductionManager.ManualWall.Versions;
using Station.Localization;
using Station.Wpf.ManualWall;
using System.Windows;
using System.Windows.Controls;

namespace Station.Wpf.ProjectManagement;

public partial class ManualWallCreatePage : Page
{
    private readonly ManualWallCreationService service;
    private readonly PendingWallEditService edits;
    private readonly BimWallEditorRegistry editors;
    private Action<long, string>? showWall;
    private PendingWallDocument? document;
    private TaskWallForm Form => (TaskWallForm)DataContext;
    private readonly HashSet<ValidationError> errors = [];
    private static string L(string key) => LocalizationService.Instance[key];

    public ManualWallCreatePage(ManualWallCreationService service, PendingWallEditService edits, BimWallEditorRegistry editors,
        IWallCoordinatePreview? preview = null)
    {
        this.service = service;
        this.edits = edits;
        this.editors = editors;
        InitializeComponent();
        var header = HeaderedContentControl.HeaderProperty;
        var bottomTitle = FormView.BottomKeyTab.GetBindingExpression(header)!.ParentBinding;
        var topTitle = FormView.TopKeyTab.GetBindingExpression(header)!.ParentBinding;
        FormView.BottomKeyTab.SetBinding(header, topTitle);
        FormView.TopKeyTab.SetBinding(header, bottomTitle);
        DataContext = new TaskWallForm { PreviewService = preview };
    }

    internal async Task OpenPendingAsync(long versionId, Action<long, string> returnToWall)
    {
        if (!IsEnabled || !CanDiscard()) return;
        IsEnabled = false;
        try
        {
            var wall = await edits.OpenAsync(versionId);
            var editor = editors.Resolve(wall.Schema) ?? throw new NotSupportedException(string.Format(L("Manual_Err_VersionUnsupportedEdit"), wall.Schema));
            var form = new TaskWallForm(editor, wall.Json, wall.Project, wall) { PreviewService = Form.PreviewService, Projects = Form.Projects };
            DataContext = form;
            document = wall;
            showWall = returnToWall;
            errors.Clear();
            Status.Text = $"{L("Manual_Tag_Editing")} · {wall.Project} / {wall.WallCode}";
        }
        catch (Exception ex) { Status.Text = ex.GetBaseException().Message; }
        finally { IsEnabled = true; }
    }

    private bool CanDiscard() => (!Form.IsDirty && errors.Count == 0) || MessageBox.Show(L("Manual_Msg_SwitchDirty"),
        L("Manual_Tag_Editing"), MessageBoxButton.YesNo) == MessageBoxResult.Yes;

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
        if (!CanDiscard()) return;
        if (document is {} wall) { ReturnToList(wall, false); return; }
        DataContext = new TaskWallForm { Projects = Form.Projects, PreviewService = Form.PreviewService };
        errors.Clear();
        Status.Text = "";
    }

    private void ReturnToList(PendingWallDocument wall, bool saved)
    {
        document = null;
        DataContext = new TaskWallForm { Projects = Form.Projects, PreviewService = Form.PreviewService };
        errors.Clear();
        Status.Text = "";
        var navigate = showWall;
        showWall = null;
        navigate?.Invoke(wall.VersionId, saved ? string.Format(L("Manual_Status_Saved"), wall.WallCode) : "");
    }

    private async void Save(object sender, RoutedEventArgs e)
    {
        if (!IsEnabled) return;
        if (errors.Count > 0) { Status.Text = L("Manual_InvalidInput"); return; }
        IsEnabled = false;
        try
        {
            if (document is {} wall)
            {
                await edits.SaveAsync(wall, Form.Build(), Form.WallName, Form.Floor);
                ReturnToList(wall, true);
                return;
            }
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
