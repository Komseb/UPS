using CommunityToolkit.Mvvm.ComponentModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ConnectFour.ViewModels;

public class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
public partial class MainViewModel : ViewModelBase
{
    ViewModelBase _currentView;

    public ViewModelBase CurrentView
    {
        get => _currentView;
        set
        {
            if (_currentView != value)
            {
                _currentView = value;
                OnPropertyChanged();
            }
        }
    }

    public IGameClient GameClient { get; }
    public ConnectionViewModel ConnectionVm { get; }
    public LobbyViewModel LobbyVm { get; }
    public GameViewModel GameVm { get; }

    public MainViewModel()
    {
        GameClient = new GameClient();
        ConnectionVm = new ConnectionViewModel(this);
        LobbyVm = new LobbyViewModel(this);
        GameVm = new GameViewModel(this);
        _currentView = ConnectionVm;

        GameClient.ConnectionErrorOccurred += (error) =>
        {
            // Handle connection errors, e.g., show a message to the user
            // For simplicity, we just navigate back to the connection view
            Console.WriteLine($"Connection error occurred: {error}");
        };
    }

    public void NavigateTo(ViewModelBase target)
    {
        CurrentView = target;
    }
}
