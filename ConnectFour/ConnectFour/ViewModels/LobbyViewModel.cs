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
        public const int MaxRoomNameLength = 32;

        private readonly MainViewModel _main;
        private string _newRoomName = "New Room";
        private bool _isBusy;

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

        public bool IsBusy
        {
            get => _isBusy;
            private set
            {
                if (_isBusy != value)
                {
                    _isBusy = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CanInteract));
                }
            }
        }

        public bool CanInteract => !IsBusy;

        public LobbyViewModel(MainViewModel main)
        {
            _main = main;
            _main.GameClient.LobbyUpdated += OnLobbyUpdated;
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
                _main.Logger.Error("Lobby", "Error requesting rooms.", ex);
            }
        }

        public async Task CreateRoom()
        {
            if (IsBusy)
            {
                return;
            }

            string roomName = (NewRoomName ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(roomName))
            {
                _main.IsErrorBanner = true;
                _main.StatusBanner = "Název místnosti nesmí být prázdný.";
                return;
            }

            if (roomName.Length > MaxRoomNameLength)
            {
                _main.IsErrorBanner = true;
                _main.StatusBanner = $"Název místnosti může mít maximálně {MaxRoomNameLength} znaků.";
                return;
            }

            if (ConnectionViewModel.ContainsForbiddenProtocolChars(roomName))
            {
                _main.IsErrorBanner = true;
                _main.StatusBanner = "Název místnosti nesmí obsahovat znaky '|', ':', ',' ani řídicí znaky.";
                return;
            }

            NewRoomName = roomName;
            _main.DismissStatusBanner();
            IsBusy = true;

            try
            {
                // Reset desky před odesláním požadavku, aby případný okamžitý GAME_START nebyl přepsán
                _main.GameVm.ResetBoard();
                bool created = await _main.GameClient.CreateRoomAsync(roomName);
                if (created)
                {
                    if (!_main.GameVm.IsInActiveGame)
                    {
                        _main.GameVm.StatusText = "Čekání na protihráče...";
                    }
                    _main.NavigateTo(_main.GameVm);
                }
            }
            catch (Exception ex)
            {
                _main.Logger.Error("Lobby", $"Error creating room '{roomName}'.", ex);
                _main.IsErrorBanner = true;
                _main.StatusBanner = $"Nepodařilo se vytvořit místnost: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        }

        public async Task JoinRoom(object? param)
        {
            if (IsBusy)
            {
                return;
            }

            int roomId = -1;
            if (param is int id)
            {
                roomId = id;
            }
            else if (param is RoomInfo info)
            {
                if (!info.CanJoin)
                {
                    _main.IsErrorBanner = true;
                    _main.StatusBanner = "Místnost je již plná.";
                    return;
                }
                roomId = info.Id;
            }
            else if (param is string str && int.TryParse(str, out int parsedId))
            {
                roomId = parsedId;
            }

            if (roomId <= 0)
            {
                _main.IsErrorBanner = true;
                _main.StatusBanner = "Neplatné ID místnosti.";
                return;
            }

            _main.DismissStatusBanner();
            IsBusy = true;

            try
            {
                // Reset desky před odesláním požadavku, aby případný okamžitý GAME_START nebyl přepsán
                _main.GameVm.ResetBoard();
                bool joined = await _main.GameClient.JoinRoomAsync(roomId);
                if (joined)
                {
                    if (!_main.GameVm.IsInActiveGame)
                    {
                        _main.GameVm.StatusText = "Připojeno do místnosti, čekání na zahájení hry...";
                    }
                    _main.NavigateTo(_main.GameVm);
                }
                else
                {
                    await RefreshRooms();
                }
            }
            catch (Exception ex)
            {
                _main.Logger.Error("Lobby", $"Error joining room #{roomId}.", ex);
                _main.IsErrorBanner = true;
                _main.StatusBanner = $"Nepodařilo se vstoupit do místnosti: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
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
                _main.Logger.Error("Lobby", "Error disconnecting from server.", ex);
            }

            Rooms.Clear();
            _main.DismissStatusBanner();
            _main.NavigateTo(_main.ConnectionVm);
        }
    }
}

