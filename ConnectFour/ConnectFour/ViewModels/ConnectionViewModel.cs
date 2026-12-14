using System;
using System.Globalization;
using System.Threading.Tasks;

namespace ConnectFour.ViewModels
{
    public class ConnectionViewModel : ViewModelBase
    {
        public const int MaxHostLength = 253;
        public const int MaxNicknameLength = 24;

        private readonly MainViewModel _main;
        private string _host = "172.25.241.56";
        private string _port = "10000";
        private string _nickname = "Player";
        private bool _isConnecting;

        public ConnectionViewModel(MainViewModel main)
        {
            _main = main;
        }

        public string Host
        {
            get => _host;
            set
            {
                if (_host != value)
                {
                    _host = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Port
        {
            get => _port;
            set
            {
                if (_port != value)
                {
                    _port = value;
                    OnPropertyChanged();
                }
            }
        }

        public string Nickname
        {
            get => _nickname;
            set
            {
                if (_nickname != value)
                {
                    _nickname = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsConnecting
        {
            get => _isConnecting;
            private set
            {
                if (_isConnecting != value)
                {
                    _isConnecting = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(CanConnect));
                }
            }
        }

        public bool CanConnect => !IsConnecting;

        public static bool ContainsForbiddenProtocolChars(string value)
        {
            foreach (char c in value)
            {
                if (char.IsControl(c) || c == '|' || c == ':' || c == ',')
                {
                    return true;
                }
            }
            return false;
        }

        private bool ValidateInputs(out string host, out int port, out string nickname)
        {
            host = (Host ?? string.Empty).Trim();
            nickname = (Nickname ?? string.Empty).Trim();
            port = 0;

            if (string.IsNullOrEmpty(host) || host.Length > MaxHostLength)
            {
                ShowValidationError("Zadejte platnou IP adresu nebo hostname serveru.");
                return false;
            }

            foreach (char c in host)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                {
                    ShowValidationError("Adresa serveru nesmí obsahovat mezery ani řídicí znaky.");
                    return false;
                }
            }

            if (!int.TryParse((Port ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port < 1 || port > 65535)
            {
                ShowValidationError("Neplatný port (zadejte číslo 1–65535).");
                return false;
            }

            if (string.IsNullOrEmpty(nickname))
            {
                ShowValidationError("Přezdívka nesmí být prázdná.");
                return false;
            }

            if (nickname.Length > MaxNicknameLength)
            {
                ShowValidationError($"Přezdívka může mít maximálně {MaxNicknameLength} znaků.");
                return false;
            }

            if (ContainsForbiddenProtocolChars(nickname))
            {
                ShowValidationError("Přezdívka nesmí obsahovat znaky '|', ':', ',' ani řídicí znaky.");
                return false;
            }

            Host = host;
            Port = port.ToString(CultureInfo.InvariantCulture);
            Nickname = nickname;
            return true;
        }

        private void ShowValidationError(string message)
        {
            _main.Logger.Warning("Validation", $"Connection input rejected: {message}");
            _main.IsErrorBanner = true;
            _main.StatusBanner = message;
        }

        public async Task Connect()
        {
            if (IsConnecting)
            {
                return;
            }

            if (!ValidateInputs(out string host, out int port, out string nickname))
            {
                return;
            }

            _main.DismissStatusBanner();
            IsConnecting = true;

            try
            {
                bool isConnected = await _main.GameClient.ConnectAsync(host, port, nickname);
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
                    _main.Logger.Warning("UI", $"Failed to connect to {host}:{port} as '{nickname}'.");
                }
            }
            finally
            {
                IsConnecting = false;
            }
        }
    }
}
