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
            bool isConnected = await _main.GameClient.ConnectAsync(Host, int.Parse(Port), Nickname);
            if (isConnected)
            {
                _main.NavigateTo(_main.LobbyVm);
                await _main.LobbyVm.RefreshRooms();
            }
            else
            {
                Console.WriteLine("Failed to connect to the server.");
            }
        }
    }
}
