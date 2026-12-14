#ifndef ROOM_HPP
#define ROOM_HPP

#include <string>
#include "Player.hpp"
#include "GameEngine.hpp"

enum class RoomState {
    WAITING_FOR_PLAYER, //1/2 hracu
    PLAYING,
    FINISHED //vyhra/remiza
};

class Room {
public:
    static constexpr int MAX_PLAYERS = 2;

    Room(int id, const std::string& name, Player* creator);

    int getId() const { return id_; }
    const std::string& getName() const { return name_; }

    RoomState getState() const { return state_; }
    void setState(RoomState state) { state_ = state; }

    int getPlayerCount() const;
    bool isFull() const { return player1_ != nullptr && player2_ != nullptr; }
    bool isEmpty() const { return player1_ == nullptr && player2_ == nullptr; }

    Player* getPlayer1() const { return player1_; }
    Player* getPlayer2() const { return player2_; }

    //vrati/najde protihrace k hraci v parametru/null pokud neni
    Player* getOpponent(const Player* player) const;

    Player* getCurrentPlayer() const;

    //prida hrace k mistnosti
    bool addPlayer(Player* player);

    //odebere hrace
    bool removePlayer(const Player* player);

    GameEngine& getGame() { return game_; }
    const GameEngine& getGame() const { return game_; }

    void startGame();

    void switchTurn();

    Cell getCurrentTurn() const { return current_turn_; }

private:
    int id_;
    std::string name_;
    RoomState state_;
    Player* player1_;
    Player* player2_;
    Cell current_turn_;
    GameEngine game_;
};

#endif // ROOM_HPP
