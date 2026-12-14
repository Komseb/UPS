namespace ConnectFour.Network;

public record RoomInfo(int Id, string Name, int CurrentPlayers, int MaxPlayers);

public record GameStartInfo(string OpponentNickname, string StartingPlayerNickname);

public record BoardUpdateInfo(int Column, int Row, string PlayerNickname, string NextTurnNickname);

public record GameOverInfo(string WinnerNickname, bool IsDraw);

public enum PlayerStatus
{
    Connected,
    ShortDrop,
    LongDrop,
    Reconnected
}
