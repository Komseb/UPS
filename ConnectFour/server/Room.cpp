#include "Room.hpp"

Room::Room(int id, const std::string& name, Player* creator)
    : id_(id),
      name_(name),
      state_(RoomState::WAITING_FOR_PLAYER),
      player1_(creator),
      player2_(nullptr),
      current_turn_(Cell::PLAYER_1) {
    if (player1_ != nullptr) {
        player1_->setRoomId(id_);
        player1_->setState(PlayerState::IN_ROOM);
        player1_->setSymbol(Cell::PLAYER_1);
    }
}

int Room::getPlayerCount() const {
    int count = 0;
    if (player1_ != nullptr) count++;
    if (player2_ != nullptr) count++;
    return count;
}

Player* Room::getOpponent(const Player* player) const {
    if (player == player1_) return player2_;
    if (player == player2_) return player1_;
    return nullptr;
}

Player* Room::getCurrentPlayer() const {
    if (current_turn_ == Cell::PLAYER_1) return player1_;
    if (current_turn_ == Cell::PLAYER_2) return player2_;
    return nullptr;
}

bool Room::addPlayer(Player* player) {
    if (player == nullptr || isFull()) {
        return false;
    }

    if (player1_ == nullptr) {
        player1_ = player;
        player1_->setRoomId(id_);
        player1_->setState(PlayerState::IN_ROOM);
        player1_->setSymbol(Cell::PLAYER_1);
    } else if (player2_ == nullptr) {
        player2_ = player;
        player2_->setRoomId(id_);
        player2_->setState(PlayerState::IN_ROOM);
        player2_->setSymbol(Cell::PLAYER_2);
    }

    return true;
}

bool Room::removePlayer(const Player* player) {
    if (player == nullptr) {
        return false;
    }

    if (player1_ == player) {
        //hrac1 odesel -> hrac2 se posune a ceka na protihrace
        player1_ = player2_;
        player2_ = nullptr;

        if (player1_ != nullptr) {
            player1_->setSymbol(Cell::PLAYER_1);
            player1_->setState(PlayerState::IN_ROOM);
            state_ = RoomState::WAITING_FOR_PLAYER;
        } else {
            state_ = RoomState::FINISHED;
        }

        game_.reset();
        return true;
    }

    if (player2_ == player) {
        //to same ale opacne
        player2_ = nullptr;
        if (player1_ != nullptr) {
            player1_->setState(PlayerState::IN_ROOM);
        }
        state_ = RoomState::WAITING_FOR_PLAYER;
        game_.reset();
        return true;
    }

    return false;
}

void Room::startGame() {
    if (!isFull()) {
        return;
    }

    game_.reset();
    player1_->setSymbol(Cell::PLAYER_1);
    player2_->setSymbol(Cell::PLAYER_2);
    player1_->setState(PlayerState::IN_GAME);
    player2_->setState(PlayerState::IN_GAME);

    current_turn_ = Cell::PLAYER_1;// vzdy zacina turn vlastnik roomky/hrac1
    state_ = RoomState::PLAYING;
}

void Room::switchTurn() {
    current_turn_ = (current_turn_ == Cell::PLAYER_1) ? Cell::PLAYER_2 : Cell::PLAYER_1;
}
