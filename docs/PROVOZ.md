# Provoz a vývoj aplikace Výkazy práce

Funkční MVP pro evidenci **vykonané práce**, nikoli přidělování úkolů. Samostatná česká aplikace pro pracovníky a samostatná administrační služba sdílejí API a databázi.

- **Worker** zapisuje datum, přiřazeného zákazníka, popis, Od/Do a Extra hodiny. Vidí, upravuje, opravuje a maže pouze své záznamy; nelze vykazovat budoucí práci.
- **Controller** se přihlašuje do stejného klienta jako Worker. Server mu zpřístupní pouze přiřazené pracovníky; jejich výkazy může prohlížet, upravovat a exportovat, ale nemůže přidělovat zákazníky ani mazat výkazy.
- **SuperAdmin** používá samostatnou administraci. Spravuje zákazníky, pracovníky, kontrolory a přiřazení zákazníků pracovníkům i pracovníků kontrolorům.
- Zákazník má jedinečný alias, normalizovaný na velká písmena. Deaktivace zachová historii a vazby. U starého záznamu lze původního deaktivovaného zákazníka ponechat, pro novou práci ne. Přejmenování zákazníka či aliasu se promítne i do historie.
- Backend generuje měsíční PDF jednotlivého pracovníka: název vybraného zákazníka vlevo (u exportu více zákazníků jejich společné označení), dodavatel se jménem pracovníka vpravo, český měsíc a rok. Položky jsou denní souhrny se zákaznickým aliasem a názvem, přesným popisem a výslednými hodinami včetně Extra/ručních oprav; stejný popis se slučuje pouze v rámci téhož dne, zákazníka a pracovníka. Časy Od/Do se do PDF nevypisují. Celkový součet je v patičce a stránky jsou číslované. Export po zákazníkovi filtruje podle ID na serveru; datumové filtry přehledu **nenahrazují měsíc exportu**. Controller musí vybrat přiřazeného pracovníka.
- Denní skupiny přehledu zobrazují kruhový ukazatel součtu vykázaných hodin pracovníka za den (včetně Extra a ručních oprav); souběžné projekty se sčítají. Zelená značí méně než 20 h, žlutá 20–24 h a červená více než 24 h; kruh se při překročení plně vyplní, číselný součet zůstane skutečný. Při zobrazení více pracovníků se ukazatel a fond 24 h zobrazují samostatně pro každého.
- Přehled je stránkovaný po 100 položkách, součet zahrnuje **všechny** filtrované položky. Souběžné úpravy téhož výkazu jsou detekovány.

## Technologie a struktura

ASP.NET Core Minimal API / .NET 10 LTS, EF Core s PostgreSQL 17 a verzovanou počáteční migrací; React 19, TypeScript, Vite a Tailwind CSS 4. Stejně jako ADP2 používá aplikace Serilog, EF Core a xUnit; nové LTS/verze se drží stejného technologického směru.  Serilog zapisuje strukturované události na konzoli (čitelné přes `docker compose logs`), bez hesel a těl požadavků. OpenAPI dokument je ve vývoji na `/openapi/v1.json`, pouze pro přihlášeného administrátora; v produkci není vystaven.

PDFsharp/MigraDoc (MIT) a přibalený Noto Sans (SIL OFL, licence v `vykaz-prace-api/src/VykazPrace.Api/Fonts/LICENSE.txt`) nevyžadují placenou službu ani systémové fonty. Složka `Fonts` se publikuje společně s API, diakritika funguje i na Linux ARM64.

```text
vykaz-prace-api/
  VykazPrace.Api.sln                 backend solution
  src/VykazPrace.Api/                API, model, migrace, PDF a fonty
  src/VykazPrace.Api.Tests/          xUnit + Moq unit testy, PostgreSQL integrační testy
vykaz-prace-client/                  pracovní klient a sdílené UI komponenty
vykaz-prace-admin/                   samostatný administrační React klient
Docker/Dockerfile-api                samostatný obraz API
Docker/Dockerfile-client             build klienta + Caddy HTTPS reverse proxy
Docker/Dockerfile-admin              build administrace + vlastní Caddy
Docker/Dockerfile-db                 samostatný obraz PostgreSQL
docker-compose.yml                  produkční/LAN sestava
docker-compose.dev.yml              pouze lokální vývojová databáze
```

