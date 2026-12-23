# Pipeliny

Inspirace ADP2: oddělené build/test a deploy fáze, společné skripty a kontrola zdraví nasazení. Provider zůstává **GitHub Actions**, běží pouze na vlastním Raspberry Pi — nikoli Azure DevOps ani placeném GitHub hosted runneru.

| Soubor | Úloha |
|---|---|
| `.github/workflows/ci.yaml` | push na důvěryhodný `main` nebo ruční spuštění, bez nasazení |
| `.github/workflows/verify.yaml` | opakovaně použitelná pipeline backend → klient → E2E |
| `.github/workflows/deploy.yaml` | ruční ověření a volitelné nasazení až po jeho úspěchu |
| `Test-Backend.ps1` | xUnit/Moq + PostgreSQL integrace, PDF a konzistence migrací |
| `Test-Client.ps1` | `npm ci`, TypeScript/Vite obou klientů, Vitest, audit závislostí |
| `Test-End2End.ps1` | Playwright a izolovaný Docker/HTTPS stack |
| `Deploy.ps1` | kontrola konfigurace, záloha existující DB, build a healthcheck služeb |

## Runner na ARM64 Pi

1. Přidejte Linux ARM64 self-hosted runner s labely `self-hosted`, `Linux`, `ARM64`, `vykazprace`. Požadavky: .NET SDK 10, Node.js 22 LTS, PowerShell 7, Docker/Compose 2.24.4+ a systémové knihovny Chromium (viz `End2EndTesting/README.md`).
2. Runner uživatel potřebuje přístup k Dockeru; to odpovídá root oprávnění. Používejte pouze důvěryhodný repozitář a chráněný `main`. Žádný workflow nespouští cizí pull request. CI je omezené na `main`, ruční výběr jiného ref se ignoruje.
3. Do `$HOME/.config/vykazprace/production.env` uložte produkční hodnoty podle `.env.example`, oprávnění `600`. Soubor leží **mimo checkout**, nevypisuje se do logů a není artefaktem. Na prvním nasazení musí být vyplněny bootstrap přihlašovací údaje.
4. V GitHub vytvořte prostředí `lan-production`, podle možností účtu zapněte schvalování a omezení na `main`. Samotný název environmentu bez nastavených pravidel schválení nevynucuje.
5. Spusťte `Verify and deploy on Raspberry Pi`. `deploy=false` pouze ověřuje; `deploy=true` spustí po ověření a případném schválení nasazení. Stejná concurrency skupina serializuje CI i deployment, aby se testovací porty nepotkaly.

Před aktualizací existující běžící DB uloží deployment custom-format `pg_dump` do `$HOME/.local/share/vykazprace/backups`. Při chybě zálohy nepokračuje. Po spuštění vyžaduje zdravou sestavu; automatický rollback databázových migrací **neprovádí**. Zálohy přenášejte mimo Pi a jejich retenci spravujte samostatně.

Sestava obsahuje samostatné služby `web` a `admin` s vlastními Dockerfiles, společné `api` a `db`. Při přechodu ze společného klienta doplňte do produkčního env **`ADMIN_HOST`**, odlišný od `APP_HOST`, nasměrujte DNS na Pi a povolte LAN port 8443. E2E používá izolované porty 18443 a 19443.

Testovací reporty zůstávají na runneru v `End2EndTesting/runtime`; nejsou automaticky nahrávány na externí službu. Produkční Docker logy mají omezenou rotaci (3 × 10 MB na službu). Workflow YAML nelze spustit přímo z adresáře bez GitHub repozitáře — soubory na `L:\repos\VykazPrace` nejprve standardně začleňte do repozitáře; implementace nic necommituje.
