using Avalonia.Threading;
using System;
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
    private ViewModelBase _currentView;
    private string _statusBanner = string.Empty;
    private bool _isErrorBanner;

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

    public string StatusBanner
    {
        get => _statusBanner;
        set
        {
            if (_statusBanner != value)
            {
                _statusBanner = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasStatusBanner));
            }
        }
    }

    public bool IsErrorBanner
    {
        get => _isErrorBanner;
        set
        {
            if (_isErrorBanner != value)
            {
                _isErrorBanner = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusBannerBackground));
            }
        }
    }

    public string StatusBannerBackground => IsErrorBanner ? "#DC2626" : "#D97706";

    public bool HasStatusBanner => !string.IsNullOrEmpty(StatusBanner);

    public void DismissStatusBanner()
    {
        StatusBanner = string.Empty;
        IsErrorBanner = false;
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
            Console.WriteLine($"Connection error occurred: {error}");
            Dispatcher.UIThread.Post(() =>
            {
                IsErrorBanner = true;
                StatusBanner = error;
            });
        };

        GameClient.ServerReconnecting += (msg) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                GameVm.SetServerReconnecting(true);
                IsErrorBanner = false;
                StatusBanner = msg;
            });
        };

        GameClient.ServerReconnected += (_) =>
        {
            Dispatcher.UIThread.Post(async () =>
            {
                GameVm.SetServerReconnecting(false);
                IsErrorBanner = false;
                StatusBanner = string.Empty;
                if (CurrentView == LobbyVm)
                {
                    await LobbyVm.RefreshRooms();
                }
            });
        };

        GameClient.ServerDisconnected += (msg) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                GameVm.SetServerReconnecting(false);
                GameVm.ResetBoard();
                LobbyVm.Rooms.Clear();
                NavigateTo(ConnectionVm);
                IsErrorBanner = true;
                StatusBanner = msg;
            });
        };

        GameClient.ReturnedToLobby += () =>
        {
            Dispatcher.UIThread.Post(async () =>
            {
                if (CurrentView == GameVm)
                {
                    GameVm.ResetBoard();
                    NavigateTo(LobbyVm);
                    await LobbyVm.RefreshRooms();
                }
            });
        };
    }

    public void NavigateTo(ViewModelBase target)
    {
        CurrentView = target;
    }
}
