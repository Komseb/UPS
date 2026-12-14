
## Fáze 1: Příprava a návrh protokolu

* Návrh textového protokolu nad transportním protokolem UDP, který bude fungovat bez šifrování^^.
* Začlenění mechanismu, který garantuje odeslání reakce (přinejmenším jednoznakové) na každý přijatý požadavek^^.
* Implementace pravidla, že pokud žádný hráč nic nedělá, neposílají se žádná data, s výjimkou volitelné ping zprávy^^.
* Vytvoření stavového diagramu a definice formátu zpráv, přenášených typů a chybových stavů pro průběžné odevzdání (cca v 5. týdnu)^^.

## Fáze 2: Klientská část (C# / Avalonia)

* Naprogramování grafického uživatelského rozhraní, jelikož konzolový klient není přípustný^^.
* Oddělení síťové vrstvy od UI, přičemž pro síťovou komunikaci využiješ pouze nativní podporu ve standardní knihovně C# bez externích síťových knihoven^^.
* Zabezpečení asynchronního běhu UI, aby se klient nezasekával při čekání na odpověď od serveru^^.
* Vytvoření úvodní obrazovky umožňující zadání IP adresy, portu serveru a hráčské přezdívky^^.
* Implementace "lobby", ve kterém klient po připojení uvidí místnosti a může do nich vstupovat^^.
* Vykreslení aktuálního stavu herní desky, přezdívek hráčů a informace o tom, kdo je aktuálně na tahu^^.
* Zobrazení varování a informací pro hráče při případné nedostupnosti serveru nebo druhého hráče^^.
* Lokální ošetření veškerých uživatelských vstupů proti nevalidním hodnotám před jejich odesláním^^.

## Fáze 3: Serverová část (C/C++)

* Kompletní naprogramování serveru pouze za použití BSD socketů (zákaz knihoven třetích stran a C++2y networking rozhraní)^^.
* Parametrizace serveru pro nastavení IP adresy, portu, celkového limitu hráčů a limitu počtu místností (přes konfigurační soubor nebo argumenty při spuštění, nikoliv "hardcoded")^^.
* Správa paralelního běhu her – server musí umět obsluhovat několik místností naráz, aniž by se navzájem rušily^^.
* Implementace logování stavů hráčů, průběhu her a případných chyb^^.
* Zajištění celkové stability aplikace, důkladné ošetření výjimek a memory leaků (doporučeno testovat nástrojem valgrind pro minimalizaci pádů např. na segfault)^^.

## Fáze 4: Řešení chybových a nevalidních stavů

* Filtrování nevalidních zpráv na obou stranách (náhodná data nevyhovující protokolu, nesmyslné tahy Connect Four, nebo pokusy o tah mimo pořadí) s následným odpojením protistrany po určitém limitu^^.
* Logika pro krátkodobý výpadek: schopnost klienta se automaticky zotavit a připojit se zpět, přičemž hra se do té doby pozastaví, nebo server obnoví stav po připojení^^.
* Logika pro dlouhodobý výpadek: zrušení hry pro neaktivního hráče a automatické vrácení aktivního protihráče zpět do lobby^^.
* Korektní zpracování konce hry a přesun obou hráčů zpět do lobby bez nutnosti restartovat klientskou či serverovou aplikaci^^.

## Fáze 5: Odevzdání a dokumentace

* Rozdělení zdrojového kódu obou částí do smysluplných modulů s dostatečnými komentáři^^.
* Nastavení překladu pomocí standardního automatického nástroje (např. make, maven), nikoliv pomocí bash skriptu, manuálních příkazů nebo samotného IDE^^.
* Napsání kompletní dokumentace obsahující dekompozici modulů, paralelizaci na serveru, rozvrstvení klienta, stavové diagramy a požadavky na překlad^^.
* Testovací příprava na obhajobu: otestovat spojení serveru běžícího na OS Linux s jedním klientem na Linuxu a druhým klientem na OS Windows^^.
