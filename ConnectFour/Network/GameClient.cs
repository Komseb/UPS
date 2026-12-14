using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ConnectFour.Logging;

namespace ConnectFour.Network
{
    public class GameClient : IGameClient, IDisposable
    {
        public const int MaxServerErrors = 5;

        private const int BoardRows = 6;
        private const int BoardColumns = 7;
        private static readonly TimeSpan PingInterval = TimeSpan.FromSeconds(3);
        private static readonly TimeSpan ShortDropTimeout = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ReconnectWindow = TimeSpan.FromSeconds(15);
        private static readonly TimeSpan ReconnectRetryInterval = TimeSpan.FromSeconds(2);
        private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private enum ClientState
        {
            Disconnected,
            Connecting,
            Lobby,
            InRoom,
            InGame
        }

        private readonly IClientLogger _logger;
        private UdpClient? _udpClient;
        private CancellationTokenSource? _recieveCts;
        private int _messageIdCounter;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<ProtocolMessage?>> _pendingAcks = new();
        private readonly ConcurrentDictionary<int, byte> _pendingRoomListMsgIds = new();

        public GameClient(IClientLogger? logger = null)
        {
            _logger = logger ?? NullClientLogger.Instance;
        }

        private string _nickname = string.Empty;
        private string _currentOpponent = string.Empty;
        private volatile ClientState _clientState = ClientState.Disconnected;
        private volatile bool _isConnected;
        private volatile bool _isReconnecting;
        private volatile bool _hasPendingRoomRequest;
        private int _serverErrorCount;
        private int _disconnectNotified;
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
                _currentOpponent = string.Empty;
                _hasPendingRoomRequest = false;
                _pendingRoomListMsgIds.Clear();
                Interlocked.Exchange(ref _serverErrorCount, 0);
                Interlocked.Exchange(ref _disconnectNotified, 0);
                LastConnectedState = "LOBBY";
                _clientState = ClientState.Connecting;

                _logger.Info("Network", $"Connecting to {host.Trim()}:{port} as '{_nickname}'.");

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
                        if (_clientState == ClientState.Connecting)
                        {
                            _clientState = ParseClientState(LastConnectedState) ?? ClientState.Lobby;
                        }
                        _lastServerActivity = DateTime.UtcNow;
                        _lastPingSent = DateTime.UtcNow;
                        _isConnected = true;
                        _isReconnecting = false;
                        _logger.Info("Network", $"Connected as '{_nickname}' (state: {_clientState}).");
                        _ = HeartbeatLoopAsync(_recieveCts.Token);
                        return true;
                    }

