#ifndef GAME_ENGINE_HPP
#define GAME_ENGINE_HPP

#include <string>

// Hodnoty jednotlivých políček na herní desce
enum class Cell {
    EMPTY = 0,
    PLAYER_1 = 1,
    PLAYER_2 = 2
};

// Celkový stav hry
enum class GameState {
    WAITING_FOR_PLAYERS, // Čeká se na připojení druhého hráče
    IN_PROGRESS,         // Hra probíhá
    WON_PLAYER_1,        // Vyhrál hráč 1
    WON_PLAYER_2,        // Vyhrál hráč 2
    DRAW                 // Remíza (deska je plná)
};

class GameEngine {
public:
    static constexpr int ROWS = 6;
    static constexpr int COLUMNS = 7;

    GameEngine();

    // Uvede desku a stav hry do výchozího stavu
    void reset();

    // Ověří, zda je možné do zadaného sloupce ještě vhodit žeton
    bool isValidMove(int column) const;

    // Vhodí žeton hráče do vybraného sloupce (0 až COLUMNS - 1).
    // Vrací index řádku (0 až ROWS - 1, kde 5 je dole a 0 nahoře),
    // do kterého žeton dopadl, nebo -1 v případě neplatného tahu.
    int dropToken(int column, Cell player);

    // Zjistí aktuální stav hry
    GameState getState() const { return state_; }

    // Vrátí hodnotu konkrétní buňky
    Cell getCell(int row, int column) const;

    // Počet doposud odehraných tahů
    int getMoveCount() const { return move_count_; }

    // Textové zobrazení desky pro logování na serveru
    std::string printBoard() const;

    // Serializace desky (42 znaků '0'/'1'/'2') pro obnovu po výpadku
    std::string serializeBoard() const;

private:
    // Herní deska [řádek][sloupec]
    // Řádek 0 je horní okraj, řádek 5 je dno desky
    Cell board_[ROWS][COLUMNS];

    GameState state_;
    int move_count_;

    // Zkontroluje, zda po vhození žetonu na [row, column] hráč nezískal 4 v řadě
    bool checkWin(int row, int column, Cell player) const;

    // Spočítá počet stejných sousedních žetonů v daném směru (dRow, dCol)
    int countInDirection(int row, int col, int dRow, int dCol, Cell player) const;
};

#endif // GAME_ENGINE_HPP
