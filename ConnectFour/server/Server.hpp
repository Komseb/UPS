#ifndef SERVER_HPP
#define SERVER_HPP

#include <string>
#include <map>
#include <vector>
#include <queue>
#include <thread>
#include <mutex>
#include <condition_variable>
#include <atomic>
#include <netinet/in.h>
#include "Player.hpp"
#include "Room.hpp"
#include "Protocol.hpp"

// Struktura pro předání přijatého UDP datagramu do fronty pro pracovní vlákna
struct IncomingPacket {
    std::string raw_data;
    struct sockaddr_in client_addr;
};

class Server {
public:
    static constexpr int DEFAULT_PORT = 10000;
    static constexpr int DEFAULT_MAX_ROOMS = 10;
    static constexpr int DEFAULT_MAX_PLAYERS = 20;
    static constexpr int DEFAULT_WORKER_THREADS = 4;
    static constexpr int SHORT_DROP_SEC = 5;         // detekce kratkeho vypadku
    static constexpr int RECONNECT_TIMEOUT_SEC = 15; // okno pro zotaveni (15s)
    static constexpr int MAX_CLIENT_ERRORS = 5; //max nevalidnich sprav pred kick

    Server(const std::string& ip, int port, 
           int max_rooms = DEFAULT_MAX_ROOMS, 
           int max_players = DEFAULT_MAX_PLAYERS,
           int worker_threads = DEFAULT_WORKER_THREADS);
    ~Server();

    //spusti server, vytvori socket a spusti hlavni smycku
    bool start();

    void stop();

private:
    std::string ip_address_;
    int port_;
    int max_rooms_;
    int max_players_;
    int worker_count_;

    int server_socket_;
    std::atomic<bool> running_;

    // Thread pool a fronta příchozích paketů (Producer-Consumer)
    std::vector<std::thread> workers_;
    std::queue<IncomingPacket> packet_queue_;
    std::mutex queue_mutex_;
    std::condition_variable queue_cv_;

    // Mutex chránící sdílený stav serveru (hráči a místnosti)
    std::mutex state_mutex_;

    //sprava hracu a mistnosti
    //pro hrace je klic ip:port, pro mistnosti je klic id
    std::map<std::string, Player*> players_by_endpoint_;
    std::map<std::string, Player*> players_by_nick_;
    std::map<int, Room*> rooms_;
    int next_room_id_;

    void run();
    void workerLoop(int worker_id);

    void handleIncomingData(const std::string& raw, const struct sockaddr_in& client_addr, int worker_id);

    void processMessage(const Message& msg, const struct sockaddr_in& client_addr);
    void handleConnect(const Message& msg, const struct sockaddr_in& client_addr);
    void handleGetRooms(const Message& msg, Player* player);
    void handleCreateRoom(const Message& msg, Player* player);
    void handleJoinRoom(const Message& msg, Player* player);
    void handleLeaveRoom(const Message& msg, Player* player);
    void handleDropToken(const Message& msg, Player* player);
    void handlePing(const Message& msg, Player* player);

    void sendMessage(const Message& msg, const struct sockaddr_in& addr);
    void sendMessage(const Message& msg, const Player* player);
    void sendAck(int msg_id, const struct sockaddr_in& addr);
    void sendError(int msg_id, const std::string& error_text, const struct sockaddr_in& addr);
    void sendDisconnect(const std::string& reason, const struct sockaddr_in& addr);
    void sendGameSync(const Player* player);
    void sendOpponentStatus(const Player* target, const std::string& status,
                            const std::string& player_nick, const std::string& turn_nick = "");
    Message buildRoomsListMessage(int msg_id = -1) const;
    void broadcastRoomsListToLobby();

    bool recordClientError(Player* player, int msg_id, const std::string& error_text);
    void checkHeartbeats();
    void restorePlayer(Player* player, bool send_sync);

    void disconnectPlayer(Player* player, const std::string& reason, bool is_long_drop = false);

    Player* findPlayer(const struct sockaddr_in& addr);

    void cleanupRoomIfEmpty(int room_id);
};

#endif // SERVER_HPP