                    if (completedTask != tcs.Task)
                    {
                        _logger.Warning("Network", $"Connection to {host.Trim()}:{port} timed out (no ACK).");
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
                _logger.Error("Network", $"Connection to {host.Trim()}:{port} failed.", ex);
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
            bool wasActive = _isConnected || _udpClient != null;
            _isConnected = false;
            _isReconnecting = false;
            _hasPendingRoomRequest = false;
            _clientState = ClientState.Disconnected;
            _currentOpponent = string.Empty;
            _pendingRoomListMsgIds.Clear();

            if (wasActive)
            {
                _logger.Info("Network", $"Disconnecting from server (sendDisconnect: {sendDisconnect}).");
            }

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

        private void NotifyServerDisconnected(string message)
        {
            if (Interlocked.Exchange(ref _disconnectNotified, 1) == 0)
            {
                ServerDisconnected?.Invoke(message);
            }
        }

        private async Task<bool> HandleInvalidServerMessageAsync(string reason)
        {
            int errorCount = Interlocked.Increment(ref _serverErrorCount);
            if (errorCount >= MaxServerErrors)
            {
                _logger.Error("Protocol", $"Invalid server message limit reached ({errorCount}/{MaxServerErrors}): {reason}. Disconnecting.");
                await DisconnectInternalAsync(sendDisconnect: false);
                NotifyServerDisconnected($"Odpojeno od serveru: překročen limit nevalidních zpráv ({MaxServerErrors}). Poslední chyba: {reason}");
                return true;
            }

            _logger.Warning("Protocol", $"Invalid server message ({errorCount}/{MaxServerErrors}): {reason}");
            ConnectionErrorOccurred?.Invoke($"Nevalidní zpráva od serveru ({errorCount}/{MaxServerErrors}): {reason}");
            return false;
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
                            _logger.Warning("Network", "Server connection lost (short drop). Starting automatic reconnect (15 s).");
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
                            _logger.Error("Network", "Long disconnect timeout (15 s reconnect window expired). Disconnecting.");
                            await DisconnectInternalAsync(sendDisconnect: false);
                            NotifyServerDisconnected("Dlouhodobý výpadek spojení se serverem (15 s). Připojte se prosím znovu.");
                            break;
                        }

                        if (now - _lastReconnectAttempt >= ReconnectRetryInterval)
                        {
                            _lastReconnectAttempt = now;
                            _logger.Info("Network", $"Sending automatic reconnect attempt for '{_nickname}'.");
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

        private async Task<bool> SendRequestWithAckAsync(string command, Dictionary<string, string>? parameters = null, int timeoutMs = 3000)
        {
            if (!_isConnected || _udpClient == null)
            {
                return false;
            }

            var msgId = GetNextMessageId();
            var tcs = new TaskCompletionSource<ProtocolMessage?>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pendingAcks[msgId] = tcs;

            try
            {
                await SendMessageAsync(new ProtocolMessage(command, msgId, parameters));

                var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs));
                if (completedTask == tcs.Task)
                {
                    return await tcs.Task != null;
                }

                if (!_isReconnecting && _isConnected)
                {
                    _logger.Warning("Network", $"Request {command} (msgid: {msgId}) timed out without ACK.");
                    ConnectionErrorOccurred?.Invoke($"Server nepotvrdil požadavek {command} (vypršel časový limit).");
                }
                return false;
            }
            finally
            {
                _pendingAcks.TryRemove(msgId, out _);
            }
        }

        public async Task RequestRoomAsync()
        {
            var msgId = GetNextMessageId();
            if (_pendingRoomListMsgIds.Count > 32)
            {
                _pendingRoomListMsgIds.Clear();
            }
            _pendingRoomListMsgIds[msgId] = 0;
            await SendMessageAsync(new ProtocolMessage("GET_ROOMS", msgId));
        }

        public async Task<bool> CreateRoomAsync(string roomName)
        {
            _logger.Info("Lobby", $"Creating room '{roomName}'.");
            _hasPendingRoomRequest = true;
            var parameters = new Dictionary<string, string> { { "ROOM", roomName } };
            bool accepted = await SendRequestWithAckAsync("CREATE_ROOM", parameters);
            if (!accepted)
            {
                _hasPendingRoomRequest = false;
                _logger.Warning("Lobby", $"Create room '{roomName}' was not accepted.");
            }
            return accepted;
        }

        public async Task<bool> JoinRoomAsync(int roomId)
        {
            _logger.Info("Lobby", $"Joining room #{roomId}.");
            _hasPendingRoomRequest = true;
            var parameters = new Dictionary<string, string> { { "ROOMID", roomId.ToString() } };
            bool accepted = await SendRequestWithAckAsync("JOIN_ROOM", parameters);
            if (!accepted)
            {
                _hasPendingRoomRequest = false;
                _logger.Warning("Lobby", $"Join room #{roomId} was not accepted.");
            }
            return accepted;
        }

        public async Task LeaveRoomAsync()
        {
            _logger.Info("Game", "Leaving current room.");
            _hasPendingRoomRequest = false;
            _currentOpponent = string.Empty;
            if (_isConnected)
            {
                _clientState = ClientState.Lobby;
            }
            await SendMessageAsync(new ProtocolMessage("LEAVE_ROOM", GetNextMessageId()));
        }

