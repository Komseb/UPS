using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia.Threading;
using ConnectFour.Network;

namespace ConnectFour.ViewModels
{
    public class CellViewModel : ViewModelBase
    {
        private int _value; // 0 = prázdné, 1 = hráč 1 (červená), 2 = hráč 2 (žlutá)

        public int Value
        {
            get => _value;
            set
            {
                if (_value != value)
                {
                    _value = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(Brush));
                }
            }
        }

        public string Brush => Value switch
        {
            1 => "#E74C3C", // Červený žeton
            2 => "#F1C40F", // Žlutý žeton
            _ => "#0E1626"  // Prázdný slot na desce
        };
    }

    public class GameViewModel : ViewModelBase
    {
        public const int Rows = 6;
        public const int Columns = 7;

        private readonly MainViewModel _main;
        private string _statusText = "Čekání na protihráče...";
        private bool _canDrop = false;
        private bool _isGameOver = false;
        private string _opponentNickname = string.Empty;
        private string _startingPlayerNickname = string.Empty;

        public ObservableCollection<CellViewModel> BoardCells { get; } = new();

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool CanDrop
        {
            get => _canDrop;
            set
            {
                if (_canDrop != value)
                {
                    _canDrop = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsGameOver
        {
            get => _isGameOver;
            set
            {
                if (_isGameOver != value)
                {
                    _isGameOver = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(LeaveButtonText));
                }
            }
        }

        public string LeaveButtonText => IsGameOver ? "Zpět do lobby" : "Opustit hru";

        public string OpponentNickname
        {
            get => _opponentNickname;
            set
            {
                if (_opponentNickname != value)
                {
                    _opponentNickname = value;
                    OnPropertyChanged();
                }
            }
        }

        public GameViewModel(MainViewModel main)
        {
            _main = main;

            // Inicializace 42 buněk desky (6 řádků x 7 sloupců)
            for (int i = 0; i < Rows * Columns; i++)
            {
                BoardCells.Add(new CellViewModel());
            }

            // Registrace odběru síťových událostí klienta
            _main.GameClient.GameStarted += OnGameStarted;
            _main.GameClient.BoardUpdated += OnBoardUpdated;
            _main.GameClient.GameOverReceived += OnGameOverReceived;
        }

        public void ResetBoard()
        {
            foreach (var cell in BoardCells)
            {
                cell.Value = 0;
            }

            CanDrop = false;
            IsGameOver = false;
            OpponentNickname = string.Empty;
            _startingPlayerNickname = string.Empty;
        }

        private void OnGameStarted(GameStartInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ResetBoard();
                OpponentNickname = info.OpponentNickname;
                _startingPlayerNickname = info.StartingPlayerNickname;

                string myNick = _main.ConnectionVm.Nickname;
                bool isMyTurn = (info.StartingPlayerNickname == myNick);
                CanDrop = isMyTurn;

                string myColor = isMyTurn ? "Červená (X)" : "Žlutá (O)";
                string opponentColor = isMyTurn ? "Žlutá (O)" : "Červená (X)";

                if (isMyTurn)
                {
                    StatusText = $"Zápas zahájen proti {OpponentNickname} ({opponentColor}). Jste na tahu! ({myColor})";
                }
                else
                {
                    StatusText = $"Zápas zahájen proti {OpponentNickname} ({opponentColor}). Na tahu je soupeř ({opponentColor})...";
                }
            });
        }

        private void OnBoardUpdated(BoardUpdateInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                int cellIndex = info.Row * Columns + info.Column;
                if (cellIndex >= 0 && cellIndex < BoardCells.Count)
                {
                    //zacina hrac 1 cervena
                    int playerValue = (info.PlayerNickname == _startingPlayerNickname) ? 1 : 2;
                    BoardCells[cellIndex].Value = playerValue;
                }

                if (!IsGameOver && !string.IsNullOrEmpty(info.NextTurnNickname))
                {
                    string myNick = _main.ConnectionVm.Nickname;
                    bool isMyTurn = (info.NextTurnNickname == myNick);
                    CanDrop = isMyTurn;

                    StatusText = isMyTurn
                        ? $"Váš tah! ({info.PlayerNickname} vhodil do sloupce {info.Column + 1})"
                        : $"Na tahu je {info.NextTurnNickname}...";
                }
            });
        }

        private void OnGameOverReceived(GameOverInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                CanDrop = false;
                IsGameOver = true;

                if (info.IsDraw)
                {
                    StatusText = "Remíza!";
                }
                else if (info.WinnerNickname == _main.ConnectionVm.Nickname)
                {
                    StatusText = "Vyhrál jsi!";
                }
                else
                {
                    StatusText = $"Konec hry: Vítězem je {info.WinnerNickname}.";
                }
            });
        }

        public async Task DropToken(object? columnParam)
        {
            if (!CanDrop)
            {
                return;
            }

            int column = -1;
            if (columnParam is int c)
            {
                column = c;
            }
            else if (columnParam is string s && int.TryParse(s, out int parsed))
            {
                column = parsed;
            }

            if (column < 0 || column >= Columns)
            {
                return;
            }

            // Dočasně vypneme CanDrop, aby se zamezilo vícenásobnému kliknutí před odpovědí serveru
            CanDrop = false;

            try
            {
                await _main.GameClient.DropTokenAsync(column);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error dropping token: {ex.Message}");
            }
        }

        public async Task LeaveGame()
        {
            try
            {
                await _main.GameClient.LeaveRoomAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error leaving room: {ex.Message}");
            }

            ResetBoard();
            _main.NavigateTo(_main.LobbyVm);
            await _main.LobbyVm.RefreshRooms();
        }
    }
}