Rozložení je inspirované ADP2: samostatné kořenové složky služeb/klienta, backend solution nad `src`, testovací projekt vedle API a centrální složka `Docker`. API není zbytečně dělené do dalších mikroslužeb.

Administrace má vlastní Vite projekt, lockfile, build a kontejner `admin`; nemusí běžet společně s pracovním klientem `web`. Aby se neduplikovaly formuláře, API kontrakty a styly, importuje sdílené React komponenty ze `vykaz-prace-client/src` s explicitním administračním režimem. Proto před lokálním buildem administrace obnovte závislosti i pracovního klienta (`Pipeline/Test-Client.ps1` to dělá automaticky). Dockerfile administrace je obnovuje sám. Jde o sdílení zdrojového kódu při buildu, nikoli závislost na běžícím kontejneru `web`.

## Rychlé spuštění přes Docker (Windows i Raspberry Pi)

Vyžaduje Docker Engine/Desktop s Compose v2.24.4 nebo novějším. Na Raspberry Pi používejte **64bitový systém** (např. Raspberry Pi OS Bookworm 64bit), doporučeně Pi 4/5 a alespoň 4 GB RAM. Všechny základní obrazy podporují amd64 i ARM64; Docker automaticky vybere architekturu hostitele.

1. Zkopírujte `.env.example` do `.env`.
2. Nastavte náhodné `DB_PASSWORD` (doporučeno 64 hex znaků; bez středníků a dalších oddělovačů connection stringu) a vlastní `ADMIN_PASSWORD` o 12–256 znacích. Nepoužívejte příklady v produkci. Nastavte `COMPANY_NAME`.
3. Nastavte `LAN_IP` na **konkrétní LAN adresu Pi**, nikoli `0.0.0.0`; rezervujte ji v DHCP. `APP_HOST` a `ADMIN_HOST` musí být různá DNS jména/IP směrovaná všemi klienty na Pi (např. `vykazy.home.arpa` a `admin.vykazy.home.arpa`). Cookies nejsou oddělené podle portů, proto nestačí stejné jméno s jiným portem. Pro test pouze na tomto PC použijte `LAN_IP=127.0.0.1`, `APP_HOST=localhost`, `ADMIN_HOST=127.0.0.1`.
4. Spusťte z kořene:

```powershell
Copy-Item .env.example .env
# Nyní upravte .env, zejména hesla a síťové adresy.
docker compose up --build -d --wait --wait-timeout 240
docker compose logs --tail 50 api
```

Na Linuxu místo `Copy-Item` použijte `cp`; `.env` omezte pomocí `chmod 600 .env`. Není potřeba kopírovat `.env` znovu při aktualizaci.

Pracovní aplikace je na `https://<APP_HOST>`, administrace na `https://<ADMIN_HOST>:8443`. Každý Caddy používá vlastní lokální certifikační autoritu, **ne veřejnou/placenou službu**. Pro odstranění bezpečnostního upozornění důvěřujte oběma kořenovým certifikátům **na každém klientovi**:

```powershell
docker compose cp web:/data/caddy/pki/authorities/local/root.crt ./vykazprace-root.crt
docker compose cp admin:/data/caddy/pki/authorities/local/root.crt ./vykazprace-admin-root.crt
```

Importujte pouze veřejné certifikáty do důvěryhodných kořenových autorit klienta; nikdy nekopírujte soukromé klíče CA. Na Windows lze použít `certutil -user -addstore Root vykazprace-root.crt` a totéž pro `vykazprace-admin-root.crt`, na telefonech/systémech podle jejich správy certifikátů. Po importu znovu spusťte prohlížeč. Produkční cookies vyžadují HTTPS, přístup přes samotné HTTP nepoužívejte.

Lokální `docker-compose.local.yml` zpřístupňuje pracovní aplikaci na `http://localhost:18080` a administraci na `https://127.0.0.1:19443`. Obě služby jsou dostupné pouze na tomto počítači. Místní administrační proxy přejmenovává přihlašovací a CSRF cookies, aby se nepletly s pracovní aplikací ani na stejné IP; samotné porty cookies neoddělují. Override zapíná `Authentication__AllowLocalHttp`, který umožňuje cookies přes HTTP, a není určen pro síťové ani produkční nasazení. Výchozí produkční nastavení nadále vyžaduje zabezpečené cookies a HTTPS.

