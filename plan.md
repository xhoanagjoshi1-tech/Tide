# Tide: arkiv personal lokal

Tide arkivon tekstin që përdoruesi sheh në aplikacionet e zgjedhura dhe e bën të kërkueshëm lokalisht. Në macOS arkivi ndodhet te `~/Library/Application Support/Tide/tide.db`. Në Windows të dhënat ruhen në `%LOCALAPPDATA%\Tide\tide.db`.

## Rrjedha

1. `tide capture` lexon dritaren aktive përmes Windows UI Automation ose macOS Accessibility, sipas intervalit të zgjedhur.
2. Kapjet identike (app, titull dhe tekst) ruhen vetëm një herë. Kapjet e reja indeksohen në SQLite FTS5. Nëse përdoruesi e ka shkarkuar modelin, teksti ndahet në pasazhe dhe modeli i lexon ato në sfond, që të gjenden edhe sipas kuptimit.
3. Teksti i titujve dhe përmbajtjes përdoret për të lidhur kapjet me entitete të indeksuara.
4. Aktiviteti grumbullohet sipas aplikacionit në intervale të shkurtra kur kapja vazhdon.
5. CLI dhe MCP ofrojnë kërkim, hapje të kapjes, kërkim entitetesh, përmbledhje periudhash dhe raporte kohe.

## Konfigurimi

Krijo `%LOCALAPPDATA%\Tide\apps.txt` me emrat e proceseve që lejohen të kapen, një për rresht, pa prapashtesën `.exe`. Shembull:

```text
chrome
msedge
code
slack
```

