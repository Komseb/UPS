#include "Server.hpp"
#include <iostream>
#include <sstream>
#include <cstring>
#include <unistd.h>
#include <arpa/inet.h>
#include <sys/socket.h>
#include <sys/select.h>
#include <csignal>
#include <vector>

namespace {
    //global pro interrupt signaly pro korektni ukonceni serveru
    volatile sig_atomic_t g_running = 1;

    void handleSignal(int sig) {
        (void)sig;
        g_running = 0;
    }

    std::string sanitizeProtocolValue(const std::string& input) {
        std::string out;
        out.reserve(input.size());
        for (unsigned char c : input) {
            if (c == '|') {
                out.push_back('/');
            } else if (c >= 32 && c != 127) {
                out.push_back(static_cast<char>(c));
            }
        }
        return out;
    }

    bool containsForbiddenProtocolChars(const std::string& value) {
        for (unsigned char c : value) {
            if (c < 32 || c == 127 || c == '|' || c == ':' || c == ',') {
                return true;
            }
        }
        return false;
    }

    std::string sanitizeForLog(const std::string& raw) {
        const size_t max_len = 80;
        std::string out;
        size_t len = raw.size() < max_len ? raw.size() : max_len;
        out.reserve(len + 3);
        for (size_t i = 0; i < len; ++i) {
            unsigned char c = static_cast<unsigned char>(raw[i]);
            if (c >= 32 && c < 127) {
                out.push_back(static_cast<char>(c));
            } else {
                out.push_back('.');
            }
        }
        if (raw.size() > max_len) {
            out += "...";
        }
        return out;
    }
}

Server::Server(const std::string& ip, int port, int max_rooms, int max_players, int worker_threads)
    : ip_address_(ip),
      port_(port),
      max_rooms_(max_rooms),
      max_players_(max_players),
      worker_count_(worker_threads > 0 ? worker_threads : DEFAULT_WORKER_THREADS),
      server_socket_(-1),
      running_(false),
      next_room_id_(1) {
}

Server::~Server() {
    stop();

    std::lock_guard<std::mutex> lock(state_mutex_);

    //uvolneni mistnosti
    for (auto& pair : rooms_) {
        delete pair.second;
    }
    rooms_.clear();

    //uvolneni hracu
    for (auto& pair : players_by_endpoint_) {
        delete pair.second;
    }
    players_by_endpoint_.clear();
    players_by_nick_.clear();

    if (server_socket_ >= 0) {
        close(server_socket_);
        server_socket_ = -1;
    }
}

void Server::stop() {
    running_ = false;
    g_running = 0;

    // Probudime vsechna spici pracovni vlakna, aby se mohla ukoncit
    queue_cv_.notify_all();

    for (auto& worker : workers_) {
        if (worker.joinable()) {
            worker.join();
        }
    }
    workers_.clear();
}

bool Server::start() {
    //vytvoreni socketu UDP
    server_socket_ = socket(AF_INET, SOCK_DGRAM, 0);
    if (server_socket_ < 0) {
        std::cerr << "[SERVER ERROR] Cannot create UDP socket: " << strerror(errno) << "\n";
        return false;
    }

    //povoleni znovupouziti adresy
    int opt = 1;
    setsockopt(server_socket_, SOL_SOCKET, SO_REUSEADDR, &opt, sizeof(opt));

    struct sockaddr_in server_addr;
    std::memset(&server_addr, 0, sizeof(server_addr));
    server_addr.sin_family = AF_INET;
    server_addr.sin_port = htons(port_);

    if (inet_pton(AF_INET, ip_address_.c_str(), &server_addr.sin_addr) <= 0) {
        std::cerr << "[SERVER ERROR] Invalid IP address: " << ip_address_ << "\n";
        close(server_socket_);
        server_socket_ = -1;
        return false;
    }

    //bind socket na adresu
    if (bind(server_socket_, (struct sockaddr*)&server_addr, sizeof(server_addr)) < 0) {
        std::cerr << "[SERVER ERROR] Cannot bind socket to " << ip_address_ << ":" << port_ 
                  << " - " << strerror(errno) << "\n";
        close(server_socket_);
        server_socket_ = -1;
        return false;
    }

    //obsluha signalu
    std::signal(SIGINT, handleSignal);
    std::signal(SIGTERM, handleSignal);

    running_ = true;
    g_running = 1;

    // Spusteni pracovnich vlaken (Thread Pool)
    for (int i = 0; i < worker_count_; ++i) {
        workers_.emplace_back(&Server::workerLoop, this, i + 1);
    }

    std::cout << "========================================================\n";
    std::cout << "  Connect Four Server running on UDP " << ip_address_ << ":" << port_ << "\n";
    std::cout << "  Max rooms: " << max_rooms_ << " | Max players: " << max_players_  << " | Worker threads: " << worker_count_ << "\n";
    std::cout << "  Short drop: " << SHORT_DROP_SEC << " s | Reconnect window: "
              << RECONNECT_TIMEOUT_SEC << " s | Max errors: " << MAX_CLIENT_ERRORS << "\n";
    std::cout << "========================================================\n";

    run();
    stop();
    return true;
}

