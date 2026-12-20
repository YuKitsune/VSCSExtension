using System.Windows.Controls;
using VSCSExtension.ViewModels;

namespace VSCSExtension.Windows;

public partial class CounterView : UserControl
{
    public CounterView(CounterViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }
}
