namespace ConnectFour.Network;

public record RoomInfo(int Id, string Name, int CurrentPlayers, int MaxPlayers)
{
    public bool CanJoin => CurrentPlayers < MaxPlayers;
}

public record GameStartInfo(string OpponentNickname, string StartingPlayerNickname);

public record BoardUpdateInfo(int Column, int Row, string PlayerNickname, string NextTurnNickname);

public record GameOverInfo(string WinnerNickname, bool IsDraw);

public record OpponentStatusInfo(string PlayerNickname, PlayerStatus Status, string CurrentTurnNickname);

public record GameSyncInfo(
    string State,
    string RoomName,
    string OpponentNickname,
    string StartingPlayerNickname,
    string CurrentTurnNickname,
    bool OpponentDisconnected,
    string BoardData);

public enum PlayerStatus
{
    Connected,
    ShortDrop,
    LongDrop,
    Reconnected
}
