# Výkazy práce

Česká aplikace pro vykazování **vykonané práce**, se samostatnou administrací a klientem pro pracovníky i kontrolory. Worker spravuje jen své záznamy a vybírá pouze přiřazené zákazníky. Controller se přihlašuje do stejného klienta, kde smí prohlížet, upravovat a exportovat pouze přiřazené pracovníky. SuperAdmin se přihlašuje do administrace, spravuje zákazníky, objednávky, pracovníky, kontrolory a obě úrovně přiřazení. Přístup je vynucen na serveru. Záznam obsahuje datum, zákazníka, případně schválenou objednávku, popis, Od/Do, vypočtené odpracované hodiny a Extra; Celkem se používá v souhrnech i exportech. Opravu výsledných hodin lze uložit bez změny původních časů a výpočtu. Starší záznamy bez časů a objednávek zůstávají platné a Extra mají 0 hodin. Denní skupiny mají analogový kruhový ukazatel, který sčítá vykázané hodiny všech projektů včetně Extra a ručních oprav (také při souběhu). Ukazuje individuálně každého pracovníka proti fondu 24 h: zeleně pod 20 h, žlutě od 20 do 24 h a červeně nad 24 h; při překročení zobrazí skutečný součet a plný kruh. Přehled výkazů seskupuje položky podle data; skupiny jsou sbalené a označené českým dnem v týdnu. Souhrn hodin a počtu záznamů se rozpadá podle zákazníka za zvolené období a filtry. Měsíční sekce umožňuje stáhnout celkový výkaz nebo výkaz jednotlivého zákazníka v PDF a upravitelném RTF. Export slučuje pouze položky se zcela stejným popisem u téhož pracovníka, zákazníka a dne, zobrazuje součet hodin bez časů Od/Do a v hlavičce zákazníka a dodavatele. RTF ukládá českou diakritiku v Unicode escape sekvencích. Společný výkaz více zákazníků má oddělené sekce a mezisoučty. Závěr obsahuje celkové hodiny a místo pro schválení a datum. Oba klienti používají společné API a PostgreSQL. Deaktivace účtů, zákazníků ani objednávek neporušuje historii.

SuperAdmin v sekci **Objednávky** zapíše zákazníka, číslo objednávky, úkol, odhadovanou cenu a stav schválení. Novou práci lze zapsat bez objednávky; stávající vazby záznamů na objednávky zůstávají zachované. Přímo pod původním měsíčním výkazem je **Úkolový výkaz podle dnů a objednávek**: výchozí období je od 1. prosince do dnešního dne, první část rozepisuje položky po dnech a druhá stejná data po úkolech s hodinami, bez časů Od–Do, mezisoučtem úkolu a odhadem ceny. Stejné položky v jednom dni a úkolu se sloučí a hodiny se sečtou; obě části mají stejný celkový počet hodin. Výkaz lze stáhnout jako celkový i zvlášť pro každý projekt. Původní měsíční PDF/RTF zůstávají nezměněné.

Při zadávání práce našeptávač nabízí odpovídající popisy z vlastních záznamů pracovníka za posledních 30 dní. Pokud vzdálené načtení selže, použije návrhy z aktuálního přehledu; přesná dříve zadaná shoda se také stále nabízí a volný text zůstává povolený.

Položku lze označit **Nefakturovat**. V přehledu je zvýrazněná červeně a její den je označen i při sbalení, včetně součtu nevykázaných hodin daného dne podle vybraných filtrů. Tyto hodiny se nezapočítávají do ostatních součtů ani do PDF/RTF výkazů. Pracovník najde všechny takto označené položky také pod červeným upozorněním u zadávání práce, bez ohledu na měsíc záznamu nebo vybrané období. Upozornění zůstává, dokud označení nezruší nebo položku nesmaže. Příznak se uchovává i v zálohách; položky ze starších záloh jsou fakturovatelné.

Zákazník může mít vedle běžného názvu také volitelný **Oficiální název**. Jeho hodnota se používá v hlavičce zákaznických sekcí PDF/RTF; není-li vyplněna, použije se běžný název. CSV recovery ZIP toto pole exportuje a importuje; starší zálohy bez něj zůstávají podporované.

