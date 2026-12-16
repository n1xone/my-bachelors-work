# Správa procesů BPMN v Camundě

Bakalářský projekt v C# / .NET 10: desktopová aplikace Avalonia, vizuální editor BPMN v prohlížeči a samostatně použitelná knihovna `Camunda.Api` pro REST API Camundy 7. Rozhraní, nápověda a dokumentace projektu jsou česky. Technické identifikátory, příkazy a názvy z externích procesů se nepřekládají; podrobnosti chyb serveru se zachovávají v původním znění.

## Programové řízení bez GUI

Knihovna poskytuje společné rozhraní `IProcessClient` pro desktop, CLI i samostatnou aplikaci. Metoda `GetStateAsync` spojuje stav instance s aktivními prvky, úlohami a návrhy akcí. Metoda `ExecuteActionAsync` před zápisem znovu ověří vybranou akci. Rozhodnutí, kterou akci provést a s jakými daty, patří klientovi. [Architektura, smlouva API a příklady v C#](API.md).

Pro samostatnou ukázku stačí .NET 10 SDK a Docker s Compose. Příkazy spusťte z kořene projektu.

```bash
docker compose -f docker-compose.sandbox.yml up -d
curl -fsS --retry 30 --retry-all-errors --retry-delay 2 http://127.0.0.1:18080/engine-rest/version
dotnet run --project demo/ProcessClient -- all
```

Klient nasadí dvě ukázkové BPMN do tenantu `api-demo` v testovací Camundě. Sám spustí a vyhodnotí čtyři instance. Očekávaný výsledek je `Hotovo. Ověřených scénářů: 4.` Jednotlivé varianty lze vybrat argumentem `new`, `existing`, `approve` nebo `reject`. Externí služby jsou simulované. [Krátký scénář obhajoby v ruštině](DEMO_GUIDE.md).

## Spuštění

Potřebujete .NET 10 SDK, grafické prostředí a pro sestavení editoru Node.js s npm. Pro automatické spuštění testovací Camundy musí být nainstalovaný a spuštěný Docker s Compose.

```bash
cd BpmnEditor
npm ci
npm run build
cd ..
dotnet run
```

Otevře se desktopové okno. Vyberte **Testovací Camunda** nebo **Hlavní Camunda**. Procesy, úlohy, proměnné a historii ovládáte tlačítky. Editor diagramu se otevírá v prohlížeči. Po úpravě zvolte **Uložit** a **Zpět do aplikace**. Případné údaje pro migraci vyplňte v desktopovém okně. Při návratu z prohlížeče se neuložené změny zahazují pouze po potvrzení.

Výchozí hlavní server je `http://localhost:8080/engine-rest/`; testovací server je `http://127.0.0.1:18080/engine-rest/`. Hlavní připojení lze změnit:

```bash
CAMUNDA_URL=http://localhost:8081/engine-rest/ dotnet run
```

Hlavní přihlášení používá `CAMUNDA_USERNAME` a `CAMUNDA_PASSWORD`; testovací přihlášení má vlastní `CAMUNDA_SANDBOX_USERNAME` a `CAMUNDA_SANDBOX_PASSWORD`. Přihlašovací údaje hlavního serveru se do testovacího prostředí automaticky neposílají.

## Postup práce s testovací kopií

1. Vstup do testovacího prostředí stáhne nejnovější verzi každého procesu a tenantu z hlavní Camundy do `.sandbox-models/camunda/`. Import používá pouze čtecí požadavky. Existující úpravy se nepřepisují; při nedostupnosti hlavního serveru lze pracovat s uloženým katalogem.
2. V nabídce **Modely procesů → Uložené procesy Camundy** vyberte model a otevřete vizualizátor. Katalog lze obnovit v **Testovací koncepty → Obnovit katalog z hlavní Camundy**.
3. V prohlížeči upravte diagram a zvolte **Uložit**. Uložení nasadí koncept a aktualizuje jeho aktivní instance pouze v připojené Camundě. Cílový server je uveden v editoru.
4. Po návratu zvolte **Otevřít a otestovat lokálně na jiném portu (18080)**. Aplikace podle potřeby spustí testovací Camundu přes Docker Compose, počká na připravenost, nasadí kopii a nabídne spuštění nové instance. Test začíná od začátku; stav běžící původní instance se nekopíruje. V terminálovém režimu se navíc otevře daná definice v Cockpitu, v desktopu pokračujete v aplikaci.
5. **Publikovat testovací model na hlavní Camundu** je samostatná potvrzovaná operace. Přenáší celý importovaný balíček včetně BPMN, DMN a formulářů, názvů zdrojů a tenantu. Vytvoří novou verzi pro budoucí spuštění; původní běžící instance zůstávají na své verzi.

Ruční spuštění testovací Camundy:

```bash
docker compose -f docker-compose.sandbox.yml up -d
```

Její webová administrace je na `http://127.0.0.1:18080/camunda/`. Nový kontejner neobsahuje standardní fakturační ukázku; existující nasazení se automaticky nemažou. Modely v `models/` jsou výslovně spouštěné testovací příklady.

Import nepřenáší Java delegáty, spuštěné externí pracovníky, databáze ani závislosti z jiných nasazení. Ty je nutné připravit odděleně. Odkazy na konkrétní verze podprocesů mohou vyžadovat úpravu. Kontrola adres brání použití místního testovacího portu jako hlavního serveru, nerozpozná však libovolné proxy nad stejnou databází.

## Dostupné funkce

- Nasazení BPMN a celých balíčků, seznam definic a verzí, export XML a odstranění nasazení bez kaskádního mazání instancí.
- Spuštění přesné verze, seznam instancí a podprocesů, pozastavení, obnovení a zrušení.
- Čtení a zápis typovaných proměnných včetně souborů, převzetí a uvolnění úloh a odeslání formulářů.
- Zamykání a dokončení externích úloh, hlášení chyby a změna počtu pokusů.
- Zprávy, signály, přijímací úlohy, strom aktivit, úlohy enginu, časovače, incidenty a historie.
- Úprava běžících procesů s migrací kompatibilních instancí a obnovou rozpracované aktualizace.

## Terminál

```bash
dotnet run -- terminal        # výběr hlavního nebo testovacího prostředí
dotnet run -- menu            # hlavní Camunda
dotnet run -- sandbox menu    # testovací Camunda
dotnet run -- help            # všechny příkazy a parametry
dotnet run -- watch           # průběžné sledování změn
dotnet run -- sandbox state ID # stav a návrhy akcí jedné testovací instance v JSON
dotnet run -- demo            # scénáře na připojené Camundě
dotnet run -- visualize models/order-approval.bpmn
```

V terminálovém menu se vybírá číslem, `0` vrací zpět a `:back` ruší zadávání. Enter v přehledu instance obnoví stav. Editor lze ukončit tlačítkem **Zpět do aplikace** nebo Ctrl+C. Podrobný postup je v [HOW_TO_RUN.md](HOW_TO_RUN.md).

## Aktualizace běžících instancí

**Hlavní Camunda → Modely procesů → vybraná verze → Upravit živý proces ve vizualizátoru** otevírá přímou aktualizaci hlavního serveru. **Uložit** nasadí koncept a migruje jeho běžící instance stejného procesu a tenantu. Testovací editor aktualizuje pouze testovací server. Příkaz `visualize` používá server vybraný případným prefixem `sandbox`.

ID instance, dokončená historie a kompatibilní aktuální úlohy se zachovávají. Nové údaje již navštívených formulářů se vyžádají v aplikaci nebo terminálu; údaje budoucích formulářů zůstávají pro jejich běžné provedení. Odstraněné proměnné se odstraní z běhového stavu, nikoli z historie.

Změna pouze schématu nepozastavuje provádění. Změna dat aktivní instanci krátce pozastaví a po úspěchu obnoví; původně pozastavená instance zůstává pozastavená. Odmítnutá migrace obnoví původní verzi. Částečná chyba dat po migraci ponechá instanci pozastavenou. Záznam obnovy v `.sandbox-models/.live-updates/` ukládá názvy proměnných, nikoli jejich hodnoty. Další uložení může dokončit rozpracované odstranění a obnovit původní stav i po restartu aplikace.

Mapování aktivit ověřuje Camunda. Odstranění aktuálního kroku vyžaduje kompatibilní náhradu; libovolnou změnu struktury nelze vždy migrovat. Již provedené obchodní akce se nevracejí zpět. Změny polí musí být popsány pomocí `camunda:formData`; externí HTML formuláře se automaticky neodvozují. Stránka staré definice v Cockpitu zůstává historickým pohledem; otevřete aktuální instanci.

## Struktura a knihovna

| Cesta | Obsah |
| --- | --- |
| `Program.cs` | Spuštění desktopu, připojení a příkazy CLI |
| `Desktop/` | Nativní okno, tlačítka, formuláře a propojení s webovým editorem |
| `BpmnEditor/`, `BpmnEditorHost.cs` | Vizuální editor, české překlady a místní HTTP server |
| `src/Camunda.Api/` | Veřejné rozhraní, model, snímek stavu, akce a REST klient |
| `demo/ProcessClient/` | Samostatná aplikace C# s obsluhou ukázkových procesů |
| `Console/InteractiveConsole*.cs` | Sdílené postupy pro desktop a terminál |
| `Console/SandboxWorkspace.cs`, `Console/SandboxEngine.cs` | Import, publikace a spuštění testovací Camundy |
| `Console/LiveUpdateRecovery.cs` | Obnova rozpracované aktualizace |
| `Console/VariableEditor.cs` | Formulářová pole a převod typovaných hodnot |
| `Console/ProcessWatcher.cs`, `Console/ScenarioDemo.cs` | Sledování a ukázkové scénáře |
| `models/`, `samples/`, `tests/` | Ukázkové procesy, vstupy a testy |

Knihovnu lze připojit odkazem na `src/Camunda.Api/Camunda.Api.csproj`:

```csharp
using Camunda.Api;
using var http = new HttpClient { BaseAddress = new Uri("http://localhost:8080/engine-rest/") };
ICamundaClient api = new CamundaClient(http);
foreach (var instance in await api.GetInstancesAsync(firstResult: 0, maxResults: 100))
    Console.WriteLine(instance.Id);
```

Volající vlastní `HttpClient`, nastavuje přihlášení a časový limit. Seznamy používají `firstResult/maxResults`; ukázka čte první stránku. `CamundaException` zachovává stav HTTP i odpověď serveru. Zápisy se automaticky neopakují, protože při ztrátě odpovědi už mohly být provedeny.

## Testy

Kompletní opakovatelné ověření (vyžaduje .NET, npm, Python 3, Docker a Chromium):

```bash
python3 tests/run_all.py
```

Příkaz sestaví projekt i samostatného klienta, ověří lokalizaci, spustí všechny níže uvedené sady i prohlížeč, vytvoří dva dočasné kontejnery na volných místních portech a nakonec je odstraní. Sada `tests/process_client.py` na dočasném serveru ověřuje také větvení, chybějící obsluhu, časovač a mez počtu akcí. Existující hlavní ani testovací server nezastavuje. Protokoly a `souhrn.json` uloží do `.test-results/`. Cestu k prohlížeči lze určit proměnnou `CHROMIUM_PATH`, obraz Camundy pomocí `CAMUNDA_TEST_IMAGE`.

Bez běžící Camundy:

```bash
dotnet build
dotnet build -c Release
dotnet run --project tests/Camunda.Api.Tests
dotnet run --project tests/Desktop.Tests
python3 tests/watch.py
node tests/localization.mjs
```

Živé testy spouštějte jen na samostatných testovacích serverech:

```bash
CAMUNDA_URL=http://127.0.0.1:28080/engine-rest/ python3 tests/console_flow.py
CAMUNDA_URL=http://127.0.0.1:28080/engine-rest/ dotnet run --project tests/LiveMigration
AUDIT_SOURCE_URL=http://127.0.0.1:28080/engine-rest/ AUDIT_TARGET_URL=http://127.0.0.1:28081/engine-rest/ dotnet run --project tests/Engine.Tests
AUDIT_DESKTOP_URL=http://127.0.0.1:28080/engine-rest/ dotnet run --project tests/Desktop.Tests
AUDIT_BROWSER_URL=http://127.0.0.1:28081/engine-rest/ node tests/browser_flow.cjs
```

Konzolový test vyžaduje standardní aplikaci Invoice/ReviewInvoice. Přehled pokrytí a omezení: [testy enginu](tests/Engine.Tests/README.md), [desktopové testy](tests/Desktop.Tests/README.md), [migrační testy](tests/LiveMigration/README.md).

## Opravená registrační ukázka

`models/prace_1.bpmn` zachovává obsah verze 17 a obnovuje propojení validace a obou paralelních větví podle verze 15. Nasazení provádějte nejprve na oddělené testovací Camundě. Soubor sám nemění existující hlavní definice ani instance. Externí témata `check_user`, `create_account`, `db_save` a `send_email` vyžadují pracovníka nebo ruční předání testového výsledku.

Adresní `fetch` vybírá a zamyká konkrétní úlohy požadované instance. Obecný odběr bez ID instance používá `fetchAndLock`. Zrušení s důvodem používá dávkovou operaci Camundy a čeká nejvýše 30 sekund na odstranění runtime instance. Při časovém limitu nebo přerušení ověřte uvedené ID dávky před opakováním. Tato operace vyžaduje oprávnění k vytvoření dávky a běžící job executor. Desetinný vstup přijímá tečku i čárku bez oddělovačů tisíců.

## Omezení

Projekt podporuje uvedené operace Camundy 7, nikoli celé REST API. Neobsahuje formální verifikátor, správu uživatelů ani obecný převod libovolných změn BPMN. Absence incidentu sama nedokazuje nepřítomnost uváznutí procesu.

Dotazy netvoří atomický snímek; sledování může minout změny mezi dotazy. Výsledek dokončené instance závisí na dostupnosti historie. Obchodní logiku externích úloh provádí samostatný pracovník; ruční dokončení pouze předává výsledek Camundě. HTML/JavaScript formuláře se v desktopu nevykonávají. Soubory se při nahrávání načítají do paměti. Pokud model BPMN neobsahuje diagram, editor se pokusí jeho prvky automaticky rozmístit.

Dokumentace: [REST API Camundy 7](https://docs.camunda.org/manual/7.24/reference/rest/) a [typované proměnné](https://docs.camunda.org/manual/7.24/reference/rest/overview/variables/).

## Příprava obhajoby

[Průvodce obhajobou v ruštině](DEFENSE_GUIDE_RU.md) vysvětluje zdrojový kód, průchod jedné operace až do enginu a 25 otázek s odpověďmi v češtině i ruštině. [Osmiminutová ukázka](DEMO_GUIDE.md) využívá testovací Camundu na portu 18080.

Pro samostatnou rozšířenou ruční ukázku s existujícím hlavním kontejnerem a kontrolou REST použijte následující příkazy.

```bash
docker start camunda7
curl -fsS http://localhost:8080/engine-rest/version
npm --prefix BpmnEditor ci
npm --prefix BpmnEditor run build
dotnet build
dotnet run --no-build
```

Testovací engine lze spustit příkazem `docker compose -f docker-compose.sandbox.yml up -d` a zastavit přes `docker compose -f docker-compose.sandbox.yml stop`. Editor zavřete tlačítkem **Zpět do aplikace**, desktopové okno tlačítkem **Zavřít aplikaci** a sledování v terminálu přes Ctrl+C. Hlavní kontejner lze po skončení práce zastavit pomocí `docker stop camunda7`.

Pro simulaci registrace spusťte `prace_1` s business key začínajícím `DEMO-`. Po sestavení lze obsloužit jedno téma příkazem `python3 demo/registration_worker.py ID TÉMA`. Skript používá stejné nastavení hlavního připojení jako CLI. Simulace porovnává adresu s `existing@example.invalid` a u ostatních témat předává výsledek simulované práce. Nevytváří záznam v databázi ani neposílá e-mail.