void Server::run() {
    char buffer[2048];

    while (running_ && g_running) {
        fd_set read_fds;
        FD_ZERO(&read_fds);
        FD_SET(server_socket_, &read_fds);

        //timeout 1s pro select, aby se pravidelne kontroloval heartbeat
        struct timeval tv;
        tv.tv_sec = 1;
        tv.tv_usec = 0;

        int activity = select(server_socket_ + 1, &read_fds, NULL, NULL, &tv);

        if (activity < 0) {
            if (errno == EINTR) {
                //preruseno signalem
                continue;
            }
            std::cerr << "[SERVER ERROR] select() error: " << strerror(errno) << "\n";
            break;
        }

        // Pokud jsou na socketu nová příchozí data, I/O vlákno je vloží do fronty (Producer)
        if (activity > 0 && FD_ISSET(server_socket_, &read_fds)) {
            struct sockaddr_in client_addr;
            socklen_t client_len = sizeof(client_addr);
            std::memset(&client_addr, 0, sizeof(client_addr));

            ssize_t received = recvfrom(server_socket_, buffer, sizeof(buffer) - 1, 0, (struct sockaddr*)&client_addr, &client_len);

            if (received > 0) {
                buffer[received] = '\0';
                IncomingPacket packet;
                packet.raw_data.assign(buffer, received);
                packet.client_addr = client_addr;

                {
                    std::lock_guard<std::mutex> lock(queue_mutex_);
                    packet_queue_.push(std::move(packet));
                }
                queue_cv_.notify_one();
            }
        }

        checkHeartbeats();
    }

    std::cout << "\n[SERVER] Shutting down server gracefully...\n";
}

void Server::workerLoop(int worker_id) {
    while (true) {
        IncomingPacket packet;
        {
            std::unique_lock<std::mutex> lock(queue_mutex_);
            queue_cv_.wait(lock, [this]() {
                return !packet_queue_.empty() || !running_ || !g_running;
            });

            if ((!running_ || !g_running) && packet_queue_.empty()) {
                return;
            }

            packet = std::move(packet_queue_.front());
            packet_queue_.pop();
        }

        handleIncomingData(packet.raw_data, packet.client_addr, worker_id);
    }
}

void Server::handleIncomingData(const std::string& raw, const struct sockaddr_in& client_addr, int worker_id) {
    std::string endpoint = Player::endpointToString(client_addr);

    //parsování probíhá paralelně mimo zámek stavu serveru
    Message msg;
    std::string error_reason;
    if (!Message::parse(raw, msg, error_reason)) {
        std::lock_guard<std::mutex> lock(state_mutex_);
        std::cerr << "[WORKER #" << worker_id << "][WARN " << endpoint << "] Malformed message: " << error_reason
                  << " | Raw: " << sanitizeForLog(raw) << "\n";

        Player* p = findPlayer(client_addr);
        if (p != nullptr) {
            recordClientError(p, -1, "Malformed message: " + error_reason);
            return;
        }

        sendError(-1, "Malformed message: " + error_reason, client_addr);
        return;
    }

    // Zámek stavu pro bezpečnou práci s hráči a místnostmi
    std::lock_guard<std::mutex> lock(state_mutex_);
    std::cout << "[WORKER #" << worker_id << "][RECV " << endpoint << "] " << msg.command << " (id: " << msg.message_id << ")\n";

    processMessage(msg, client_addr);
}

