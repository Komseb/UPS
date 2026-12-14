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
        private bool _isMyTurn = false;
        private bool _isMovePending = false;
        private bool _isGameOver = false;
        private bool _isInActiveGame = false;
        private bool _isOpponentDisconnected = false;
        private bool _isServerReconnecting = false;
        private string _opponentNickname = string.Empty;
        private string _startingPlayerNickname = string.Empty;

        public ObservableCollection<CellViewModel> BoardCells { get; } = new();

        public bool IsInActiveGame => _isInActiveGame;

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

        public bool CanDrop =>
            _isMyTurn && !_isMovePending && !IsGameOver && !_isOpponentDisconnected && !_isServerReconnecting;

        public bool CanDropCol0 => CanDrop && BoardCells.Count >= Columns && BoardCells[0].Value == 0;
        public bool CanDropCol1 => CanDrop && BoardCells.Count >= Columns && BoardCells[1].Value == 0;
        public bool CanDropCol2 => CanDrop && BoardCells.Count >= Columns && BoardCells[2].Value == 0;
        public bool CanDropCol3 => CanDrop && BoardCells.Count >= Columns && BoardCells[3].Value == 0;
        public bool CanDropCol4 => CanDrop && BoardCells.Count >= Columns && BoardCells[4].Value == 0;
        public bool CanDropCol5 => CanDrop && BoardCells.Count >= Columns && BoardCells[5].Value == 0;
        public bool CanDropCol6 => CanDrop && BoardCells.Count >= Columns && BoardCells[6].Value == 0;

        private void NotifyDropAvailabilityChanged()
        {
            OnPropertyChanged(nameof(CanDrop));
            OnPropertyChanged(nameof(CanDropCol0));
            OnPropertyChanged(nameof(CanDropCol1));
            OnPropertyChanged(nameof(CanDropCol2));
            OnPropertyChanged(nameof(CanDropCol3));
            OnPropertyChanged(nameof(CanDropCol4));
            OnPropertyChanged(nameof(CanDropCol5));
            OnPropertyChanged(nameof(CanDropCol6));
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
                    NotifyDropAvailabilityChanged();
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
            _main.GameClient.OpponentStatusChanged += OnOpponentStatusChanged;
            _main.GameClient.GameStateSynced += OnGameStateSynced;
        }

        public void SetServerReconnecting(bool reconnecting)
        {
            _isServerReconnecting = reconnecting;
            if (!reconnecting) _isMovePending = false;
            NotifyDropAvailabilityChanged();
        }

        public void ResetBoard()
        {
            foreach (var cell in BoardCells)
            {
                cell.Value = 0;
            }

            _isMyTurn = false;
            _isMovePending = false;
            _isInActiveGame = false;
            _isOpponentDisconnected = false;
            IsGameOver = false;
            OpponentNickname = string.Empty;
            _startingPlayerNickname = string.Empty;
            NotifyDropAvailabilityChanged();
        }

        private void OnGameStarted(GameStartInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ResetBoard();
                _isInActiveGame = true;
                OpponentNickname = info.OpponentNickname;
                _startingPlayerNickname = info.StartingPlayerNickname;

                string myNick = _main.ConnectionVm.Nickname;
                _isMyTurn = (info.StartingPlayerNickname == myNick);
                NotifyDropAvailabilityChanged();

                string myColor = _isMyTurn ? "Červená (X)" : "Žlutá (O)";
                string opponentColor = _isMyTurn ? "Žlutá (O)" : "Červená (X)";

                StatusText = _isMyTurn
                    ? $"Zápas zahájen proti {OpponentNickname} ({opponentColor}). Jste na tahu! ({myColor})"
                    : $"Zápas zahájen proti {OpponentNickname} ({opponentColor}). Na tahu je soupeř ({opponentColor})...";

                _main.NavigateTo(this);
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
                    _isMyTurn = (info.NextTurnNickname == _main.ConnectionVm.Nickname);
                    _isMovePending = false;

                    StatusText = _isMyTurn
                        ? $"Váš tah! ({info.PlayerNickname} vhodil do sloupce {info.Column + 1})"
                        : $"Na tahu je {info.NextTurnNickname}...";
                }

                NotifyDropAvailabilityChanged();
            });
        }

        private void OnGameOverReceived(GameOverInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                _isMyTurn = false;
                _isMovePending = false;
                _isInActiveGame = false;
                _isOpponentDisconnected = false;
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

        private void OnOpponentStatusChanged(OpponentStatusInfo info)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                switch (info.Status)
                {
                    case PlayerStatus.ShortDrop:
                        _isOpponentDisconnected = true;
                        NotifyDropAvailabilityChanged();
                        StatusText = $"Protihráč {info.PlayerNickname} je dočasně nedostupný (čekání 15 s)...";
                        break;

                    case PlayerStatus.Reconnected:
                        _isOpponentDisconnected = false;
                        _isMovePending = false;
                        if (!string.IsNullOrEmpty(info.CurrentTurnNickname))
                        {
                            _isMyTurn = (info.CurrentTurnNickname == _main.ConnectionVm.Nickname);
                            StatusText = _isMyTurn
                                ? $"Protihráč {info.PlayerNickname} se vrátil! Jste na tahu."
                                : $"Protihráč {info.PlayerNickname} se vrátil. Na tahu je {info.CurrentTurnNickname}...";
                        }
                        NotifyDropAvailabilityChanged();
                        break;

                    case PlayerStatus.LongDrop:
                        ResetBoard();
                        _main.NavigateTo(_main.LobbyVm);
                        _main.IsErrorBanner = true;
                        _main.StatusBanner = $"Protihráč {info.PlayerNickname} byl dlouhodobě nedostupný. Hra ukončena.";
                        await _main.LobbyVm.RefreshRooms();
                        break;
                }
            });
        }

        private void OnGameStateSynced(GameSyncInfo info)
        {
            Dispatcher.UIThread.Post(() =>
            {
                ResetBoard();
                if (info.State == "IN_ROOM")
                {
                    StatusText = $"Místnost '{info.RoomName}' obnovena. Čekání na protihráče...";
                    _main.NavigateTo(this);
                    return;
                }

                if (info.State == "IN_GAME")
                {
                    _isInActiveGame = true;
                    OpponentNickname = info.OpponentNickname;
                    _startingPlayerNickname = info.StartingPlayerNickname;

                    if (info.BoardData.Length >= BoardCells.Count)
                    {
                        for (int i = 0; i < BoardCells.Count; i++)
                        {
                            int val = info.BoardData[i] - '0';
                            BoardCells[i].Value = (val >= 0 && val <= 2) ? val : 0;
                        }
                    }

                    _isMyTurn = (info.CurrentTurnNickname == _main.ConnectionVm.Nickname);
                    _isOpponentDisconnected = info.OpponentDisconnected;
                    NotifyDropAvailabilityChanged();

                    StatusText = _isOpponentDisconnected
                        ? $"Hra obnovena. Protihráč {OpponentNickname} je dočasně nedostupný..."
                        : (_isMyTurn
                            ? $"Hra obnovena proti {OpponentNickname}. Jste na tahu!"
                            : $"Hra obnovena proti {OpponentNickname}. Na tahu je {info.CurrentTurnNickname}...");

                    _main.NavigateTo(this);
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

            if (BoardCells[column].Value != 0)
            {
                _main.Logger.Warning("Validation", $"Blocked move into full column {column + 1}.");
                _main.IsErrorBanner = true;
                _main.StatusBanner = $"Sloupec {column + 1} je již plný. Zvolte jiný sloupec.";
                NotifyDropAvailabilityChanged();
                return;
            }

            // Dočasně vypneme CanDrop, aby se zamezilo vícenásobnému kliknutí před odpovědí serveru
            _isMovePending = true;
            NotifyDropAvailabilityChanged();

            try
            {
                bool accepted = await _main.GameClient.DropTokenAsync(column);
                if (!accepted)
                {
                    _isMovePending = false;
                    NotifyDropAvailabilityChanged();
                }
            }
            catch (Exception ex)
            {
                _isMovePending = false;
                NotifyDropAvailabilityChanged();
                _main.Logger.Error("Game", $"Error dropping token in column {column}.", ex);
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
                _main.Logger.Error("Game", "Error leaving room.", ex);
            }

            ResetBoard();
            _main.NavigateTo(_main.LobbyVm);
            await _main.LobbyVm.RefreshRooms();
        }
    }
}