V hlavičce přehledu lze šipkou přepínat datum od nejnovějšího/nejstaršího i napříč stránkami; uvnitř dne zůstává pořadí od rána. Tlačítko plus/minus rozbalí či sbalí všechny dny aktuální stránky. Řádky zobrazují pouze alias zákazníka (název je v tooltipu), datum je jen v záhlaví dne. Při výběru jednoho pracovníka se sloupec Pracovník skryje, při zobrazení všech zůstává. Pracovník upravuje záznamy inline a zachovává si svou opravu hodin; kontrolor může měnit pouze časy Od–Do a Extra u přiřazených pracovníků. Odpracované hodiny kontrolora jsou pouze pro čtení a přepočítají se z intervalu; API odmítá jeho přímé změny hodin, popisu, data i zákazníka. Uložení respektuje verzi záznamu, takže při souběžné změně zůstane rozepsaná hodnota zachována.

## Stack a struktura

Po vzoru ADP2: **ASP.NET Core / EF Core / Serilog, React / TypeScript / Vite / Tailwind, xUnit + Moq**, oddělené služby, společná složka Docker a PowerShell pipeline skripty. Používá .NET 10 LTS, PostgreSQL 17 a bezpečné cookie přihlášení; nepotřebuje další BFF, gRPC ani placené služby.

```text
vykaz-prace-api/VykazPrace.Api.sln
  src/VykazPrace.Api/          API, data, migrace, služby a PDF
  src/VykazPrace.Api.Tests/    unit a integrační testy
vykaz-prace-client/            pracovní React klient a sdílené UI komponenty
vykaz-prace-admin/             samostatný administrační React klient
Docker/Dockerfile-api          samostatný Dockerfile API
Docker/Dockerfile-client       samostatný Dockerfile klienta/Caddy
Docker/Dockerfile-admin        samostatný Dockerfile administrace/Caddy
Docker/Dockerfile-db           samostatný Dockerfile PostgreSQL
End2EndTesting/                automatizované E2E scénáře a runtime reporty
Pipeline/                     sdílené ověřovací a deployment skripty
.github/workflows/            CI a ruční nasazení na self-hosted ARM64 runneru
docker-compose.yml            produkční sestava, pouze LAN porty 80/443/8443
docker-compose.dev.yml        vývojová DB pouze na loopbacku
```

## Spuštění

Docker s Compose 2.24.4+, Raspberry Pi s **64bitovým OS** nebo Windows/Linux PC. Pro nasazení na Pi použijte základní Compose a vlastní rezervovanou LAN adresu. Pro tento počítač vygenerujte lokální `.env` a přidejte lokální override:

```powershell
Copy-Item .env.example .env
# Nejdřív nastavte v .env vlastní náhodné DB_PASSWORD a ADMIN_PASSWORD (12–256 znaků).
# Hodnoty v docker-compose.local.yml jsou specifické pro tento počítač; před použitím na jiném hostiteli je upravte.
docker compose -f docker-compose.yml -f docker-compose.local.yml up --build -d --wait --wait-timeout 240
```

Pracovní aplikace: **`https://<APP_HOST>`**, administrace: **`https://<ADMIN_HOST>:8443`** (Compose služba `admin`). Lokální override zpřístupňuje pouze na tomto počítači pracovní aplikaci na **`http://localhost:18080`** a administraci na **`https://127.0.0.1:19443`**. Lokální administrace používá vlastní názvy cookies, aby se přihlášení nekřížilo s pracovním klientem na stejné IP. Lokální override umožňuje HTTP cookies, a proto ho nepoužívejte pro síťové nasazení. Při běžném nasazení použijte **různé hosty**, ne pouze různé porty: cookies nejsou oddělené podle portu. Proměnné `ADMIN_USERNAME` / `ADMIN_PASSWORD` bootstrapují SuperAdmina; heslo se ukládá jako hash a změna hodnoty v `.env` existující heslo nepřepíše. Pracovní účet nemá přístup do administrace a SuperAdmin nemůže vykazovat práci přes klientskou aplikaci.