void Server::processMessage(const Message& msg, const struct sockaddr_in& client_addr) {
    //connect i pro neprihlaseneho usera
    if (msg.command == "CONNECT") {
        handleConnect(msg, client_addr);
        return;
    }

    //vyzaduje prihlaseneho uzivatele
    Player* player = findPlayer(client_addr);
    if (player == nullptr) {
        sendError(msg.message_id, "Not connected. Send CONNECT first.", client_addr);
        return;
    }

    if (player->getState() == PlayerState::DISCONNECTED && msg.command != "DISCONNECT") {
        restorePlayer(player, true);
    } else {
        player->updateActivity();
    }

    if (msg.command == "PING") {
        handlePing(msg, player);
    } else if (msg.command == "GET_ROOMS") {
        handleGetRooms(msg, player);
    } else if (msg.command == "CREATE_ROOM") {
        handleCreateRoom(msg, player);
    } else if (msg.command == "JOIN_ROOM") {
        handleJoinRoom(msg, player);
    } else if (msg.command == "LEAVE_ROOM") {
        handleLeaveRoom(msg, player);
    } else if (msg.command == "DROP") {
        handleDropToken(msg, player);
    } else if (msg.command == "DISCONNECT") {
        sendAck(msg.message_id, client_addr);
        disconnectPlayer(player, "Client requested disconnect");
    } else {
        recordClientError(player, msg.message_id, "Unknown command: " + msg.command);
        return;
    }
}

void Server::handleConnect(const Message& msg, const struct sockaddr_in& client_addr) {
    Player* existing = findPlayer(client_addr);

    if (!msg.has("USER")) {
        if (existing != nullptr) {
            recordClientError(existing, msg.message_id, "Missing USER parameter");
        } else {
            sendError(msg.message_id, "Missing USER parameter", client_addr);
        }
        return;
    }

    std::string nickname = msg.get("USER");
    if (nickname.empty() || nickname.size() > 24 || containsForbiddenProtocolChars(nickname)) {
        if (existing != nullptr) {
            recordClientError(existing, msg.message_id, "Invalid nickname");
        } else {
            sendError(msg.message_id, "Invalid nickname (1-24 chars, no | : , characters)", client_addr);
        }
        return;
    }

    std::string endpoint = Player::endpointToString(client_addr);

    if (existing != nullptr) {
        if (existing->getNickname() == nickname) {
            if (existing->getState() == PlayerState::DISCONNECTED) {
                restorePlayer(existing, false);
            } else {
                existing->updateActivity();
            }
            Message ack("ACK", msg.message_id);
            ack.set("STATE", Player::stateToString(existing->getState()));
            sendMessage(ack, client_addr);
            if (existing->getRoomId() != -1) sendGameSync(existing);
            return;
        } else {
            recordClientError(existing, msg.message_id, "Endpoint already registered with different nickname");
            return;
        }
    }

    // pokud je hrac s touto prezdivkou v kratkem vypadku, nebo se po nečekaném pádu klienta
    // okamzite pripoji ze stejne IP adresy zpatky do rozehrane hry/mistnosti, povolime reconnect z noveho portu
    auto nick_it = players_by_nick_.find(nickname);
    if (nick_it != players_by_nick_.end()) {
        Player* existing_by_nick = nick_it->second;
        bool is_disconnected = (existing_by_nick->getState() == PlayerState::DISCONNECTED);
        bool same_ip = (existing_by_nick->getAddress().sin_addr.s_addr == client_addr.sin_addr.s_addr);
        bool in_room_or_game = (existing_by_nick->getState() == PlayerState::IN_ROOM ||
                                existing_by_nick->getState() == PlayerState::IN_GAME);

        if (is_disconnected || (same_ip && in_room_or_game)) {
            struct sockaddr_in old_addr = existing_by_nick->getAddress();
            std::string old_endpoint = existing_by_nick->getEndpointString();

            players_by_endpoint_.erase(old_endpoint);
            existing_by_nick->updateAddress(client_addr);
            players_by_endpoint_[endpoint] = existing_by_nick;

            if (is_disconnected) {
                existing_by_nick->resetErrorCount();
                restorePlayer(existing_by_nick, false);
            } else {
                existing_by_nick->updateActivity();
                sendDisconnect("Session resumed from another client instance", old_addr);
                std::cout << "[SERVER] Player '" << nickname << "' resumed active session from "
                          << endpoint << " (previous endpoint: " << old_endpoint << ")\n";
            }

            Message ack("ACK", msg.message_id);
            ack.set("STATE", Player::stateToString(existing_by_nick->getState()));
            sendMessage(ack, client_addr);
            if (existing_by_nick->getRoomId() != -1) sendGameSync(existing_by_nick);
            return;
        }
        sendError(msg.message_id, "Nickname '" + nickname + "' is already in use", client_addr);
        return;
    }

    //kontrola, zda neni prekrocen limit hracu
    if ((int)players_by_endpoint_.size() >= max_players_) {
        sendError(msg.message_id, "Server is full (max players reached)", client_addr);
        return;
    }

    //vytvoreni noveho hrace
    Player* new_player = new Player(nickname, client_addr);
    players_by_endpoint_[endpoint] = new_player;
    players_by_nick_[nickname] = new_player;

    std::cout << "[SERVER] Player connected: '" << nickname << "' from " << endpoint << "\n";
    Message ack("ACK", msg.message_id);
    ack.set("STATE", "LOBBY");
    sendMessage(ack, client_addr);
}

