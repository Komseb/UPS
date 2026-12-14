namespace ConnectFour.Network
{
    public interface IGameClient
    {
        Task<bool> ConnectAsync(string host, int port, string nickname);
        Task DisconnectAsync();

        Task RequestRoomAsync();
        Task CreateRoomAsync(string roomName);
        Task JoinRoomAsync(int roomId);
        Task LeaveRoomAsync();

        Task DropTokenAsync(int columnIndex);

        event Action<string> ConnectionErrorOccurred;
        event Action<IReadOnlyList<RoomInfo>> LobbyUpdated;
        event Action<GameStartInfo> GameStarted;
        event Action<BoardUpdateInfo> BoardUpdated;
        event Action<GameOverInfo> GameOverReceived;
        event Action<PlayerStatus> OpponentStatusChanged;
    }
}
