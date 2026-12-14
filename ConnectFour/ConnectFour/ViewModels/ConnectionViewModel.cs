using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ConnectFour.ViewModels
{
    public class ConnectionViewModel : ViewModelBase
    {
        private readonly MainViewModel _main;

        public ConnectionViewModel(MainViewModel main)
        {
            _main = main;
        }
        public string Host { get; set; } = "172.25.241.56";
        public string Port { get; set; } = "10000";
        public string Nickname { get; set; } = "Player";


        public async Task Connect()
        {
            if (!int.TryParse(Port?.Trim(), out int port) || port < 1 || port > 65535)
            {
                _main.StatusBanner = "Neplatný port (1–65535).";
                return;
            }

            Nickname = Nickname?.Trim() ?? string.Empty;
            _main.StatusBanner = string.Empty;

            bool isConnected = await _main.GameClient.ConnectAsync(Host, port, Nickname);
            if (isConnected)
            {
                string state = _main.GameClient.LastConnectedState;
                if (state == "IN_GAME" || state == "IN_ROOM")
                {
                    if (_main.CurrentView == this)
                    {
                        _main.GameVm.StatusText = "Obnovování hry...";
                        _main.NavigateTo(_main.GameVm);
                    }
                }
                else if (_main.CurrentView == this)
                {
                    _main.NavigateTo(_main.LobbyVm);
                    await _main.LobbyVm.RefreshRooms();
                }
            }
            else
            {
                Console.WriteLine("Failed to connect to the server.");
            }
        }
    }
}
