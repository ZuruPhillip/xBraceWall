using Station.Security;
using Station.Wpf.ViewModels;
using Station.Wpf.Views;

namespace Station.Wpf.ProjectManagement;

// Share the workstation layout and account controls. The project host supplies a view model without OPC.
public sealed class ProjectWindow(MainViewModel shell, MainPage workspace, WorkstationSession session)
    : MainWindow(shell, workspace, session)
{
}
