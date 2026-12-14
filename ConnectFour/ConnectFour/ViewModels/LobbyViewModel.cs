using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using ConnectFour.Network;

namespace ConnectFour.ViewModels
{
    public class LobbyViewModel : ViewModelBase
    {
        private readonly MainViewModel _main;
        private readonly DispatcherTimer _refreshTimer;
        private string _newRoomName = "New Room";

        public ObservableCollection<RoomInfo> Rooms { get; } = new();

        public string NewRoomName
        {
            get => _newRoomName;
            set
            {
                if (_newRoomName != value)
                {
                    _newRoomName = value;
                    OnPropertyChanged();
                }
            }
        }

        public LobbyViewModel(MainViewModel main)
        {
            _main = main;
            _main.GameClient.LobbyUpdated += OnLobbyUpdated;

            //auto refresh
            _refreshTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(3)
            };
            _refreshTimer.Tick += async (_, _) =>
            {
                if (_main.CurrentView == this)
                {
                    await RefreshRooms();
                }
            };
            _refreshTimer.Start();
        }

        private void OnLobbyUpdated(IReadOnlyList<RoomInfo> rooms)
        {
            Dispatcher.UIThread.Post(() =>
            {
                Rooms.Clear();
                foreach (var room in rooms)
                {
                    Rooms.Add(room);
                }
            });
        }

        public async Task RefreshRooms()
        {
            try
            {
                await _main.GameClient.RequestRoomAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error requesting rooms: {ex.Message}");
            }
        }

        public async Task CreateRoom()
        {
            if (string.IsNullOrWhiteSpace(NewRoomName))
            {
                return;
            }

            try
            {
                await _main.GameClient.CreateRoomAsync(NewRoomName.Trim());
                _main.GameVm.ResetBoard();
                _main.GameVm.StatusText = "Čekání na protihráče...";
                _main.NavigateTo(_main.GameVm);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error creating room: {ex.Message}");
            }
        }

        public async Task JoinRoom(object? param)
        {
            int roomId = -1;
            if (param is int id)
            {
                roomId = id;
            }
            else if (param is RoomInfo info)
            {
                roomId = info.Id;
            }
            else if (param is string str && int.TryParse(str, out int parsedId))
            {
                roomId = parsedId;
            }

            if (roomId <= 0)
            {
                return;
            }

            try
            {
                await _main.GameClient.JoinRoomAsync(roomId);
                _main.GameVm.ResetBoard();
                _main.GameVm.StatusText = "Připojování do místnosti...";
                _main.NavigateTo(_main.GameVm);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error joining room: {ex.Message}");
            }
        }

        public async Task Disconnect()
        {
            try
            {
                await _main.GameClient.DisconnectAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disconnecting: {ex.Message}");
            }

            Rooms.Clear();
            _main.NavigateTo(_main.ConnectionVm);
        }
    }
}

