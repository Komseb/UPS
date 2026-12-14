using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace ConnectFour.Network
{
    public class GameClient : IGameClient, IDisposable
    {
        private UdpClient? _udpClient;
        private CancellationTokenSource? _recieveCts;
        private int _messageIdCounter;
        private readonly Dictionary<int, TaskCompletionSource<bool>> _pendingAcks = new();

        public event Action<string>? ConnectionErrorOccurred;
        public event Action<IReadOnlyList<RoomInfo>>? LobbyUpdated;
        public event Action<GameStartInfo>? GameStarted;
        public event Action<BoardUpdateInfo>? BoardUpdated;
        public event Action<GameOverInfo>? GameOverReceived;
        public event Action<PlayerStatus>? OpponentStatusChanged;

        public async Task<bool> ConnectAsync(string host, int port, string nickname)
        {
            try
            {
                await DisconnectAsync();

                _udpClient = new();
                _udpClient.Connect(host, port);

                _recieveCts = new();
                _ = RecieveLoopAsync(_recieveCts.Token);

                var msgId = GetNextMessageId();
                var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingAcks[msgId] = tcs;

                try
                {
                    var parameters = new Dictionary<string, string>
                    {
                        { "USER", nickname }
                    };
                    var msg = new ProtocolMessage("CONNECT", msgId, parameters);

                    await SendMessageAsync(msg);

                    var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(3000));
                    if (completedTask == tcs.Task && await tcs.Task)
                    {
                        _ = PingLoopAsync(_recieveCts.Token);
                        return true;
                    }

                    if (completedTask != tcs.Task)
                    {
                        ConnectionErrorOccurred?.Invoke("Connection timed out (no ACK from server).");
                    }

                    await DisconnectAsync();
                    return false;
                }
                finally
                {
                    _pendingAcks.Remove(msgId);
                }
            }
            catch (Exception ex)
            {
                ConnectionErrorOccurred?.Invoke($"Connection failed: {ex.Message}");
                await DisconnectAsync();
                return false;
            }
        }

        public async Task DisconnectAsync()
        {
            if (_udpClient != null)
            {
                try
                {
                    await SendMessageAsync(new ProtocolMessage("DISCONNECT", GetNextMessageId()));
                }
                catch
                {
                    // Ignore errors when closing socket
                }
            }

            _recieveCts?.Cancel();
            _udpClient?.Close();
            _udpClient = null;
        }

        private async Task PingLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _udpClient != null)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(10), token);
                    if (!token.IsCancellationRequested && _udpClient != null)
                    {
                        await SendMessageAsync(new ProtocolMessage("PING", GetNextMessageId()));
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore transient ping errors
                }
            }
        }

        public async Task RequestRoomAsync()
        {
            await SendMessageAsync(new ProtocolMessage("GET_ROOMS", GetNextMessageId()));
        }

        public async Task CreateRoomAsync(string roomName)
        {
            var parameters = new Dictionary<string, string>
            {
                {"ROOM", roomName }
            };
            var msg = new ProtocolMessage("CREATE_ROOM", GetNextMessageId(), parameters);
            await SendMessageAsync(msg);
        }

        public async Task JoinRoomAsync(int roomId)
        {
            var parameters = new Dictionary<string, string>
            {
                {"ROOMID", roomId.ToString() }
            };
            var msg = new ProtocolMessage("JOIN_ROOM", GetNextMessageId(), parameters);
            await SendMessageAsync(msg);
        }

        public async Task LeaveRoomAsync()
        {
            var msg = new ProtocolMessage("LEAVE_ROOM", GetNextMessageId());
            await SendMessageAsync(msg);
        }

        public async Task DropTokenAsync(int columnIndex)
        {
            var parameters = new Dictionary<string, string>
            {
                {"COLUMN", columnIndex.ToString() }
            };
            var msg = new ProtocolMessage("DROP", GetNextMessageId(), parameters);
            await SendMessageAsync(msg);
        }

        private int GetNextMessageId()
        {
            return Interlocked.Increment(ref _messageIdCounter);
        }

        private async Task SendMessageAsync(ProtocolMessage message)
        {
            if (_udpClient == null)
            {
                throw new InvalidOperationException("Not connected.");
            }
            var serializedMessage = message.Serialize();
            var bytes = Encoding.UTF8.GetBytes(serializedMessage);
            await _udpClient.SendAsync(bytes, bytes.Length);
        }

        private async Task RecieveLoopAsync(CancellationToken token)
        {
            if (_udpClient == null)
            {
                throw new InvalidOperationException("Not connected.");
            }
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync();
                    var messageString = Encoding.UTF8.GetString(result.Buffer);
                    if (ProtocolMessage.TryParse(messageString, out var message, out var errorReason))
                    {
                        ProcessIncomingMessage(message!);
                    }
                    else
                    {
                        ConnectionErrorOccurred?.Invoke($"Failed to parse message: {errorReason}");
                    }
                }
                catch (ObjectDisposedException)
                {
                    // Socket has been closed, exit the loop
                    break;
                }
                catch (Exception ex)
                {
                    ConnectionErrorOccurred?.Invoke($"Error receiving message: {ex.Message}");
                }
            }
        }

        private void ProcessIncomingMessage(ProtocolMessage message)
        {
            switch (message.Command)
            {
                case "ACK":
                    if (message.MessageId.HasValue && _pendingAcks.TryGetValue(message.MessageId.Value, out var tcs))
                    {
                        tcs.TrySetResult(true);
                    }
                    break;
                case "ERROR":
                    if (message.MessageId.HasValue && _pendingAcks.TryGetValue(message.MessageId.Value, out var errorTcs))
                    {
                        errorTcs.TrySetResult(false);
                    }
                    var errorMsg = message.Parameters.GetValueOrDefault("MSG", "Unknown error");
                    ConnectionErrorOccurred?.Invoke($"Server error: {errorMsg}");
                    break;
                case "GAME_START":
                    GameStarted?.Invoke(new GameStartInfo(
                        message.Parameters.GetValueOrDefault("OPPONENT", "Unknown"),
                        message.Parameters.GetValueOrDefault("TURN", "Unknown")
                    ));
                    break;
                case "BOARD_UPDATE":
                    if (int.TryParse(message.Parameters.GetValueOrDefault("COL"), out int col) &&
                        int.TryParse(message.Parameters.GetValueOrDefault("ROW"), out int row))
                    {
                        BoardUpdated?.Invoke(new BoardUpdateInfo(
                            col,
                            row,
                            message.Parameters.GetValueOrDefault("PLAYER", ""),
                            message.Parameters.GetValueOrDefault("NEXT_TURN", "")
                        ));
                    }
                    break;
                case "ROOMS_LIST":
                    var rooms = message.Parameters
                        .Where(kv => kv.Key.StartsWith("ROOM_"))
                        .Select(kv =>
                        {
                            var parts = kv.Value.Split(',');
                            if (parts.Length >= 4 &&
                                int.TryParse(parts[0], out int roomId) &&
                                int.TryParse(parts[2], out int currentPlayers) &&
                                int.TryParse(parts[3], out int maxPlayers))
                            {
                                return new RoomInfo(roomId, parts[1], currentPlayers, maxPlayers);
                            }
                            return null;
                        })
                        .Where(r => r != null)
                        .Select(r => r!)
                        .ToList();
                    LobbyUpdated?.Invoke(rooms);
                    break;
                case "GAME_OVER":
                    var winner = message.Parameters.GetValueOrDefault("WINNER", "");
                    var drawStr = message.Parameters.GetValueOrDefault("DRAW", "0");
                    bool isDraw = drawStr == "1" || drawStr.Equals("true", StringComparison.OrdinalIgnoreCase);
                    GameOverReceived?.Invoke(new GameOverInfo(winner, isDraw));
                    break;
            }
        }

        public void Dispose()
        {
            DisconnectAsync();
        }
    }
}