Přihlaste se do administrační služby pomocí `ADMIN_USERNAME` / `ADMIN_PASSWORD`; jde o účet **SuperAdmin**, vytvořený z `.env` při prvním spuštění. Provozní tajemství neukládejte do repozitáře. Změna bootstrap proměnných **nepřepisuje existující heslo**; heslo si změňte v „Můj účet“. V administraci založte zákazníky, pracovníky a kontrolory; přiřaďte aktivní zákazníky pracovníkům a pracovníky kontrolorům. Nové účty mají hashované heslo. Kontrolor se pak přihlašuje do pracovního klienta, nikoli do administrační aplikace.

### Upgrade rolí a zachování existujících dat

Migrace `AddRoleAssignments` převede všechny dřívější role (`admin` i `worker`) na `Worker`, vytvoří prázdné vazby pracovník–zákazník a kontrolor–pracovník a zachová původní účty, heslové hashe, zákazníky i výkazy. Při startu API se účet se jménem odpovídajícím `ADMIN_USERNAME` nastaví jako aktivní `SuperAdmin`; existující hash se nemění a `ADMIN_PASSWORD` se použije pouze při vytvoření nového účtu. Před nasazením zálohujte DB a ověřte, že `ADMIN_USERNAME` odpovídá účtu, který má být povýšen. Po upgradu ručně doplňte přiřazení; historické výkazy se automaticky nepovažují za aktuální oprávnění.

Bez dokončených přiřazení Worker nemůže vytvářet nové výkazy a Controller neuvidí žádné pracovníky. To je záměrné bezpečné výchozí nastavení, nikoli chyba migrace.

### Omezení sítě a persistence

- Do LAN jsou publikovány pouze porty **80/443** pracovního klienta a **8443** administrace, vázané na `LAN_IP`. Databáze ani API **nemají publikované porty**. DB navíc používá interní Docker síť.
- Nenastavujte port forwarding na routeru; zakažte UPnP a omezte firewall Pi pouze na důvěryhodnou LAN. Samotné Compose nevynucuje pravidla vašeho routeru. Dockerem publikované porty mohou obcházet UFW; při potřebě omezení použijte i pravidla `DOCKER-USER` / odpovídající nftables konfiguraci.
- `APP_NETWORK_CIDR` určuje privátní Docker síť mezi webem a API. Pouze této síti API věří u proxy hlaviček (HTTPS a skutečná IP pro omezení pokusů o přihlášení). Pokud koliduje s existující sítí, změňte ji v `.env`.
- Trvalé volumes: `postgres-data` (výkazy), `auth-keys` (šifrování cookies), `caddy-data`, `caddy-config`, `admin-caddy-data` a `admin-caddy-config` (lokální CA a konfigurace obou frontendů). Používejte stejný název Compose projektu `vykazprace`. `docker compose down` data zachová; **nepoužívejte `down -v`**, pokud je nechcete ztratit.
- API aplikuje migrace před spuštěním; při chybě migrace nebo chybějící první administraci explicitně skončí, nepoužívá náhradní databázi.

Aktualizace: po záloze `docker compose up --build -d --wait --wait-timeout 240`. Stav `docker compose ps`, diagnostika `docker compose logs --tail 100 api web admin db`. Stavový endpoint `/health` ověřuje i spojení s databází.

Healthcheck každého Caddy používá jeho vlastní loopback listener `127.0.0.1:8081` s kontrolou API/DB. Nezávisí tedy na LAN DNS ani omylem nekontroluje druhý frontend přes publikovaný port. Tento HTTP listener není publikovaný a nepřijímá spojení mimo kontejner; uživatelský provoz zůstává HTTPS. E2E ověřuje oba skutečné HTTPS vstupy.

### Záloha a obnova (Linux/Pi)

Před migracemi udělejte zálohu. Výstup přesměrovávejte v Bash (na starém Windows PowerShellu by se binární dump mohl poškodit):

