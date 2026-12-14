#ifndef PLAYER_HPP
#define PLAYER_HPP

#include <string>
#include <chrono>
#include <netinet/in.h>
#include <arpa/inet.h>
#include "GameEngine.hpp"


enum class PlayerState {
    LOBBY,       //pripojen, je v lobby
    IN_ROOM,     //ceka v roomce
    IN_GAME,     //hraje
    DISCONNECTED //odpojen/preruseno spojeni
};

class Player {
public:
    Player(const std::string& nickname, const struct sockaddr_in& addr);

    const std::string& getNickname() const { return nickname_; }
    const struct sockaddr_in& getAddress() const { return address_; }
    void updateAddress(const struct sockaddr_in& new_addr);

    //endpoint jako: 127.0.0.1:54321
    std::string getEndpointString() const;
    static std::string endpointToString(const struct sockaddr_in& addr);

    PlayerState getState() const { return state_; }
    void setState(PlayerState state) { state_ = state; }

    PlayerState getPreviousState() const { return previous_state_; }
    void setPreviousState(PlayerState state) { previous_state_ = state; }
    void markDisconnected();
    void restoreState();
    long long getSecondsDisconnected() const;
    static std::string stateToString(PlayerState state);

    //-1 == neni v mistnosti
    int getRoomId() const { return room_id_; }
    void setRoomId(int id) { room_id_ = id; }

    Cell getSymbol() const { return symbol_; }
    void setSymbol(Cell symbol) { symbol_ = symbol; }

    // aktivita pro disconnect/drop komunikace
    void updateActivity();
    long long getSecondsSinceLastActivity() const;

    int getErrorCount() const { return error_count_; }
    void incrementErrorCount() { error_count_++; }
    void resetErrorCount() { error_count_ = 0; }

private:
    std::string nickname_;
    struct sockaddr_in address_;
    PlayerState state_;
    PlayerState previous_state_;
    int room_id_;
    Cell symbol_;
    int error_count_;
    std::chrono::steady_clock::time_point last_activity_;
    std::chrono::steady_clock::time_point disconnected_since_;
};

#endif // PLAYER_HPP
