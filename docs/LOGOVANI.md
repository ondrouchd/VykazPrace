# Logování a diagnostika

API používá **Serilog** a JSON výstup na konzoli. Každý požadavek nese `RequestId`, `ClientIp`, HTTP metodu/cestu, stav a trvání; přihlášený uživatel také `ActorId`. Odpověď vrací `X-Request-ID`, neočekávaná chyba také `requestId` v Problem Details a v UI. Podle tohoto ID lze spojit hlášení uživatele s konkrétním logem.

| Události | Úroveň |
|---|---|
| Úspěšné požadavky, přihlášení/odhlášení, vytvoření prvního administrátora, migrace | Information |
| Přidání/úprava/smazání výkazu, zákazníci, aktivace/deaktivace účtů, reset/změna hesla | Information + auditní `Action`, ID aktéra a entity |
| Vygenerované PDF | Information, ID pracovníka/aktéra, rok/měsíc a počet řádků |
| Neúspěšné přihlášení, validace, 4xx včetně zamítnutého přístupu/CSRF | Warning |
| Neošetřená chyba, 5xx | Error, výjimka pouze server-side |
| Úspěšný `/health` | Debug, aby pravidelná kontrola nezaplavovala produkční log |

**Nikdy se nelogují** hesla/hashy, cookies/CSRF tokeny, těla požadavků, popisy vykonané práce ani obsah PDF. Chybný pokus o přihlášení nepíše ani zadané uživatelské jméno. Audit je provozní log, ne neměnná účetní historie v databázi.

```powershell
docker compose logs --tail 100 api
docker compose logs --since 15m web admin db
docker compose logs --follow api
```

Nastavení úrovní je v `vykaz-prace-api/src/VykazPrace.Api/appsettings.json`, případně přes konfiguraci `Serilog__MinimumLevel__Default` / `Serilog__MinimumLevel__Override__<kategorie>`. Nezapínejte EF sensitive-data logging. Příliš podrobné logy nejsou náhradou za ochranu přístupů.

Docker má pro každou produkční službu rotaci `json-file` maximálně 3 soubory po 10 MB. Logy mohou obsahovat osobní identifikátory a IP adresy, proto omezte přístup a retenci; nejsou odesílány do externí služby. E2E diagnostika se ukládá do ignorovaného `End2EndTesting/runtime/server.log`.