Message Server::buildRoomsListMessage(int msg_id) const {
    Message response("ROOMS_LIST", msg_id);
    response.set("COUNT", (int)rooms_.size());

    int idx = 0;
    for (const auto& pair : rooms_) {
        const Room* room = pair.second;
        std::ostringstream val;
        val << room->getId() << "," << room->getName() << "," << room->getPlayerCount() << "," << Room::MAX_PLAYERS;
        response.set("ROOM_" + std::to_string(idx++), val.str());
    }

    return response;
}

void Server::broadcastRoomsListToLobby() {
    Message response = buildRoomsListMessage(-1);
    for (const auto& pair : players_by_endpoint_) {
        Player* p = pair.second;
        if (p != nullptr && p->getState() == PlayerState::LOBBY) {
            sendMessage(response, p);
        }
    }
}

void Server::handleGetRooms(const Message& msg, Player* player) {
    Message response = buildRoomsListMessage(msg.message_id);
    sendMessage(response, player);
}

void Server::handleCreateRoom(const Message& msg, Player* player) {
    if (player->getState() != PlayerState::LOBBY) {
        recordClientError(player, msg.message_id, "Cannot create room: not in lobby");
        return;
    }

    if ((int)rooms_.size() >= max_rooms_) {
        sendError(msg.message_id, "Cannot create room: max rooms limit reached", player->getAddress());
        return;
    }

    std::string room_name = msg.has("ROOM") ? msg.get("ROOM") : ("Room " + std::to_string(next_room_id_));
    if (room_name.empty() || room_name.size() > 32 || containsForbiddenProtocolChars(room_name)) {
        recordClientError(player, msg.message_id, "Invalid room name");
        return;
    }

    int room_id = next_room_id_++;

    Room* room = new Room(room_id, room_name, player);
    rooms_[room_id] = room;

    std::cout << "[SERVER] Room #" << room_id << " ('" << room_name << "') created by '" 
              << player->getNickname() << "'\n";

    Message ack("ACK", msg.message_id);
    ack.set("ROOMID", room_id);
    sendMessage(ack, player);

    broadcastRoomsListToLobby();
}