        public async Task<bool> DropTokenAsync(int columnIndex)
        {
            _logger.Info("Game", $"Sending DROP in column {columnIndex}.");
            var parameters = new Dictionary<string, string> { { "COLUMN", columnIndex.ToString() } };
            return await SendRequestWithAckAsync("DROP", parameters);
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

                    string messageString;
                    try
                    {
                        messageString = StrictUtf8.GetString(result.Buffer);
                    }
                    catch (DecoderFallbackException)
                    {
                        if (await HandleInvalidServerMessageAsync("Neplatná UTF-8 data v datagramu."))
                        {
                            break;
                        }
                        continue;
                    }

                    if (!ProtocolMessage.TryParse(messageString, out var message, out var errorReason))
                    {
                        if (await HandleInvalidServerMessageAsync(errorReason ?? "Neplatný formát zprávy."))
                        {
                            break;
                        }
                        continue;
                    }

                    if (!TryProcessIncomingMessage(message!, out var validationError, out var serverDisconnectReason))
                    {
                        if (await HandleInvalidServerMessageAsync(validationError ?? "Nevalidní obsah zprávy."))
                        {
                            break;
                        }
                    }
                    else if (serverDisconnectReason != null)
                    {
                        _logger.Warning("Network", $"Disconnected by server: {serverDisconnectReason}");
                        await DisconnectInternalAsync(sendDisconnect: false);
                        NotifyServerDisconnected($"Server vás odpojil: {serverDisconnectReason}");
                        break;
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (SocketException ex)
                {
                    if (token.IsCancellationRequested) break;
                    _logger.Debug("Network", $"SocketException in receive loop: {ex.SocketErrorCode}");
                    try { await Task.Delay(100, token); } catch (OperationCanceledException) { break; }
                }
                catch (Exception ex)
                {
                    if (!token.IsCancellationRequested)
                    {
                        _logger.Error("Network", "Unexpected error while receiving datagram.", ex);
                        ConnectionErrorOccurred?.Invoke($"Error receiving message: {ex.Message}");
                    }
                }
            }
        }

        private static ClientState? ParseClientState(string? state) => state?.ToUpperInvariant() switch
        {
            "LOBBY" => ClientState.Lobby,
            "IN_ROOM" => ClientState.InRoom,
            "IN_GAME" => ClientState.InGame,
            _ => null
        };

