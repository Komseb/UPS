namespace ConnectFour.Network
{
    public interface IGameClient
    {
        string LastConnectedState { get; }

        Task<bool> ConnectAsync(string host, int port, string nickname);
        Task DisconnectAsync();

        Task RequestRoomAsync();
        Task<bool> CreateRoomAsync(string roomName);
        Task<bool> JoinRoomAsync(int roomId);
        Task LeaveRoomAsync();

        Task<bool> DropTokenAsync(int columnIndex);

        event Action<string>? ConnectionErrorOccurred;
        event Action<IReadOnlyList<RoomInfo>>? LobbyUpdated;
        event Action<GameStartInfo>? GameStarted;
        event Action<BoardUpdateInfo>? BoardUpdated;
        event Action<GameOverInfo>? GameOverReceived;
        event Action<OpponentStatusInfo>? OpponentStatusChanged;
        event Action<GameSyncInfo>? GameStateSynced;
        event Action<string>? ServerReconnecting;
        event Action<string>? ServerReconnected;
        event Action<string>? ServerDisconnected;
        event Action? ReturnedToLobby;
    }
}