void Server::handleJoinRoom(const Message& msg, Player* player) {
    if (player->getState() != PlayerState::LOBBY) {
        recordClientError(player, msg.message_id, "Cannot join room: not in lobby");
        return;
    }

    if (!msg.has("ROOMID")) {
        recordClientError(player, msg.message_id, "Missing ROOMID parameter");
        return;
    }

    int room_id = -1;
    if (!msg.tryGetInt("ROOMID", room_id) || room_id <= 0) {
        recordClientError(player, msg.message_id, "Invalid ROOMID parameter");
        return;
    }

    auto it = rooms_.find(room_id);
    if (it == rooms_.end()) {
        sendError(msg.message_id, "Room #" + std::to_string(room_id) + " not found", player->getAddress());
        return;
    }

    Room* room = it->second;
    if (room->isFull()) {
        sendError(msg.message_id, "Room #" + std::to_string(room_id) + " is already full", player->getAddress());
        return;
    }

    if (!room->addPlayer(player)) {
        sendError(msg.message_id, "Failed to join room", player->getAddress());
        return;
    }

    Message ack("ACK", msg.message_id);
    ack.set("ROOMID", room_id);
    sendMessage(ack, player);

    std::cout << "[SERVER] Player '" << player->getNickname() << "' joined room #" << room_id << "\n";

    //pokud jsou v roomce 2 hrraci -> start
    if (room->isFull()) {
        room->startGame();
        Player* p1 = room->getPlayer1();
        Player* p2 = room->getPlayer2();

        // oznameni pro hrace 1
        Message start1("GAME_START");
        start1.set("OPPONENT", p2->getNickname());
        start1.set("TURN", p1->getNickname()); // Hráč 1 začíná
        sendMessage(start1, p1);

        //pro hrace 2
        Message start2("GAME_START");
        start2.set("OPPONENT", p1->getNickname());
        start2.set("TURN", p1->getNickname());
        sendMessage(start2, p2);

        std::cout << "[SERVER] Game started in room #" << room_id << " (" << p1->getNickname() << " vs " << p2->getNickname() << ")\n";
    }

    broadcastRoomsListToLobby();
}

void Server::handleLeaveRoom(const Message& msg, Player* player) {
    int room_id = player->getRoomId();
    if (room_id == -1) {
        // Hráč již v místnosti není (např. místnost byla uzavřena po skončení hry)
        player->setState(PlayerState::LOBBY);
        player->setSymbol(Cell::EMPTY);
        sendAck(msg.message_id, player->getAddress());
        return;
    }

    bool room_closed = false;
    auto it = rooms_.find(room_id);
    if (it != rooms_.end()) {
        Room* room = it->second;
        Player* opponent = room->getOpponent(player);

        // Pokud v místnosti byl protihráč, ukončíme hru v jeho prospěch a vrátíme ho do lobby
        if (opponent != nullptr) {
            opponent->setRoomId(-1);
            opponent->setSymbol(Cell::EMPTY);
            if (opponent->getState() == PlayerState::DISCONNECTED) {
                opponent->setPreviousState(PlayerState::LOBBY);
            } else {
                opponent->setState(PlayerState::LOBBY);
                Message go("GAME_OVER");
                go.set("WINNER", opponent->getNickname());
                go.set("DRAW", "0");
                sendMessage(go, opponent);
            }
        }

        // Místnost kompletně zrušíme
        delete room;
        rooms_.erase(it);
        room_closed = true;
        std::cout << "[SERVER] Room #" << room_id << " closed because player '"
                  << player->getNickname() << "' left.\n";
    }

    player->setRoomId(-1);
    player->setState(PlayerState::LOBBY);
    player->setSymbol(Cell::EMPTY);

    sendAck(msg.message_id, player->getAddress());

    if (room_closed) {
        broadcastRoomsListToLobby();
    }
}

