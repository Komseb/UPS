#include "GameEngine.hpp"
#include <sstream>

GameEngine::GameEngine() {
    reset();
}

void GameEngine::reset() {
    for (int r = 0; r < ROWS; ++r) {
        for (int c = 0; c < COLUMNS; ++c) {
            board_[r][c] = Cell::EMPTY;
        }
    }
    state_ = GameState::WAITING_FOR_PLAYERS;
    move_count_ = 0;
}

bool GameEngine::isValidMove(int column) const {
    if (column < 0 || column >= COLUMNS) {
        return false;
    }
    return board_[0][column] == Cell::EMPTY;
}

int GameEngine::dropToken(int column, Cell player) {
    if (!isValidMove(column)) {
        return -1;
    }
    if (player != Cell::PLAYER_1 && player != Cell::PLAYER_2) {
        return -1;
    }

    // najde nejnizsi prazdny radek, jde odspodu
    for (int r = ROWS - 1; r >= 0; --r) {
        if (board_[r][column] == Cell::EMPTY) {
            board_[r][column] = player;
            move_count_++;

            if (checkWin(r, column, player)) {
                state_ = (player == Cell::PLAYER_1) ? GameState::WON_PLAYER_1 : GameState::WON_PLAYER_2;
            } else if (move_count_ >= ROWS * COLUMNS) {
                // deska je plna
                state_ = GameState::DRAW;
            } else {
                state_ = GameState::IN_PROGRESS;
            }

            return r;
        }
    }

    return -1;
}

Cell GameEngine::getCell(int row, int column) const {
    if (row < 0 || row >= ROWS || column < 0 || column >= COLUMNS) {
        return Cell::EMPTY;
    }
    return board_[row][column];
}

int GameEngine::countInDirection(int row, int col, int dRow, int dCol, Cell player) const {
    int count = 0;
    int r = row + dRow;
    int c = col + dCol;

    while (r >= 0 && r < ROWS && c >= 0 && c < COLUMNS && board_[r][c] == player) {
        count++;
        r += dRow;
        c += dCol;
    }
    return count;
}

bool GameEngine::checkWin(int row, int column, Cell player) const {
    // 1. Horizontální (dRow = 0, dCol = 1)
    // 2. Vertikální (dRow = 1, dCol = 0)
    // 3. Diagonála klesající (dRow = 1, dCol = 1)
    // 4. Diagonála stoupající (dRow = -1, dCol = 1)
    static const int directions[4][2] = {
        {0, 1},
        {1, 0},
        {1, 1},
        {-1, 1}
    };

    for (int i = 0; i < 4; ++i) {
        int dRow = directions[i][0];
        int dCol = directions[i][1];

        // scitame zetony v oboiu smerech
        int consecutive = 1 
            + countInDirection(row, column, dRow, dCol, player)
            + countInDirection(row, column, -dRow, -dCol, player);

        if (consecutive >= 4) {
            return true;
        }
    }

    return false;
}

std::string GameEngine::printBoard() const {
    std::ostringstream ss;
    ss << "\n  0 1 2 3 4 5 6\n";
    for (int r = 0; r < ROWS; ++r) {
        ss << r << " ";
        for (int c = 0; c < COLUMNS; ++c) {
            switch (board_[r][c]) {
                case Cell::PLAYER_1: ss << "X "; break;
                case Cell::PLAYER_2: ss << "O "; break;
                default:             ss << ". "; break;
            }
        }
        ss << "\n";
    }
    return ss.str();
}

std::string GameEngine::serializeBoard() const {
    std::string result;
    result.reserve(ROWS * COLUMNS);
    for (int r = 0; r < ROWS; ++r) {
        for (int c = 0; c < COLUMNS; ++c) {
            result.push_back(static_cast<char>('0' + static_cast<int>(board_[r][c])));
        }
    }
    return result;
}
