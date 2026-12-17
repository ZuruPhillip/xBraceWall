using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using System.Windows;
using System.Windows.Threading;
using Station.EntityFrameworkCore;
using Station.Extensions;
using Station.Localization;
using Station.Security;
using Station.Wpf.ViewModels;
using Station.Wpf.Views;

namespace Station.Wpf;

public sealed class StationRuntime
{
    private readonly Application _app;
    private readonly IHost _host;

    private StationRuntime(Application app, IHost host)
    {
        _app = app;
        _host = host;
    }

    public static StationRuntime Create<TDbContext>(Application app, StationOptions options,
        Action<IServiceCollection> configureStation) where TDbContext : StationDbContext
    {
        return Create<TDbContext>(app, options, (services, _) => configureStation(services));
    }

    public static StationRuntime Create<TDbContext>(Application app, StationOptions options,
        Action<IServiceCollection, IConfiguration> configureStation, bool projectOnly = false) where TDbContext : StationDbContext
    {
        RegisterGlobalExceptionHandlers(app);
        var environment = StationEnvironment.Current;
        var host = Host.CreateDefaultBuilder()
            .UseEnvironment(environment.Name)
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureAppConfiguration((context, config) =>
            {
                config.SetBasePath(AppContext.BaseDirectory)
                      .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
                      .AddJsonFile($"appsettings.{context.HostingEnvironment.EnvironmentName}.json",
                                   optional: false, reloadOnChange: false)
                      .AddJsonFile(options.LocalConfigurationPath, optional: true, reloadOnChange: false)
                      .AddEnvironmentVariables();
            })
            .UseSerilog((context, services, config) =>
            {
                // 日志级别与配置从 appsettings.json 的 Serilog 节点读取；
                // 缺省时给出合理默认，Async 包裹避免阻塞。
                config
                    .ReadFrom.Configuration(context.Configuration)
                    .Enrich.FromLogContext()
                    .WriteTo.Async(a => a.Console(
                        outputTemplate:
                        "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj}{NewLine}{Exception}"))
                    .WriteTo.Async(a => a.File(
                        "logs/log-.txt",
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: 30,
                        fileSizeLimitBytes: 50 * 1024 * 1024,
                        rollOnFileSizeLimit: true,
                        outputTemplate:
                        "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level}] {Message}{NewLine}{Exception}"));
            })
            .ConfigureServices((context, services) =>
            {
                environment.Validate(context.Configuration.GetConnectionString("Default"));
                options = options with { EnvironmentInfo = environment, Code = context.Configuration["Station:Code"]
                    ?? throw new InvalidOperationException("缺少 Station:Code") };
                services.AddXBraceStation<TDbContext>(context.Configuration, options);
                services.AddTransient<LoginWindow>();
                services.AddTransient<MainPage>();
                services.AddTransient<SettingPageViewModel>();
                services.AddTransient<OpcNodeConfigViewModel>();
                services.AddTransient<MainWindow>();
                services.AddScoped<MainPageViewModel>();
                if (projectOnly)
                    services.AddScoped(sp => new MainViewModel(sp.GetRequiredService<MainPageViewModel>(),
                        sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<MainViewModel>>(), null,
                        sp.GetRequiredService<WorkstationSession>(), sp.GetRequiredService<PageRegistry>()));
                else services.AddScoped<MainViewModel>();
                configureStation(services, context.Configuration);
                if (!projectOnly) services.AddSharedStationPages();
                else services.AddScoped<ProjectManagement.ProjectWindow>();
            })
            .Build();
        return new StationRuntime(app, host);
    }

    public async Task StartAsync(string[] args, Func<IServiceProvider, string[], Task<bool>>? onLogin = null)
    {
        try
        {
            // 加载上次保存的语言偏好
            LocalizationService.Instance.LoadSavedLanguage();

            // 启动 Host（会执行 DatabaseInitializerHostedService.StartAsync）
            await _host.StartAsync();

            _app.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var accounts = _host.Services.GetRequiredService<WorkstationAccounts>();
            await accounts.VerifySchemaAsync();
            if (args.SequenceEqual(new[] { "--bootstrap-admin" }))
            {
                var bootstrap = _host.Services.GetRequiredService<LoginWindow>();
                bootstrap.EnableBootstrap();
                _app.Shutdown(bootstrap.ShowDialog() == true ? 0 : 1);
                return;
            }

            while (true)
            {
                var login = _host.Services.GetRequiredService<LoginWindow>();
                login.Title += $" [{StationEnvironment.Current.Name}]";
                _app.MainWindow = login;
                if (login.ShowDialog() != true || login.Identity is not { } identity)
                    break;

                await using var scope = _host.Services.CreateAsyncScope();
                var session = scope.ServiceProvider.GetRequiredService<WorkstationSession>();
                session.Start(identity);
                if (onLogin != null && await onLogin(scope.ServiceProvider, args))
                {
                    session.End();
                    break;
                }
                var mainWindow = (MainWindow?)scope.ServiceProvider.GetService<ProjectManagement.ProjectWindow>()
                    ?? scope.ServiceProvider.GetRequiredService<MainWindow>();
                mainWindow.Title += $" [{StationEnvironment.Current.Name}]";
                _app.MainWindow = mainWindow;
                try
                {
                    mainWindow.ShowDialog();
                }
                finally
                {
                    session.End();
                }

                if (!mainWindow.ReturnToLogin) break;
            }

            _app.Shutdown();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "应用启动失败");
            MessageBox.Show(
                "应用启动失败：无法连接数据库或初始化数据表。\n\n" +
                $"{ex.GetBaseException().Message}\n\n" +
                "请确认数据库服务可访问后重新启动应用，详细日志见程序目录下的 logs 文件夹。",
                "启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
            _app.Shutdown(1);
        }
    }

    public async Task StopAsync()
    {
        try
        {
            // StopAsync 停止 HostedService；DisposeAsync 释放容器单例（含 OPC 会话）。
            await _host.StopAsync(TimeSpan.FromSeconds(5));
            await ((IAsyncDisposable)_host).DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "应用退出时释放 Host 异常");
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    // ══════════════════════════════════════════
    //  全局异常处理
    // ══════════════════════════════════════════
    private static void RegisterGlobalExceptionHandlers(Application app)
    {
        // UI 线程未处理异常
        app.DispatcherUnhandledException += OnDispatcherUnhandledException;

        // 非 UI 线程未处理异常（通常无法恢复）
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            Log.Fatal(args.ExceptionObject as Exception, "非 UI 线程未处理异常");

        // 未观测的 Task 异常（OPC 的 fire-and-forget 重连/KeepAlive 尤其相关）
        TaskScheduler.UnobservedTaskException += (s, args) =>
        {
            Log.Error(args.Exception, "未观测的 Task 异常");
            args.SetObserved();
        };
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "UI 线程未处理异常");
        MessageBox.Show(
            $"发生错误：\n{e.Exception.Message}",
            "错误", MessageBoxButton.OK, MessageBoxImage.Warning);
        e.Handled = true;  // 阻止应用崩溃（视业务需要可移除）
    }
}