void Server::handleDropToken(const Message& msg, Player* player) {
    if (player->getState() != PlayerState::IN_GAME) {
        recordClientError(player, msg.message_id, "Cannot drop token: not in an active game");
        return;
    }

    int room_id = player->getRoomId();
    auto it = rooms_.find(room_id);
    if (it == rooms_.end()) {
        sendError(msg.message_id, "Room not found", player->getAddress());
        return;
    }

    Room* room = it->second;
    Player* opponent = room->getOpponent(player);
    if (opponent != nullptr && opponent->getState() == PlayerState::DISCONNECTED) {
        sendError(msg.message_id, "Game is paused: opponent is temporarily disconnected", player->getAddress());
        return;
    }

    if (room->getCurrentPlayer() != player) {
        recordClientError(player, msg.message_id, "Not your turn");
        return;
    }

    if (!msg.has("COLUMN")) {
        recordClientError(player, msg.message_id, "Missing COLUMN parameter");
        return;
    }

    int col = -1;
    if (!msg.tryGetInt("COLUMN", col)) {
        recordClientError(player, msg.message_id, "Invalid COLUMN parameter");
        return;
    }

    if (!room->getGame().isValidMove(col)) {
        recordClientError(player, msg.message_id, "Invalid column or column is full");
        return;
    }

    int row = room->getGame().dropToken(col, player->getSymbol());
    if (row < 0) {
        recordClientError(player, msg.message_id, "Engine rejected the move");
        return;
    }

    sendAck(msg.message_id, player->getAddress());

    GameState state = room->getGame().getState();

    if (state == GameState::WON_PLAYER_1 || state == GameState::WON_PLAYER_2) {

        Message update("BOARD_UPDATE");
        update.set("COL", col);
        update.set("ROW", row);
        update.set("PLAYER", player->getNickname());
        update.set("NEXT_TURN", "");
        sendMessage(update, player);
        if (opponent != nullptr) sendMessage(update, opponent);

        Message go("GAME_OVER");
        go.set("WINNER", player->getNickname());
        go.set("DRAW", "0");
        sendMessage(go, player);
        if (opponent != nullptr) sendMessage(go, opponent);

        std::cout << "[SERVER] Game in room #" << room_id << " finished. Winner: " 
                  << player->getNickname() << ". Closing room.\n";

        // Vrátíme oba hráče do stavu LOBBY a smažeme dohranou místnost
        player->setRoomId(-1);
        player->setState(PlayerState::LOBBY);
        player->setSymbol(Cell::EMPTY);
        if (opponent != nullptr) {
            opponent->setRoomId(-1);
            opponent->setState(PlayerState::LOBBY);
            opponent->setSymbol(Cell::EMPTY);
        }
        delete room;
        rooms_.erase(it);
        broadcastRoomsListToLobby();

    } else if (state == GameState::DRAW) {

        Message update("BOARD_UPDATE");
        update.set("COL", col);
        update.set("ROW", row);
        update.set("PLAYER", player->getNickname());
        update.set("NEXT_TURN", "");
        sendMessage(update, player);
        if (opponent != nullptr) sendMessage(update, opponent);

        Message go("GAME_OVER");
        go.set("WINNER", "");
        go.set("DRAW", "1");
        sendMessage(go, player);
        if (opponent != nullptr) sendMessage(go, opponent);

        std::cout << "[SERVER] Game in room #" << room_id << " ended in a DRAW. Closing room.\n";

        // Vrátíme oba hráče do stavu LOBBY a smažeme dohranou místnost
        player->setRoomId(-1);
        player->setState(PlayerState::LOBBY);
        player->setSymbol(Cell::EMPTY);
        if (opponent != nullptr) {
            opponent->setRoomId(-1);
            opponent->setState(PlayerState::LOBBY);
            opponent->setSymbol(Cell::EMPTY);
        }
        delete room;
        rooms_.erase(it);
        broadcastRoomsListToLobby();

    } else {

        room->switchTurn();
        Player* next_player = room->getCurrentPlayer();
        std::string next_turn_nick = (next_player != nullptr) ? next_player->getNickname() : "";

        Message update("BOARD_UPDATE");
        update.set("COL", col);
        update.set("ROW", row);
        update.set("PLAYER", player->getNickname());
        update.set("NEXT_TURN", next_turn_nick);

        sendMessage(update, player);
        if (opponent != nullptr) sendMessage(update, opponent);
    }
}

