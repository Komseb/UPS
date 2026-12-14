#include "Player.hpp"
#include <sstream>
#include <cstring>

Player::Player(const std::string& nickname, const struct sockaddr_in& addr)
    : nickname_(nickname),
      address_(addr),
      state_(PlayerState::LOBBY),
      room_id_(-1),
      symbol_(Cell::EMPTY),
      error_count_(0),
      last_activity_(std::chrono::steady_clock::now()) {
}

void Player::updateAddress(const struct sockaddr_in& new_addr) {
    address_ = new_addr;
}

std::string Player::getEndpointString() const {
    return endpointToString(address_);
}

std::string Player::endpointToString(const struct sockaddr_in& addr) {
    char ip_str[INET_ADDRSTRLEN];
    inet_ntop(AF_INET, &(addr.sin_addr), ip_str, INET_ADDRSTRLEN);
    int port = ntohs(addr.sin_port);

    std::ostringstream ss;
    ss << ip_str << ":" << port;
    return ss.str();
}

void Player::updateActivity() {
    last_activity_ = std::chrono::steady_clock::now();
}

long long Player::getSecondsSinceLastActivity() const {
    auto now = std::chrono::steady_clock::now();
    return std::chrono::duration_cast<std::chrono::seconds>(now - last_activity_).count();
}