```bash
mkdir -p backups
docker compose exec -T db pg_dump -U worklog -d worklog -Fc > "backups/worklog-$(date +%F-%H%M).dump"
# Obnova do prázdné DB stejného schématu (nejdříve zastavte API):
docker compose stop api
docker compose exec -T db pg_restore -U worklog -d worklog --clean --if-exists < backups/VAŠE_ZÁLOHA.dump
docker compose start api
```

Ukládejte zálohy i **mimo Pi**, zabezpečeně; obnovu pravidelně vyzkoušejte na oddělené DB. Odděleně zálohujte volumes s datovými klíči a Caddy CA (obsahují soukromé klíče). Ztráta `auth-keys` odhlásí uživatele, ztráta Caddy CA vyžaduje znovu důvěřovat nové autoritě.

## Vývoj bez kontejneru aplikace

Požadavky: .NET SDK 10, Node.js 22.12+ (nebo podporovaná novější LTS), Docker pro PostgreSQL. Vývoj má vlastní volume a DB port **jen na loopbacku**, ne v LAN:

```powershell
# Z kořene, po vyplnění .env:
docker compose -f docker-compose.dev.yml up --build -d --wait
# Použijte stejnou hodnotu DB_PASSWORD jako v .env:
$env:ConnectionStrings__Database = 'Host=127.0.0.1;Database=worklog;Username=worklog;Password=VAŠE_DB_HESLO'
$env:Bootstrap__Username = 'admin'
$env:Bootstrap__Password = 'VAŠE_UNIKÁTNÍ_HESLO_ALESPOŇ_12_ZNAKŮ'
$env:Company__Name = 'Vaše firma s.r.o.'
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project vykaz-prace-api\src\VykazPrace.Api --urls http://127.0.0.1:5080
```

Ve druhém terminálu:

```powershell
Set-Location vykaz-prace-client
npm ci
npm run dev
```

Pracovní aplikace běží na `http://127.0.0.1:5173`. Ve třetím terminálu spusťte `npm ci` a `npm run dev` ve `vykaz-prace-admin`; administraci otevírejte na **`http://localhost:5174`**, aby měla jiného hosta a oddělené cookies. Vite proxy zachová společný origin pro `/api` pro každý frontend; není potřeba CORS ani ukládat tokeny do localStorage. Vývoj používá HTTP cookies pouze v režimu `Development`, vše je vázáno na loopback. Na Bash nastavte proměnné pomocí `export KLÍČ='hodnota'`.

## Testy a nové migrace

```powershell
dotnet test vykaz-prace-api\VykazPrace.Api.sln -c Release
# Pouze unit testy, nevyžadují Docker:
dotnet test vykaz-prace-api\VykazPrace.Api.sln --filter FullyQualifiedName~ValidationTests
Set-Location vykaz-prace-client
npm test
npm run build
```

Unit testy používají **xUnit + Moq** (`TimeProvider` pro ověření dat v českém časovém pásmu). Integrační testy spustí vlastní dočasný PostgreSQL 17 pomocí Testcontainers, aplikují migrace a ověřují role, CSRF, data jiných uživatelů, vstupy, kolize aliasů, změny s verzí, deaktivace, hesla, český obsah PDF, pořadí dat a vícestránkový export. Vyžadují běžící Docker a přístup k jeho socketu; nepoužívají ani nemažou vaši vývojovou/produkční DB.

Při změně modelu přidejte migraci, neupravujte už aplikovanou:

```powershell
dotnet tool restore
dotnet ef migrations add NazevZmeny --project vykaz-prace-api\src\VykazPrace.Api
```

Kompletní ověření spouštějte z kořene v PowerShellu 7:

```powershell
.\Powershell\Test-All.ps1
# Samostatně jen prohlížečový scénář:
.\Pipeline\Test-End2End.ps1
```

Skript obnoví závislosti a spustí backendové testy, kontrolu migrací, build a testy klienta a kompletní Playwright scénář. E2E balíček je samostatně v `End2EndTesting`, nikoli v klientovi. Na Linuxu nejprve nainstalujte systémové knihovny Chromium podle [testovací dokumentace](../End2EndTesting/README.md).