void Server::handlePing(const Message& msg, Player* player) {
    sendAck(msg.message_id, player->getAddress());
}

void Server::sendMessage(const Message& msg, const struct sockaddr_in& addr) {
    if (server_socket_ < 0) return;

    std::string serialized = msg.serialize();
    sendto(server_socket_, serialized.c_str(), serialized.length(), 0,
           (const struct sockaddr*)&addr, sizeof(addr));
}

void Server::sendMessage(const Message& msg, const Player* player) {
    if (player != nullptr) {
        sendMessage(msg, player->getAddress());
    }
}

void Server::sendAck(int msg_id, const struct sockaddr_in& addr) {
    Message ack("ACK", msg_id);
    sendMessage(ack, addr);
}

void Server::sendError(int msg_id, const std::string& error_text, const struct sockaddr_in& addr) {
    Message err("ERROR", msg_id);
    err.set("MSG", sanitizeProtocolValue(error_text));
    sendMessage(err, addr);
}

void Server::sendDisconnect(const std::string& reason, const struct sockaddr_in& addr) {
    Message msg("DISCONNECT");
    msg.set("REASON", sanitizeProtocolValue(reason));
    sendMessage(msg, addr);
}

bool Server::recordClientError(Player* player, int msg_id, const std::string& error_text) {
    if (player == nullptr) {
        return false;
    }

    player->incrementErrorCount();
    int count = player->getErrorCount();

    if (count >= MAX_CLIENT_ERRORS) {
        std::string kick_reason = "Exceeded maximum allowed protocol errors ("
            + std::to_string(count) + "/" + std::to_string(MAX_CLIENT_ERRORS)
            + "). Last error: " + error_text;
        disconnectPlayer(player, kick_reason);
        return true;
    }

    sendError(msg_id,
              error_text + " (error " + std::to_string(count) + "/" + std::to_string(MAX_CLIENT_ERRORS) + ")",
              player->getAddress());
    return false;
}

void Server::sendGameSync(const Player* player) {
    if (player == nullptr || player->getRoomId() == -1) return;
    auto it = rooms_.find(player->getRoomId());
    if (it == rooms_.end()) return;

    const Room* room = it->second;
    Message sync("GAME_SYNC");
    sync.set("STATE", Player::stateToString(player->getState()));
    sync.set("ROOM", room->getName());

    if (room->getState() == RoomState::PLAYING) {
        const Player* opponent = room->getOpponent(player);
        const Player* p1 = room->getPlayer1();
        const Player* current = room->getCurrentPlayer();

        sync.set("OPPONENT", opponent != nullptr ? opponent->getNickname() : "");
        sync.set("STARTING_PLAYER", p1 != nullptr ? p1->getNickname() : "");
        sync.set("TURN", current != nullptr ? current->getNickname() : "");
        sync.set("OPPONENT_DISCONNECTED",
                 (opponent != nullptr && opponent->getState() == PlayerState::DISCONNECTED) ? "1" : "0");
        sync.set("BOARD", room->getGame().serializeBoard());
    }
    sendMessage(sync, player);
}

void Server::sendOpponentStatus(const Player* target, const std::string& status,
                                const std::string& player_nick, const std::string& turn_nick) {
    if (target == nullptr || target->getState() == PlayerState::DISCONNECTED) return;

    Message msg("OPPONENT_STATUS");
    msg.set("STATUS", status);
    msg.set("PLAYER", player_nick);
    if (!turn_nick.empty()) {
        msg.set("TURN", turn_nick);
    }
    sendMessage(msg, target);
}

