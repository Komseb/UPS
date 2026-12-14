#include "Player.hpp"
#include <sstream>
#include <cstring>

Player::Player(const std::string& nickname, const struct sockaddr_in& addr)
    : nickname_(nickname),
      address_(addr),
      state_(PlayerState::LOBBY),
      previous_state_(PlayerState::LOBBY),
      room_id_(-1),
      symbol_(Cell::EMPTY),
      error_count_(0),
      last_activity_(std::chrono::steady_clock::now()),
      disconnected_since_(std::chrono::steady_clock::now()) {
}

void Player::updateAddress(const struct sockaddr_in& new_addr) {
    address_ = new_addr;
}

void Player::markDisconnected() {
    if (state_ != PlayerState::DISCONNECTED) {
        previous_state_ = state_;
        state_ = PlayerState::DISCONNECTED;
        disconnected_since_ = std::chrono::steady_clock::now();
    }
}

void Player::restoreState() {
    if (state_ == PlayerState::DISCONNECTED) {
        state_ = previous_state_;
    }
    updateActivity();
}

long long Player::getSecondsDisconnected() const {
    if (state_ != PlayerState::DISCONNECTED) return 0;
    auto now = std::chrono::steady_clock::now();
    return std::chrono::duration_cast<std::chrono::seconds>(now - disconnected_since_).count();
}

std::string Player::stateToString(PlayerState state) {
    switch (state) {
        case PlayerState::LOBBY:        return "LOBBY";
        case PlayerState::IN_ROOM:      return "IN_ROOM";
        case PlayerState::IN_GAME:      return "IN_GAME";
        case PlayerState::DISCONNECTED: return "DISCONNECTED";
        default:                        return "LOBBY";
    }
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