E2E vytvoří **oddělený dočasný Compose projekt** s náhodnými přihlašovacími údaji, vlastními volumes a loopback porty `18443` (pracovní klient na `localhost`) a `19443` (administrace na `127.0.0.1`); v `finally` ho odstraní včetně pouze jeho testovacích dat a obrazů. Potřebuje oba volné porty a podsíť `172.29.171.0/24`. Nezasahuje do produkčního projektu ani DB. Playwright důvěřuje testovacímu self-signed certifikátu pouze v kontextu testu, nastavení systémových certifikátů nemění. Scénář ověřuje obě aplikace i izolaci jejich přihlášení, celý životní cyklus zákazníků/pracovníků/výkazů, filtry, PDF, hesla, mobilní zobrazení a obnovu po chybě sítě. Reporty a serverové logy jsou v ignorovaném `End2EndTesting/runtime`.

## GitHub Actions na stejném Raspberry Pi

CI při pushi do důvěryhodného `main` spustí opakovaně použitelné ověření backend → klient → E2E. `.github/workflows/deploy.yaml` běží **jen ručně na `main`** a po stejném ověření volitelně nasazuje. Vše používá self-hosted runner s labels `self-hosted`, `Linux`, `ARM64`, `vykazprace`, ne placený hosted runner ani cizí pull requesty.

1. Podle GitHub Settings → Actions → Runners přidejte ARM64 runner na Pi, jako samostatnou službu/uživatele. Nainstalujte .NET SDK 10, Node.js 22 LTS, PowerShell 7, Docker/Compose a systémové knihovny Chromium; povolte tomuto uživateli Docker. Členství ve skupině `docker` je prakticky root přístup.
2. U runner uživatele uložte produkční `.env` do `$HOME/.config/vykazprace/production.env`, oprávnění `600`. Není součástí checkoutu ani GitHub artefaktů. Proměnné jsou stejné jako v `.env.example`.
3. V repozitáři vytvořte prostředí **`lan-production`**, ideálně s povinným schválením a omezením na `main` (podle možností účtu). Chraňte `main` a oprávnění upravovat workflow. Runner používejte pouze pro důvěryhodný repozitář; raději privátní. Self-hosted runner na domácí síti není bezpečný pro nedůvěryhodný veřejný kód.
4. Ručně spusťte deploy workflow. Bez přepínače `deploy` pouze ověří celou sestavu včetně E2E. S přepínačem provede po úspěšném ověření a případném schválení zálohu existující běžící DB a `docker compose up --build -d --wait`. Před prvním nasazením ověřte, že porty 80/443/8443 na Pi nejsou obsazené. Při upgradu rolí potvrďte zálohu a následně znovu nastavte přiřazení.

Vše běží lokálně na ARM64. Testcontainers potřebuje Docker; integrační testy a build mohou na menším Pi chvíli trvat. Žádné automatické zpřístupnění do internetu se neprovádí. Podrobnosti, umístění přednasazovací zálohy a ochrana runneru jsou v [dokumentaci pipeline](../Pipeline/README.md); diagnostika v [dokumentaci logování](LOGOVANI.md).

## Základní bezpečnost a rozsah MVP

Hesla jsou hashovaná standardním ASP.NET Core PBKDF2 hasherem. Backend kontroluje přihlášení a role u každého chráněného endpointu, pracovníkovu identitu bere z cookie, nikoli z formuláře. Cookies jsou HttpOnly/SameSite Strict, v produkci Secure. Zápisy včetně přihlášení vyžadují antiforgery token; přihlašování je omezené na 10 pokusů za minutu/IP. Deaktivace či změna hesla zneplatní dosavadní relace při dalším požadavku. Chyby API mají formát Problem Details; interní detaily patří do serverového logu. UI zobrazuje chyby a neukládá neúspěšný zápis jako úspěšný.

MVP nemá veřejnou registraci, emaily, účtování, workflow schvalování výkazů, uzavírání měsíců, neměnnou historii změn v databázi ani pravidelné automatické zálohy. Controller může výkazy kontrolovat a upravovat, ale aplikace zatím neukládá samostatný stav „zkontrolováno/schváleno“. Provozní auditní události jsou ve strukturovaných logách; deployment zálohuje běžící DB před aktualizací. SuperAdmin spravuje účty a přiřazení; uživatelská změna vlastního hesla je v účtu. Hodiny jsou desetinné, nikoli formát `hh:mm`; limit 24 hodin platí pro **jeden záznam**, ne pro součet dne. PDF export se vždy generuje na vyžádání z aktuálních dat.
