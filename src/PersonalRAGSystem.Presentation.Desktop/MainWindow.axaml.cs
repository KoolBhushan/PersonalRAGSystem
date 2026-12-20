using Avalonia.Controls;
using PersonalRAGSystem.Presentation.Core.ViewModels;

namespace PersonalRAGSystem.Presentation.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }
}