Při upgradu stávající DB migrace převede dosavadní účty na nejméně privilegovanou roli Worker, zachová jejich heslové hashe i výkazy a vytvoří prázdné přiřazovací tabulky. Po migraci aplikace povýší účet, jehož uživatelské jméno odpovídá `ADMIN_USERNAME`, na SuperAdmin; musí jít o důvěryhodný účet spravovaný provozovatelem. Poté v administraci znovu přiřaďte zákazníky pracovníkům a pracovníky kontrolorům. Přiřazení se z bezpečnostních důvodů automaticky neodvozují z historických výkazů.

Každý frontend má vlastní Caddy a lokální CA. Oba veřejné certifikáty pro import do důvěryhodných autorit klienta získáte:

Přístup přes jiného hosta (např. `127.0.0.1:18443` místo `localhost:18443`) se přesměruje na kanonickou adresu služby nastavenou jako `APP_URL` v Compose. Tím se zachová oddělení cookies obou aplikací; jiný host může před přesměrováním zobrazit varování certifikátu.

```powershell
docker compose cp web:/data/caddy/pki/authorities/local/root.crt ./vykazprace-root.crt
docker compose cp admin:/data/caddy/pki/authorities/local/root.crt ./vykazprace-admin-root.crt
```

Databáze ani API nemají LAN port. Nastavte konkrétní `LAN_IP`, rezervaci DHCP a žádný port forwarding routeru. `.env` ani soukromé klíče necommitujte. `docker compose down` data zachová; **`down -v` je smaže**.

## Záloha a obnova dat

SuperAdmin může v administraci otevřít **Záloha a obnova** a stáhnout verzovaný ZIP s UTF-8 CSV soubory pro zákazníky, objednávky, profily/role, přiřazení a výkazy. ZIP neobsahuje hesla, jejich hashe ani tokeny. Starší zálohy bez objednávek se načtou jako historická data. Obnova nejprve ověří manifest, strukturu CSV, vazby a duplicity; vlastní import vyžaduje potvrzovací text **`NAHRADIT VŠECHNA DATA`** a proběhne v jediné DB transakci. Před transakcí API uloží a ověří ještě CSV zálohu do samostatného Docker volume `recovery-backups`; databázový volume se při obnově nemaže ani nenahrazuje. SuperAdmin účty z cílového prostředí zůstávají zachované. Importovaným pracovníkům a kontrolorům se vygenerují nové náhodné přihlašovací údaje; SuperAdmin jim po obnově musí nastavit nová hesla.

Po ztrátě DB nejprve spusťte Compose se stejným `.env`, aby se vytvořilo schéma a místní účet SuperAdmin, poté se přihlaste do administrace a obnovte dříve stažený ZIP. Volume `recovery-backups` zachovává automatické zálohy i při běžné náhradě aplikačních kontejnerů; zahrňte jej do provozních záloh a nikdy nepoužívejte `docker compose down -v`, pokud chcete zachovat data.

## Kompletní ověření

Požadavky: .NET SDK 10, Node.js 22.12+ LTS, PowerShell 7, běžící Docker a volné loopback porty 18443 a 19443 (E2E porty lze přepsat proměnnými `SMOKE_WORKER_PORT` a `SMOKE_ADMIN_PORT`). Na Linuxu nejdřív nainstalujte systémové závislosti Chromium podle [testovací dokumentace](End2EndTesting/README.md).

```powershell
.\Powershell\Test-All.ps1
```

Jeden příkaz spustí unit testy xUnit/Moq, PostgreSQL integrační testy, kontrolu migrací, build/typovou kontrolu obou klientů, Vitest a prohlížečové E2E nad skutečným čtyřslužbovým Docker/HTTPS stackem. Vlastní testovací kontejnery a data se uklidí; výsledky a diagnostické logy zůstanou v ignorovaném `End2EndTesting/runtime`.

**Dokumentace:** [provoz, vývoj, zálohy a ARM64](docs/PROVOZ.md) · [testy a matice pokrytí](End2EndTesting/README.md) · [pipeliny a runner](Pipeline/README.md) · [logování](docs/LOGOVANI.md).
