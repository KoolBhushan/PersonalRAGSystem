using PersonalRAGSystem.Presentation.Core.ViewModels;
using Wpf.Ui.Controls;

namespace PersonalRAGSystem.Desktop;

public partial class MainWindow : FluentWindow
{
    public MainWindow(MainWindowViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
