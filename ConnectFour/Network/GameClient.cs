using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ConnectFour.Network
{
    public class GameClient : IGameClient, IDisposable
    {
        private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ShortDropTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ReconnectWindow = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan ReconnectRetryInterval = TimeSpan.FromSeconds(2);

        private UdpClient? _udpClient;
        private CancellationTokenSource? _recieveCts;
        private int _messageIdCounter;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<ProtocolMessage?>> _pendingAcks = new();

        private string _nickname = string.Empty;
        private volatile bool _isConnected;
        private volatile bool _isReconnecting;
        private DateTime _lastServerActivity;
        private DateTime _lastPingSent;
        private DateTime _reconnectingSince;
        private DateTime _lastReconnectAttempt;

        public string LastConnectedState { get; private set; } = "LOBBY";

        public event Action<string>? ConnectionErrorOccurred;
        public event Action<IReadOnlyList<RoomInfo>>? LobbyUpdated;
        public event Action<GameStartInfo>? GameStarted;
        public event Action<BoardUpdateInfo>? BoardUpdated;
        public event Action<GameOverInfo>? GameOverReceived;
        public event Action<OpponentStatusInfo>? OpponentStatusChanged;
        public event Action<GameSyncInfo>? GameStateSynced;
        public event Action<string>? ServerReconnecting;
        public event Action<string>? ServerReconnected;
        public event Action<string>? ServerDisconnected;
        public event Action? ReturnedToLobby;

        public async Task<bool> ConnectAsync(string host, int port, string nickname)
        {
            try
            {
                await DisconnectInternalAsync(sendDisconnect: _isConnected && !_isReconnecting);

                _nickname = nickname.Trim();
                LastConnectedState = "LOBBY";

                _udpClient = new UdpClient();
                _udpClient.Connect(host.Trim(), port);

                _recieveCts = new CancellationTokenSource();
                _ = RecieveLoopAsync(_udpClient, _recieveCts.Token);

                var msgId = GetNextMessageId();
                var tcs = new TaskCompletionSource<ProtocolMessage?>(TaskCreationOptions.RunContinuationsAsynchronously);
                _pendingAcks[msgId] = tcs;

                try
                {
                    var parameters = new Dictionary<string, string> { { "USER", _nickname } };
                    await SendMessageAsync(new ProtocolMessage("CONNECT", msgId, parameters));

                    var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(3000));
                    if (completedTask == tcs.Task && await tcs.Task is ProtocolMessage ack)
                    {
                        LastConnectedState = (ack.GetParam("STATE") ?? "LOBBY").ToUpperInvariant();
                        _lastServerActivity = DateTime.UtcNow;
                        _lastPingSent = DateTime.UtcNow;
                        _isConnected = true;
                        _isReconnecting = false;
                        _ = HeartbeatLoopAsync(_recieveCts.Token);
                        return true;
                    }

                    if (completedTask != tcs.Task)
                    {
                        ConnectionErrorOccurred?.Invoke("Server neodpovídá (vypršel časový limit).");
                    }

                    await DisconnectInternalAsync(sendDisconnect: false);
                    return false;
                }
                finally
                {
                    _pendingAcks.TryRemove(msgId, out _);
                }
            }
            catch (Exception ex)
            {
                ConnectionErrorOccurred?.Invoke($"Připojení selhalo: {ex.Message}");
                await DisconnectInternalAsync(sendDisconnect: false);
                return false;
            }
        }

        public async Task DisconnectAsync()
        {
            await DisconnectInternalAsync(sendDisconnect: true);
        }

        private async Task DisconnectInternalAsync(bool sendDisconnect)
        {
            _isConnected = false;
            _isReconnecting = false;

            if (sendDisconnect && _udpClient != null)
            {
                try
                {
                    await SendMessageAsync(new ProtocolMessage("DISCONNECT", GetNextMessageId()));
                }
                catch { }
            }

            foreach (var kv in _pendingAcks)
            {
                kv.Value.TrySetResult(null);
            }
            _pendingAcks.Clear();

            var cts = Interlocked.Exchange(ref _recieveCts, null);
            try { cts?.Cancel(); } catch { }
            cts?.Dispose();

            var udp = Interlocked.Exchange(ref _udpClient, null);
            try { udp?.Close(); udp?.Dispose(); } catch { }
        }

        private async Task HeartbeatLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _isConnected)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), token);
                    if (token.IsCancellationRequested || !_isConnected || _udpClient == null) break;

                    var now = DateTime.UtcNow;

                    if (!_isReconnecting)
                    {
                        if (now - _lastServerActivity >= ShortDropTimeout)
                        {
                            _isReconnecting = true;
                            _reconnectingSince = now;
                            _lastReconnectAttempt = DateTime.MinValue;
                            ServerReconnecting?.Invoke("Spojení se serverem přerušeno. Pokouším se automaticky znovu připojit (15 s)...");
                        }
                        else if (now - _lastPingSent >= PingInterval)
                        {
                            _lastPingSent = now;
                            await SendMessageAsync(new ProtocolMessage("PING", GetNextMessageId()));
                        }
                    }

                    if (_isReconnecting)
                    {
                        if (now - _reconnectingSince >= ReconnectWindow)
                        {
                            await DisconnectInternalAsync(sendDisconnect: false);
                            ServerDisconnected?.Invoke("Dlouhodobý výpadek spojení se serverem (15 s). Připojte se prosím znovu.");
                            break;
                        }

                        if (now - _lastReconnectAttempt >= ReconnectRetryInterval)
                        {
                            _lastReconnectAttempt = now;
                            var parameters = new Dictionary<string, string> { { "USER", _nickname } };
                            await SendMessageAsync(new ProtocolMessage("CONNECT", GetNextMessageId(), parameters));
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Transient send errors during outage are handled by the reconnect window
                }
            }
        }

        public async Task RequestRoomAsync()
        {
            await SendMessageAsync(new ProtocolMessage("GET_ROOMS", GetNextMessageId()));
        }

        public async Task CreateRoomAsync(string roomName)
        {
            var parameters = new Dictionary<string, string> { { "ROOM", roomName } };
            await SendMessageAsync(new ProtocolMessage("CREATE_ROOM", GetNextMessageId(), parameters));
        }

        public async Task JoinRoomAsync(int roomId)
        {
            var parameters = new Dictionary<string, string> { { "ROOMID", roomId.ToString() } };
            await SendMessageAsync(new ProtocolMessage("JOIN_ROOM", GetNextMessageId(), parameters));
        }

        public async Task LeaveRoomAsync()
        {
            await SendMessageAsync(new ProtocolMessage("LEAVE_ROOM", GetNextMessageId()));
        }

        public async Task DropTokenAsync(int columnIndex)
        {
            var parameters = new Dictionary<string, string> { { "COLUMN", columnIndex.ToString() } };
            await SendMessageAsync(new ProtocolMessage("DROP", GetNextMessageId(), parameters));
        }

        private int GetNextMessageId()
        {
            return Interlocked.Increment(ref _messageIdCounter);
        }

        private async Task SendMessageAsync(ProtocolMessage message)
        {
            var udp = _udpClient;
            if (udp == null) throw new InvalidOperationException("Not connected.");
            var bytes = Encoding.UTF8.GetBytes(message.Serialize());
            await udp.SendAsync(bytes, bytes.Length);
        }

        private async Task RecieveLoopAsync(UdpClient udp, CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var result = await udp.ReceiveAsync(token);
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
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException)
                {
                    if (token.IsCancellationRequested) break;
                    try { await Task.Delay(100, token); } catch (OperationCanceledException) { break; }
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                    {
                        ConnectionErrorOccurred?.Invoke($"Error receiving message: {ex.Message}");
                    }
                }
            }
        }

        private void MarkRecoveredIfNeeded(string? state = null)
        {
            if (!_isReconnecting) return;

            _isReconnecting = false;
            if (!string.IsNullOrEmpty(state))
            {
                LastConnectedState = state.ToUpperInvariant();
            }

            ServerReconnected?.Invoke("Spojení se serverem bylo obnoveno.");

            if (string.Equals(state, "LOBBY", StringComparison.OrdinalIgnoreCase))
            {
                ReturnedToLobby?.Invoke();
            }
        }

        private void ProcessIncomingMessage(ProtocolMessage message)
        {
            _lastServerActivity = DateTime.UtcNow;

            switch (message.Command)
            {
                case "ACK":
                    MarkRecoveredIfNeeded(message.GetParam("STATE"));
                    if (message.MessageId.HasValue && _pendingAcks.TryGetValue(message.MessageId.Value, out var tcs))
                    {
                        tcs.TrySetResult(message);
                    }
                    break;
                case "ERROR":
                    if (message.MessageId.HasValue && _pendingAcks.TryGetValue(message.MessageId.Value, out var errorTcs))
                    {
                        errorTcs.TrySetResult(null);
                    }
                    var errorMsg = message.Parameters.GetValueOrDefault("MSG", "Unknown error");
                    if (!_isReconnecting)
                    {
                        ConnectionErrorOccurred?.Invoke($"Chyba serveru: {errorMsg}");
                    }
                    break;
                case "GAME_START":
                    MarkRecoveredIfNeeded("IN_GAME");
                    GameStarted?.Invoke(new GameStartInfo(
                        message.Parameters.GetValueOrDefault("OPPONENT", "Unknown"),
                        message.Parameters.GetValueOrDefault("TURN", "Unknown")
                    ));
                    break;
                case "BOARD_UPDATE":
                    MarkRecoveredIfNeeded("IN_GAME");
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
                    MarkRecoveredIfNeeded("LOBBY");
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
                    MarkRecoveredIfNeeded();
                    var winner = message.Parameters.GetValueOrDefault("WINNER", "");
                    var drawStr = message.Parameters.GetValueOrDefault("DRAW", "0");
                    bool isDraw = drawStr == "1" || drawStr.Equals("true", StringComparison.OrdinalIgnoreCase);
                    GameOverReceived?.Invoke(new GameOverInfo(winner, isDraw));
                    break;
                case "GAME_SYNC":
                    var syncState = message.Parameters.GetValueOrDefault("STATE", "LOBBY").ToUpperInvariant();
                    LastConnectedState = syncState;
                    MarkRecoveredIfNeeded(syncState);
                    var oppDisc = message.Parameters.GetValueOrDefault("OPPONENT_DISCONNECTED", "0") == "1";
                    GameStateSynced?.Invoke(new GameSyncInfo(
                        syncState,
                        message.Parameters.GetValueOrDefault("ROOM", ""),
                        message.Parameters.GetValueOrDefault("OPPONENT", ""),
                        message.Parameters.GetValueOrDefault("STARTING_PLAYER", ""),
                        message.Parameters.GetValueOrDefault("TURN", ""),
                        oppDisc,
                        message.Parameters.GetValueOrDefault("BOARD", "")
                    ));
                    break;
                case "OPPONENT_STATUS":
                    MarkRecoveredIfNeeded();
                    var status = message.Parameters.GetValueOrDefault("STATUS", "").ToUpperInvariant() switch
                    {
                        "SHORT_DROP" => PlayerStatus.ShortDrop,
                        "LONG_DROP" => PlayerStatus.LongDrop,
                        "RECONNECTED" => PlayerStatus.Reconnected,
                        _ => PlayerStatus.Connected
                    };
                    OpponentStatusChanged?.Invoke(new OpponentStatusInfo(
                        message.Parameters.GetValueOrDefault("PLAYER", ""),
                        status,
                        message.Parameters.GetValueOrDefault("TURN", "")
                    ));
                    break;
            }
        }

        public void Dispose()
        {
            _ = DisconnectInternalAsync(sendDisconnect: _isConnected && !_isReconnecting);
        }
    }
}
