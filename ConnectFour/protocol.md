*Formát*:

[ID_ZPRAVY];[TYP_SENDER];[PRIKAZ];[PARAMETR_1];[PARAMETR_N]\n

ID_ZPRAVY - inkrementalni cele cislo pro identifikaci a razeni zprav

TYP_SENDER - S/C pro client/server pro debug/snazsi logovani

PRIKAZ - nazev akce (DROP, ACK, ...)

PARAMETR - volitelne


*Příklad ACK:*

Client - 15;C;DROP;3\n

Server - 15;S;ACK\n


*Příkazy*:

CONNECT (připojení k serveru)) - parametr přezdívka

LOBY_STATE (info ohledne mistnosti a hracu) - parametry pocet mistnosti/hracu

JOIN_ROOM (pripojeni do mistnosti) - parametr id mistnosti

JOINED_ROOM (potvrzeni o pripojeni) - parametry mistnost a prezdivky hracu

ERR (general error) - parametr jako popis chyby -> lost packet, mistnost plna, odmitnuti pripojeni, invalid move, ...

GAME_START (start hry by server) - parametr je zacinajici hrac

DROP (vhozeni zetonu) - parametr cislo sloupce

BOARD_UPDATE (update pro vsechny hrace v mistnosti) - parametry jako cislo radku/sloupce a prezdivka pro barvu

GAME_OVER (zprava o prohre) - parametr je prezdivka hrace

DRAW (remiza)

PING (udrzeni kontaktu s klienty - pokud dlouho neprijde zprava) - odpovedi je ACK

PLAYER_DISCONNECTED (info o vypadku) - parametr je prezdivka