        private static bool TryParseNonNegativeInt(string? raw, out int value)
        {
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        private bool IsValidGameParticipant(string nick)
        {
            if (string.IsNullOrWhiteSpace(nick)) return false;
            if (nick == _nickname) return true;
            return !string.IsNullOrEmpty(_currentOpponent) && nick == _currentOpponent;
        }

        private void MarkRecoveredIfNeeded(string? state = null)
        {
            if (!_isReconnecting) return;

            _isReconnecting = false;
            if (!string.IsNullOrEmpty(state))
            {
                LastConnectedState = state.ToUpperInvariant();
            }

            _logger.Info("Network", $"Connection to server recovered (state: {state ?? _clientState.ToString()}).");
            ServerReconnected?.Invoke("Spojení se serverem bylo obnoveno.");

            if (string.Equals(state, "LOBBY", StringComparison.OrdinalIgnoreCase))
            {
                ReturnedToLobby?.Invoke();
            }
        }

        private bool TryProcessIncomingMessage(ProtocolMessage message, out string? errorReason, out string? serverDisconnectReason)
        {
            errorReason = null;
            serverDisconnectReason = null;

            if (_clientState == ClientState.Disconnected)
            {
                errorReason = "Zpráva přijata v odpojeném stavu.";
                return false;
            }

            switch (message.Command)
            {
                case "ACK":
                    return HandleAckMessage(message, out errorReason);
                case "ERROR":
                    return HandleErrorMessage(message, out errorReason);
                case "DISCONNECT":
                    return HandleDisconnectMessage(message, out errorReason, out serverDisconnectReason);
                case "GAME_START":
                    return HandleGameStartMessage(message, out errorReason);
                case "BOARD_UPDATE":
                    return HandleBoardUpdateMessage(message, out errorReason);
                case "ROOMS_LIST":
                    return HandleRoomsListMessage(message, out errorReason);
                case "GAME_OVER":
                    return HandleGameOverMessage(message, out errorReason);
                case "GAME_SYNC":
                    return HandleGameSyncMessage(message, out errorReason);
                case "OPPONENT_STATUS":
                    return HandleOpponentStatusMessage(message, out errorReason);
                default:
                    errorReason = $"Neznámý příkaz serveru: '{message.Command}'.";
                    return false;
            }
        }

        private bool HandleDisconnectMessage(ProtocolMessage message, out string? errorReason, out string? disconnectReason)
        {
            errorReason = null;
            disconnectReason = null;

            var reason = message.GetParam("REASON");
            if (string.IsNullOrWhiteSpace(reason))
            {
                errorReason = "DISCONNECT zpráva neobsahuje parametr REASON.";
                return false;
            }

            disconnectReason = reason;
            return true;
        }

        private bool HandleAckMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            if (!message.MessageId.HasValue || message.MessageId.Value < 0)
            {
                errorReason = "ACK neobsahuje platné MSGID.";
                return false;
            }

            string? stateParam = message.GetParam("STATE");
            ClientState? parsedState = null;
            if (stateParam != null)
            {
                parsedState = ParseClientState(stateParam);
                if (!parsedState.HasValue)
                {
                    errorReason = $"Neplatná hodnota STATE v ACK: '{stateParam}'.";
                    return false;
                }
            }

            string? roomIdParam = message.GetParam("ROOMID");
            if (roomIdParam != null && (!TryParseNonNegativeInt(roomIdParam, out int roomId) || roomId <= 0))
            {
                errorReason = $"Neplatná hodnota ROOMID v ACK: '{roomIdParam}'.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;

            if (parsedState.HasValue)
            {
                _clientState = parsedState.Value;
                if (parsedState.Value == ClientState.Lobby)
                {
                    _currentOpponent = string.Empty;
                    _hasPendingRoomRequest = false;
                }
            }
            else if (roomIdParam != null)
            {
                _hasPendingRoomRequest = false;
                if (_clientState == ClientState.Lobby)
                {
                    _clientState = ClientState.InRoom;
                }
            }

            MarkRecoveredIfNeeded(stateParam);
            if (_pendingAcks.TryGetValue(message.MessageId.Value, out var tcs))
            {
                tcs.TrySetResult(message);
            }
            return true;
        }

        private bool HandleErrorMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            var errorMsg = message.GetParam("MSG");
            if (string.IsNullOrWhiteSpace(errorMsg))
            {
                errorReason = "ERROR zpráva neobsahuje parametr MSG.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;

            if (_clientState == ClientState.Lobby)
            {
                _hasPendingRoomRequest = false;
            }

            if (message.MessageId.HasValue && _pendingAcks.TryGetValue(message.MessageId.Value, out var errorTcs))
            {
                errorTcs.TrySetResult(null);
            }
            if (!_isReconnecting)
            {
                _logger.Warning("Server", $"Server error (msgid: {message.MessageId?.ToString() ?? "-"}): {errorMsg}");
                ConnectionErrorOccurred?.Invoke($"Chyba serveru: {errorMsg}");
            }
            return true;
        }

        private bool HandleGameStartMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            if (_clientState != ClientState.InRoom &&
                !(_clientState == ClientState.Lobby && _hasPendingRoomRequest))
            {
                errorReason = $"GAME_START přijat v neplatném stavu klienta ({_clientState}).";
                return false;
            }

            var opponent = message.GetParam("OPPONENT");
            var turn = message.GetParam("TURN");
            if (string.IsNullOrWhiteSpace(opponent) || string.IsNullOrWhiteSpace(turn))
            {
                errorReason = "GAME_START neobsahuje OPPONENT nebo TURN.";
                return false;
            }

            if (opponent == _nickname)
            {
                errorReason = "GAME_START má neplatného protihráče (shodný s vlastní přezdívkou).";
                return false;
            }

            if (turn != _nickname && turn != opponent)
            {
                errorReason = $"GAME_START má neplatného začínajícího hráče: '{turn}'.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;
            _hasPendingRoomRequest = false;
            _currentOpponent = opponent;
            _clientState = ClientState.InGame;

            _logger.Info("Game", $"Game started vs '{opponent}'. Starting turn: '{turn}'.");
            MarkRecoveredIfNeeded("IN_GAME");
            GameStarted?.Invoke(new GameStartInfo(opponent, turn));
            return true;
        }

        private bool HandleBoardUpdateMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            if (_clientState != ClientState.InGame)
            {
                errorReason = $"BOARD_UPDATE přijat mimo aktivní hru ({_clientState}).";
                return false;
            }

            if (!TryParseNonNegativeInt(message.GetParam("COL"), out int col) || col >= BoardColumns ||
                !TryParseNonNegativeInt(message.GetParam("ROW"), out int row) || row >= BoardRows)
            {
                errorReason = "BOARD_UPDATE obsahuje neplatné souřadnice COL/ROW.";
                return false;
            }

            var player = message.GetParam("PLAYER");
            if (string.IsNullOrWhiteSpace(player) || !IsValidGameParticipant(player))
            {
                errorReason = $"BOARD_UPDATE obsahuje neplatného hráče: '{player}'.";
                return false;
            }

            if (!message.Parameters.TryGetValue("NEXT_TURN", out var nextTurn))
            {
                errorReason = "BOARD_UPDATE neobsahuje parametr NEXT_TURN.";
                return false;
            }

            if (!string.IsNullOrEmpty(nextTurn) && !IsValidGameParticipant(nextTurn))
            {
                errorReason = $"BOARD_UPDATE obsahuje neplatného hráče na tahu: '{nextTurn}'.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;
            _logger.Info("Game", $"Board update: '{player}' -> col {col}, row {row} (next turn: '{nextTurn}').");
            MarkRecoveredIfNeeded("IN_GAME");
            BoardUpdated?.Invoke(new BoardUpdateInfo(col, row, player, nextTurn));
            return true;
        }

        private bool HandleRoomsListMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            bool matchedPendingRequest = message.MessageId.HasValue &&
                                         _pendingRoomListMsgIds.TryRemove(message.MessageId.Value, out _);

            if (_clientState == ClientState.Connecting ||
                (_clientState == ClientState.InGame && !matchedPendingRequest))
            {
                errorReason = $"ROOMS_LIST přijat v neplatném stavu klienta ({_clientState}).";
                return false;
            }

            if (!TryParseNonNegativeInt(message.GetParam("COUNT"), out int expectedCount))
            {
                errorReason = "ROOMS_LIST neobsahuje platný parametr COUNT.";
                return false;
            }

            var rooms = new List<RoomInfo>(expectedCount);
            foreach (var kv in message.Parameters)
            {
                if (!kv.Key.StartsWith("ROOM_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var indexPart = kv.Key["ROOM_".Length..];
                if (!TryParseNonNegativeInt(indexPart, out _))
                {
                    errorReason = $"Neplatný klíč místnosti v ROOMS_LIST: '{kv.Key}'.";
                    return false;
                }

                var parts = kv.Value.Split(',');
                if (parts.Length != 4 ||
                    !TryParseNonNegativeInt(parts[0], out int roomId) || roomId <= 0 ||
                    string.IsNullOrWhiteSpace(parts[1]) ||
                    !TryParseNonNegativeInt(parts[2], out int currentPlayers) ||
                    !TryParseNonNegativeInt(parts[3], out int maxPlayers) || maxPlayers <= 0 ||
                    currentPlayers > maxPlayers)
                {
                    errorReason = $"Neplatná data místnosti v ROOMS_LIST: '{kv.Value}'.";
                    return false;
                }

                rooms.Add(new RoomInfo(roomId, parts[1], currentPlayers, maxPlayers));
            }

            if (rooms.Count != expectedCount)
            {
                errorReason = $"ROOMS_LIST COUNT ({expectedCount}) neodpovídá počtu položek ({rooms.Count}).";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;
            _logger.Info("Lobby", $"Received rooms list ({rooms.Count} room(s)).");
            MarkRecoveredIfNeeded("LOBBY");
            LobbyUpdated?.Invoke(rooms);
            return true;
        }

        private bool HandleGameOverMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            if (_clientState != ClientState.InGame)
            {
                errorReason = $"GAME_OVER přijat mimo aktivní hru ({_clientState}).";
                return false;
            }

            if (!message.Parameters.TryGetValue("DRAW", out var drawStr) ||
                !message.Parameters.TryGetValue("WINNER", out var winner))
            {
                errorReason = "GAME_OVER neobsahuje parametry DRAW nebo WINNER.";
                return false;
            }

            bool isDraw;
            if (drawStr == "1" || drawStr.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                isDraw = true;
            }
            else if (drawStr == "0" || drawStr.Equals("false", StringComparison.OrdinalIgnoreCase))
            {
                isDraw = false;
            }
            else
            {
                errorReason = $"Neplatná hodnota DRAW v GAME_OVER: '{drawStr}'.";
                return false;
            }

            if (isDraw && !string.IsNullOrEmpty(winner))
            {
                errorReason = "GAME_OVER označuje remízu, ale obsahuje vítěze.";
                return false;
            }

            if (!isDraw && (string.IsNullOrWhiteSpace(winner) || !IsValidGameParticipant(winner)))
            {
                errorReason = $"GAME_OVER obsahuje neplatného vítěze: '{winner}'.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;
            _clientState = ClientState.Lobby;
            _currentOpponent = string.Empty;
            _hasPendingRoomRequest = false;

            _logger.Info("Game", isDraw ? "Game over: DRAW. State -> Lobby." : $"Game over: winner '{winner}'. State -> Lobby.");
            MarkRecoveredIfNeeded();
            GameOverReceived?.Invoke(new GameOverInfo(winner, isDraw));
            return true;
        }

        private bool HandleGameSyncMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            var syncState = message.GetParam("STATE")?.ToUpperInvariant();
            var parsedState = ParseClientState(syncState);
            if (!parsedState.HasValue)
            {
                errorReason = $"GAME_SYNC obsahuje neplatný STATE: '{syncState}'.";
                return false;
            }

            var roomName = message.GetParam("ROOM") ?? string.Empty;
            var opponent = message.GetParam("OPPONENT") ?? string.Empty;
            var startingPlayer = message.GetParam("STARTING_PLAYER") ?? string.Empty;
            var turn = message.GetParam("TURN") ?? string.Empty;
            var oppDiscStr = message.GetParam("OPPONENT_DISCONNECTED") ?? string.Empty;
            var boardData = message.GetParam("BOARD") ?? string.Empty;
            bool oppDisc = false;

            if (parsedState.Value == ClientState.InRoom)
            {
                if (string.IsNullOrWhiteSpace(roomName))
                {
                    errorReason = "GAME_SYNC (IN_ROOM) neobsahuje název místnosti.";
                    return false;
                }
            }
            else if (parsedState.Value == ClientState.InGame)
            {
                if (string.IsNullOrWhiteSpace(roomName) ||
                    string.IsNullOrWhiteSpace(opponent) ||
                    string.IsNullOrWhiteSpace(startingPlayer) ||
                    string.IsNullOrWhiteSpace(turn))
                {
                    errorReason = "GAME_SYNC (IN_GAME) postrádá povinné parametry hry.";
                    return false;
                }

                if (opponent == _nickname)
                {
                    errorReason = "GAME_SYNC obsahuje neplatného protihráče.";
                    return false;
                }

                if ((startingPlayer != _nickname && startingPlayer != opponent) ||
                    (turn != _nickname && turn != opponent))
                {
                    errorReason = "GAME_SYNC obsahuje neplatného hráče v STARTING_PLAYER nebo TURN.";
                    return false;
                }

                if (oppDiscStr != "0" && oppDiscStr != "1")
                {
                    errorReason = $"GAME_SYNC obsahuje neplatnou hodnotu OPPONENT_DISCONNECTED: '{oppDiscStr}'.";
                    return false;
                }
                oppDisc = oppDiscStr == "1";

                if (boardData.Length != BoardRows * BoardColumns)
                {
                    errorReason = $"GAME_SYNC obsahuje neplatnou délku desky ({boardData.Length}).";
                    return false;
                }

                foreach (char c in boardData)
                {
                    if (c != '0' && c != '1' && c != '2')
                    {
                        errorReason = $"GAME_SYNC obsahuje neplatný znak na desce: '{c}'.";
                        return false;
                    }
                }
            }

            _lastServerActivity = DateTime.UtcNow;
            LastConnectedState = syncState!;
            _clientState = parsedState.Value;
            _hasPendingRoomRequest = false;
            _currentOpponent = parsedState.Value == ClientState.InGame ? opponent : string.Empty;

            _logger.Info("Game", $"Game state synced: state={syncState}, room='{roomName}', opponent='{opponent}', turn='{turn}', opponentDisconnected={oppDisc}.");
            MarkRecoveredIfNeeded(syncState);
            GameStateSynced?.Invoke(new GameSyncInfo(
                syncState!,
                roomName,
                opponent,
                startingPlayer,
                turn,
                oppDisc,
                boardData
            ));
            return true;
        }

        private bool HandleOpponentStatusMessage(ProtocolMessage message, out string? errorReason)
        {
            errorReason = null;

            if (_clientState != ClientState.InGame)
            {
                errorReason = $"OPPONENT_STATUS přijat mimo aktivní hru ({_clientState}).";
                return false;
            }

            var player = message.GetParam("PLAYER");
            if (string.IsNullOrWhiteSpace(player) ||
                (!string.IsNullOrEmpty(_currentOpponent) && player != _currentOpponent))
            {
                errorReason = $"OPPONENT_STATUS obsahuje neplatného hráče: '{player}'.";
                return false;
            }

            var statusRaw = message.GetParam("STATUS")?.ToUpperInvariant();
            PlayerStatus status;
            switch (statusRaw)
            {
                case "SHORT_DROP":
                    status = PlayerStatus.ShortDrop;
                    break;
                case "LONG_DROP":
                    status = PlayerStatus.LongDrop;
                    break;
                case "RECONNECTED":
                    status = PlayerStatus.Reconnected;
                    break;
                default:
                    errorReason = $"OPPONENT_STATUS obsahuje neplatný STATUS: '{statusRaw}'.";
                    return false;
            }

            var turn = message.GetParam("TURN") ?? string.Empty;
            if (status == PlayerStatus.Reconnected &&
                (string.IsNullOrWhiteSpace(turn) || !IsValidGameParticipant(turn)))
            {
                errorReason = $"OPPONENT_STATUS (RECONNECTED) obsahuje neplatný TURN: '{turn}'.";
                return false;
            }

            _lastServerActivity = DateTime.UtcNow;
            if (status == PlayerStatus.LongDrop)
            {
                _clientState = ClientState.Lobby;
                _currentOpponent = string.Empty;
                _hasPendingRoomRequest = false;
                _logger.Warning("Game", $"Opponent '{player}' long drop detected. Returning to Lobby.");
            }
            else if (status == PlayerStatus.ShortDrop)
            {
                _logger.Warning("Game", $"Opponent '{player}' short drop detected (game paused).");
            }
            else if (status == PlayerStatus.Reconnected)
            {
                _logger.Info("Game", $"Opponent '{player}' reconnected. Current turn: '{turn}'.");
            }

            MarkRecoveredIfNeeded();
            OpponentStatusChanged?.Invoke(new OpponentStatusInfo(player, status, turn));
            return true;
        }

        public void Dispose()
        {
            _ = DisconnectInternalAsync(sendDisconnect: _isConnected && !_isReconnecting);
        }
    }
}
