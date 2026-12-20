using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MediatR;
using VSCSExtension.Core.Contracts;
using VatSysExtensions.Core;

namespace VSCSExtension.ViewModels;

public partial class CounterViewModel : ObservableObject
{
    readonly IMediator _mediator;
    readonly IErrorWindow _errorWindow;

    [ObservableProperty] int _count;

    public CounterViewModel(IMediator mediator, IErrorWindow errorWindow)
    {
        _mediator = mediator;
        _errorWindow = errorWindow;

        // The window can open after the counter changes. So get the current value.
        _ = LoadCount();
    }

    async Task LoadCount()
    {
        try
        {
            Count = await _mediator.Send(new GetCounterRequest());
        }
        catch (Exception ex)
        {
            _errorWindow.Show($"Cannot get the value of the counter: {ex.Message}");
        }
    }

    // The command runs on the UI thread, and the await continues on the UI thread. So you can change Count here.
    [RelayCommand]
    async Task Increment()
    {
        try
        {
            Count = await _mediator.Send(new IncrementCounterRequest());
        }
        catch (Exception ex)
        {
            _errorWindow.Show($"Cannot increment the counter: {ex.Message}");
        }
    }
}