void Server::restorePlayer(Player* player, bool send_sync) {
    if (player == nullptr) return;
    player->restoreState();
    std::cout << "[SERVER] Player '" << player->getNickname() << "' reconnected.\n";

    if (player->getRoomId() != -1) {
        auto it = rooms_.find(player->getRoomId());
        if (it != rooms_.end()) {
            Room* room = it->second;
            Player* opponent = room->getOpponent(player);
            Player* current = room->getCurrentPlayer();
            std::string turn_nick = (current != nullptr) ? current->getNickname() : "";
            sendOpponentStatus(opponent, "RECONNECTED", player->getNickname(), turn_nick);
            if (send_sync) sendGameSync(player);
        } else {
            player->setRoomId(-1);
            player->setState(PlayerState::LOBBY);
            player->setSymbol(Cell::EMPTY);
        }
    }
}

void Server::checkHeartbeats() {
    std::lock_guard<std::mutex> lock(state_mutex_);
    std::vector<Player*> short_dropped;
    std::vector<Player*> long_dropped;

    for (const auto& pair : players_by_endpoint_) {
        Player* player = pair.second;
        if (player->getState() != PlayerState::DISCONNECTED) {
            if (player->getSecondsSinceLastActivity() >= SHORT_DROP_SEC) {
                short_dropped.push_back(player);
            }
        } else if (player->getSecondsDisconnected() >= RECONNECT_TIMEOUT_SEC) {
            long_dropped.push_back(player);
        }
    }

    for (Player* player : short_dropped) {
        player->markDisconnected();
        std::cout << "[SERVER] Player '" << player->getNickname()
                  << "' short disconnect (waiting " << RECONNECT_TIMEOUT_SEC << " s).\n";
        if (player->getRoomId() != -1) {
            auto it = rooms_.find(player->getRoomId());
            if (it != rooms_.end()) {
                sendOpponentStatus(it->second->getOpponent(player), "SHORT_DROP", player->getNickname());
            }
        }
    }

    for (Player* player : long_dropped) {
        disconnectPlayer(player, "Long disconnect timeout (15s reconnect window expired)", true);
    }
}

void Server::disconnectPlayer(Player* player, const std::string& reason, bool is_long_drop) {
    if (player == nullptr) return;

    std::cout << "[SERVER] Disconnecting player '" << player->getNickname() 
              << "' (" << player->getEndpointString() << "): " << reason << "\n";

    bool room_closed = false;
    if (player->getRoomId() != -1) {
        int room_id = player->getRoomId();
        auto it = rooms_.find(room_id);
        if (it != rooms_.end()) {
            Room* room = it->second;
            Player* opponent = room->getOpponent(player);

            if (opponent != nullptr) {
                opponent->setRoomId(-1);
                opponent->setSymbol(Cell::EMPTY);
                if (opponent->getState() == PlayerState::DISCONNECTED) {
                    opponent->setPreviousState(PlayerState::LOBBY);
                } else {
                    opponent->setState(PlayerState::LOBBY);
                    if (is_long_drop) {
                        sendOpponentStatus(opponent, "LONG_DROP", player->getNickname());
                    } else {
                        Message go("GAME_OVER");
                        go.set("WINNER", opponent->getNickname());
                        go.set("DRAW", "0");
                        sendMessage(go, opponent);
                    }
                }
            }

            delete room;
            rooms_.erase(it);
            room_closed = true;
            std::cout << "[SERVER] Room #" << room_id << " closed due to player disconnect.\n";
        }
    }

    if (reason != "Client requested disconnect") {
        sendDisconnect(reason, player->getAddress());
    }

    players_by_nick_.erase(player->getNickname());
    players_by_endpoint_.erase(player->getEndpointString());

    delete player;

    if (room_closed) {
        broadcastRoomsListToLobby();
    }
}

Player* Server::findPlayer(const struct sockaddr_in& addr) {
    std::string endpoint = Player::endpointToString(addr);
    auto it = players_by_endpoint_.find(endpoint);
    if (it != players_by_endpoint_.end()) {
        return it->second;
    }
    return nullptr;
}

void Server::cleanupRoomIfEmpty(int room_id) {
    auto it = rooms_.find(room_id);
    if (it != rooms_.end() && it->second->isEmpty()) {
        std::cout << "[SERVER] Room #" << room_id << " is now empty and was removed.\n";
        delete it->second;
        rooms_.erase(it);
    }
}
