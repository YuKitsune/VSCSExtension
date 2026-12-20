using System.Windows.Controls;
using MyExtension.ViewModels;

namespace MyExtension.Windows;

public partial class CounterView : UserControl
{
    public CounterView(CounterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
