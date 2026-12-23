# End-to-end testování

Po vzoru `ADP2/End2EndTesting`: samostatná složka pro scénáře, spouštěcí PowerShell skript, readiness kontroly, explicitní assertiony a ignorované runtime výstupy. Výkazy nemají externí integrace, proto není potřeba falešné DCI ani jiná náhradní služba. Prohlížeč používá **skutečné přihlášení**, ne podvržený token.

## Spuštění

Celý balík z kořene:

```powershell
.\Powershell\Test-All.ps1
```

Vyžaduje PowerShell 7, .NET SDK 10, Node.js 22 LTS, Docker/Compose 2.24.4+, volné loopback porty `18443` a `19443` (lze přepsat `SMOKE_WORKER_PORT` a `SMOKE_ADMIN_PORT`) a podsíť `172.29.171.0/24`. Pracovní klient používá `https://localhost:18443`, samostatná administrace `https://127.0.0.1:19443`; různí hosté oddělují cookies. Playwright používá Chromium. Na Linuxu/Pi jednou nainstalujte jeho systémové závislosti (vyžaduje správce):

```bash
cd End2EndTesting
npm ci
npx playwright install-deps chromium
```

Samostatné vrstvy z kořene:

```powershell
.\Pipeline\Test-Backend.ps1
.\Pipeline\Test-Client.ps1
.\Pipeline\Test-End2End.ps1
# Pouze unit testy bez Dockeru:
dotnet test vykaz-prace-api\VykazPrace.Api.sln --filter Category=Unit
```

`Test-End2End.ps1` obnoví závislosti a prohlížeč, potom zavolá `Test-Worklog.ps1`. Ten vytvoří náhodný Compose projekt, hesla a vlastní volumes, sestaví všechny čtyři obrazy, ověří zdraví sestavy, spustí `scenarios/complete-worklog.spec.ts` a v `finally` odstraní **jen vlastní testovací prostředky**. Nesahá do produkčního `.env`, DB, klíčů ani CA. Úspěch se hlásí pouze po úspěšných assertions; chyba vrací nenulový exit code.

## Pokrytí funkcionality MVP

| Oblast | Unit / integrace | Browser E2E |
|---|---|---|
| Přihlášení, odhlášení, serverové role, CSRF, limit pokusů | ano | Worker, Controller a SuperAdmin; skryté administrační akce |
| Samostatná administrační služba | role SuperAdmin v API | vlastní HTML/aplikace, jiný origin, oddělené přihlášení, zamítnutí Worker/Controller relace |
| Zákazníci: přidání, úprava, unikátní alias, deaktivace/aktivace | ano | ano včetně chyby duplicitního aliasu |
| Historický neaktivní zákazník | zachovaná vazba, zákaz nového výkazu, povolení původní vazby | totéž přes UI |
| Objednávky a úkoly | odhad ceny, návrh/schválení, aktivita, zápis bez objednávky, záloha vazeb | vytvoření schválené objednávky, zápis bez výběru objednávky |
| Pracovníci a kontroloři: založení, deaktivace/aktivace, reset hesla, přiřazení | ano, okamžité zneplatnění relací a validační pravidla | ano |
| Oprávnění Controller/Worker | assignment scope, IDOR, editace/export, zákaz nepřiřazených ID | Controller klient, výběr přiřazených pracovníků a export |
| Vlastní změna hesla | správné/chybné původní heslo, ukončení relace | shoda potvrzení, změna, nové přihlášení |
| Výkazy: vložení, úprava, smazání | vlastní i neoprávněné cizí požadavky, konfliktní verze | ano, i potvrzení/zrušení smazání |
| Vstupy | datum v pražském pásmu, budoucnost, meze hodin/přesnost, popis, zákazník, schválená objednávka | formulářová validace hodin a objednávky |
| Filtry pracovník/období/zákazník a součty | všechny filtry, obrácené/příliš dlouhé období | hlavní kombinace, chyba období, prázdný přehled |
| Stránkování | 105 záznamů, 2 stránky bez duplicit, součet přes všechny stránky | nepoužívá stovky UI zápisů |
| PDF/RTF | české znaky, font, původní měsíční výkaz, úkolový výkaz bez Od–Do se sloučenými duplicitami | skutečné stažení celkových i per-projektových výkazů vlastního/vybraného pracovníka |
| Logování | Moq ověření úrovní a auditních údajů | serverové logy jsou součástí runtime diagnostiky |
| UX/provoz | migrace nad skutečným PostgreSQL, model bez chybějících migrací | skutečné HTTPS/Secure cookies, mobilní rozložení, výpadek sítě a zotavení |

Testy pokrývají celý implementovaný rozsah MVP, nikoli neexistující funkce jako fakturace nebo auditní UI. Žádná konečná sada testů není důkazem absence všech chyb.

## Výsledky a diagnostika

- `runtime/dotnet-results/*.trx`: backend výsledky.
- `runtime/report/index.html`: Playwright HTML report (`npx playwright show-report runtime/report` v této složce).
- `runtime/results/`: trace při selhání; `npx playwright show-trace <cesta>` otevře lokální prohlížeč trace.
- `runtime/server.log`: JSON auditní/HTTP logy API a výstupy Caddy/PostgreSQL z testovací sestavy.

`runtime/` se necommituje ani nekopíruje do Docker build kontextu. Trace může obsahovat **dočasné testovací** cookies a přihlašovací údaje; nepoužívejte produkční hesla a neposílejte jej veřejně. Všechny scénáře používají izolovaná testovací data, aplikaci před seedem nemusíte ručně připravovat.
