using System.Windows;
using System.Windows.Media;
using PersonalRAGSystem.Application;
using PersonalRAGSystem.Infrastructure;
using PersonalRAGSystem.Desktop;
using PersonalRAGSystem.Presentation.Core.Services;
using PersonalRAGSystem.Presentation.Core.ViewModels;
using PersonalRAGSystem.Presentation.Wpf.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wpf.Ui.Appearance;

namespace PersonalRAGSystem.Presentation.Wpf;

public partial class App : System.Windows.Application
{
    private IHost? _host;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        ApplicationAccentColorManager.Apply(
            Color.FromRgb(108, 114, 255),
            ApplicationTheme.Dark);

        _host = Host.CreateDefaultBuilder(e.Args)
            .UseContentRoot(AppContext.BaseDirectory)
            .ConfigureServices((context, services) =>
            {
                services.AddApplication();
                services.AddInfrastructure(context.Configuration);

                services.AddSingleton<IFileDialogService, WpfFileDialogService>();
                services.AddSingleton<IApplicationRunner, ScopedApplicationRunner>();
                services.AddSingleton<MainWindowViewModel>();
                services.AddSingleton<MainWindow>();
            })
            .Build();

        await _host.StartAsync();
        await _host.Services.InitializeDatabaseAsync();

        var mainWindow = _host.Services.GetRequiredService<MainWindow>();
        mainWindow.Show();

        if (mainWindow.DataContext is MainWindowViewModel vm)
        {
            await vm.LoadDocumentsCommand.ExecuteAsync(null);
            await vm.CheckSystemHealthCommand.ExecuteAsync(null);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            await _host.StopAsync();
            _host.Dispose();
        }

        base.OnExit(e);
    }
}
