#include <iostream>
#include <string>
#include <cstdlib>
#include "Server.hpp"

int main(int argc, char* argv[]) {
    std::string ip_address = "127.0.0.1";
    int port = Server::DEFAULT_PORT;
    int max_rooms = Server::DEFAULT_MAX_ROOMS;
    int max_players = Server::DEFAULT_MAX_PLAYERS;
    int worker_threads = Server::DEFAULT_WORKER_THREADS;

    if (argc >= 3) {
        ip_address = argv[1];
        port = std::atoi(argv[2]);
    } else {
        std::cout << "Usage: " << argv[0] << " <IP> <PORT> [MAX_ROOMS] [MAX_PLAYERS] [WORKER_THREADS]\n";
        std::cout << "Using default address: " << ip_address << ":" << port << "\n";
    }

    if (argc >= 4) {
        max_rooms = std::atoi(argv[3]);
    }
    if (argc >= 5) {
        max_players = std::atoi(argv[4]);
    }
    if (argc >= 6) {
        worker_threads = std::atoi(argv[5]);
    }

    if (port <= 0 || port > 65535) {
        std::cerr << "Error: Invalid port number: " << port << "\n";
        return 1;
    }

    if (max_rooms <= 0 || max_players <= 0 || worker_threads <= 0) {
        std::cerr << "Error: Limits for rooms, players, and worker threads must be greater than 0.\n";
        return 1;
    }

    Server server(ip_address, port, max_rooms, max_players, worker_threads);
    if (!server.start()) {
        std::cerr << "Error: Failed to start server.\n";
        return 1;
    }

    return 0;
}