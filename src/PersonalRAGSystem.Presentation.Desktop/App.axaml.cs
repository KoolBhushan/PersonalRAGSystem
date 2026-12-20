using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PersonalRAGSystem.Application;
using PersonalRAGSystem.Infrastructure;
using PersonalRAGSystem.Presentation.Core.Services;
using PersonalRAGSystem.Presentation.Core.ViewModels;
using PersonalRAGSystem.Presentation.Desktop.Services;

namespace PersonalRAGSystem.Presentation.Desktop;

public partial class App : Avalonia.Application
{
    private IHost? _host;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override async void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            _host = Host.CreateDefaultBuilder(desktop.Args ?? [])
                .UseContentRoot(AppContext.BaseDirectory)
                .ConfigureServices((context, services) =>
                {
                    services.AddApplication();
                    services.AddInfrastructure(context.Configuration);

                    services.AddSingleton<IFileDialogService, AvaloniaFileDialogService>();
                    services.AddSingleton<IApplicationRunner, ScopedApplicationRunner>();
                    services.AddSingleton<MainWindowViewModel>();
                    services.AddSingleton<MainWindow>();
                })
                .Build();

            await _host.StartAsync();
            await _host.Services.InitializeDatabaseAsync();

            var mainWindow = _host.Services.GetRequiredService<MainWindow>();
            desktop.MainWindow = mainWindow;

            desktop.ShutdownRequested += async (_, _) =>
            {
                if (_host is not null)
                {
                    await _host.StopAsync();
                    _host.Dispose();
                    _host = null;
                }
            };

            if (mainWindow.DataContext is MainWindowViewModel vm)
            {
                await vm.LoadDocumentsCommand.ExecuteAsync(null);
                await vm.CheckSystemHealthCommand.ExecuteAsync(null);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