Tide nuk kap aplikacione që mungojnë nga kjo listë. Fushat që UI Automation shënon si password, dritaret private të shfletuesit, menaxherët e fjalëkalimeve dhe faqet e përjashtuara anashkalohen. Sekretet e njohura maskohen para ruajtjes. Shih [Privacy](README.md#privacy).

## Komandat

```text
tide
tide daemon
tide capture
tide search <fjalë ose pyetje>
tide open <id ose prefiks hash>
tide entities [filter]
tide entity <emër>
tide summarize day <yyyy-MM-dd>
tide summarize week <yyyy-Www>
tide time [nga yyyy-MM-dd] [deri yyyy-MM-dd]
tide panel
tide mcp
tide wipe
```

`tide` pa asnjë fjalë, vetëm në Windows, nis programin e plotë me ikonën pranë orës dhe hap panelin. Me `tide background` paneli nuk hapet. `search` jep fragmente të shkurtra, një për çdo kujtim. Kur `tide daemon` punon dhe modeli është shkarkuar, `search` dhe mjeti `search_memory` kërkojnë edhe sipas kuptimit. `open` hap trupin e plotë të kapjes sipas ID numerik ose prefiksit SHA-256. Përmbledhjet ditore/javore përmbledhin kapjet dhe shpërndarjen e aplikacioneve. Raportet e kohës janë vlerësime nga polling-u pesësekondësh, jo matje të saktë të pranisë.

## Mjetet MCP

`tide daemon` nis kapjen e vazhdueshme dhe API-n HTTP vetëm në loopback (`127.0.0.1`). Tokeni krijohet te `%LOCALAPPDATA%\Tide\api-token`; porta efektive ruhet te `%LOCALAPPDATA%\Tide\effective-port`. API-ja kërkon `Authorization: Bearer <token>` dhe ofron `/health`, `/search`, `/snapshots`, `/wiki/search`, `/wiki/entities`, `/wiki/page`, `/wiki/entity`, `/chronicle`, `/time/report`, `/recent-activity`, `/memories`, `/memory`, `/memory/delete`, `/find`, `/time`, `/counts`, `/wiki/topics`, `/wiki/topic/delete`, `/home`, `/tasks`, `/meaning`, `/meaning/install`, `/meaning/remove`, `/chat`, `/chat/settings`, `/chat/key`, `/chat/ask`, `/chats`, `/chats/open`, `/chats/delete`, `/app`, `/app/look`, `/app/restart`, `/privacy`, `/archive/older`, `/archive/count` dhe `/archive/delete`.

API-ja përgjigjet vetëm kur kërkesa vjen me adresën `127.0.0.1` ose `localhost` dhe portën e saj. Kërkesat trajtohen njëkohësisht, ndaj një fshirje e madhe nuk i ndal të tjerat.

Panelin e hap vetë Tide, nga ikona pranë orës ose me `tide panel`, me një biletë që vlen një herë (`/ticket`, `/auth/open`). Adresa e shkruar me dorë nuk mjafton. Kur Tide njeh adresën e një portali, personi hyn më parë me llogari ([si punon](README.md#accounts-and-dashboard-access)). Pas hyrjes paneli tregon ditën e sotme, detyrat, kujtimet e çdo dite, temat që përshkruan vetë, kohën në programe, kërkimin dhe cilësimet ([si është ndërtuar](README.md#the-dashboard)). Një kujtim bashkon të gjitha kapjet e së njëjtës dritare gjatë një dite.

Serveri `tide mcp` përdor JSON-RPC përmes stdin/stdout. Ekspozon `search_memory`, `open_snapshot`, `list_entities`, `get_entity`, `save_entity`, `summarize_period` dhe `activity_report`.

## Paketimi për Windows

```powershell
backend/packaging/release.ps1
```

Skripti krijon te `artifacts/release` instaluesin `TideDesktop-win-Setup.exe` dhe skedarët e përditësimit. Nuk publikon asgjë. Instaluesi vendos programin te `%LOCALAPPDATA%\TideDesktop`, krijon shkurtoret, e nis Tide bashkë me Windows-in dhe hap panelin. Nuk kërkon privilegje administratori.

Programi dhe arkivi rrinë në dosje të ndara me qëllim: çinstalimi fshin gjithë dosjen e programit. Prandaj emri i paketës nuk duhet të bëhet kurrë `Tide`.

Kopja e instaluar kërkon version të ri te GitHub Releases një minutë pas nisjes dhe pastaj çdo gjashtë orë. Versioni i ri hyn kur niset Tide herën tjetër, ose menjëherë nga **Cilësimet**, **Programi**. Instaluesi ende nuk është i nënshkruar, ndaj Windows mund të shfaqë një paralajmërim.

## Gjendja dhe kufijtë

- Arkivi, kërkimi, lidhjet bazë të entiteteve dhe raportet e aktivitetit ruhen lokalisht.
- Biseda me arkivin është e fikur derisa ta lejojë personi. Atëherë pyetja dhe pjesët që gjen kërkimi i dërgohen Claude ([çfarë del nga kompjuteri](README.md#questions-to-the-archive)). `/chat/ask` e jep përgjigjen pjesë-pjesë, një rresht JSON për secilën. Cilësia e përgjigjeve nuk është provuar ende me modelin e vërtetë.
- Kërkimi me fjalë njeh format e zakonshme të emrave në shqip, jo çdo folje ose trajtë të parregullt. Kërkimi sipas kuptimit kërkon [modelin që shkarkohet te Cilësimet](README.md#search-by-meaning).
- Pa një model lokal të konfiguruar, përmbledhjet janë përmbledhje të strukturuara të kapjeve, jo përmbledhje semantike.
- Përmbledhjet semantike mund të aktivizohen me Ollama lokal duke vendosur `TIDE_OLLAMA_MODEL` (p.sh. modelin që përdoruesi ka instaluar). Mund të caktohet edhe `TIDE_OLLAMA_URL`; Tide pranon vetëm adresa loopback për këtë lidhje. Nëse modeli nuk përgjigjet, Tide kthehet te përmbledhja faktike e strukturuar.
- Zbulimi i entiteteve është heuristik nga teksti i kapur. Kërkon verifikim dhe korrigjim manual për emra të paqartë.
- Kapja varet nga UI Automation; aplikacionet që nuk ekspozojnë tekst mund të japin kapje të paplota.
- Ndalo `capture` me Ctrl+C. `wipe` fshin të gjithë arkivin, indeksin dhe statistikat lokale.
