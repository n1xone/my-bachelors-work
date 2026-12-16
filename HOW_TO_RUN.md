# Návod k použití

## Příprava a spuštění

Nainstalujte .NET 10 SDK a Node.js s npm. Pro testovací Camundu potřebujete spuštěný Docker s Compose. V kořenové složce projektu sestavte webový editor a spusťte aplikaci.

```bash
cd BpmnEditor
npm ci
npm run build
cd ..
dotnet run
```

Otevře se okno s volbami **Testovací Camunda · bezpečné testování** a **Hlavní Camunda · hlavní server**. Výsledky se zobrazují vpravo. Starší zprávy najdete v rozbalovacím protokolu. Chyba zůstává viditelná do další akce.

## Jazyk aplikace a nástrojů

Aplikace a klient `ProcessClient` používají české prostředí nezávisle na jazyku systému. Příkazy CLI vracejí data v původním formátu API. Názvy z importovaných procesů, hodnoty proměnných a odpovědi serveru se zobrazují v původním znění.

Jazyk sestavení řídí .NET SDK. Pro český výstup v aktuálním terminálu Bash použijte `export DOTNET_CLI_UI_LANGUAGE=cs-CZ`. V PowerShellu použijte `$env:DOTNET_CLI_UI_LANGUAGE = "cs-CZ"`. Nastavení platí pro následující příkazy v daném terminálu.

## Připojení ke Camundě

Hlavní Camunda musí být spuštěna samostatně. Výchozí adresa je `http://localhost:8080/engine-rest/`; jinou nastavíte například takto:

```bash
CAMUNDA_URL=http://localhost:8081/engine-rest/ dotnet run
```

Přihlášení HTTP Basic: `CAMUNDA_USERNAME`, `CAMUNDA_PASSWORD`. Testovací server používá vlastní `CAMUNDA_SANDBOX_USERNAME`, `CAMUNDA_SANDBOX_PASSWORD`.

## Upravit kopii a ověřit ji odděleně

1. Vyberte testovací prostředí. Katalog stáhne nejnovější definice hlavní Camundy do místních kopií. Již uložené úpravy se zachovávají; při nedostupném serveru lze použít uložený katalog.
2. Otevřete **Modely procesů → Uložené procesy Camundy** a vyberte proces. V nabídce **Testovací koncepty** můžete také importovat soubor nebo obnovit katalog.
3. Zvolte **Otevřít ve vizualizátoru**. V prohlížeči přesouvejte bloky, měňte názvy a propojení pomocí palety BPMN. Nástroje, stavové zprávy a nabídky jsou česky. Názvy převzaté z vašich procesů zůstávají původní.
4. Zvolte **Uložit**. Cílová Camunda je uvedena v editoru. Případné nové údaje pro migraci vyplňte v desktopovém okně. Během ukládání je změna modelu a návrat zablokován.
5. Zvolte **Zpět do aplikace**. Neuložené změny se zahodí jen po potvrzení. Pokud jste kartu zavřeli ručně, použijte návratové tlačítko v desktopu; předtím vždy změny uložte. Odkaz a tlačítko v desktopu umožňují editor znovu otevřít.
6. Vyberte **Otevřít a otestovat lokálně na jiném portu (18080)**. Aplikace podle potřeby spustí samostatnou Camundu přes Docker Compose, počká na připravenost, nasadí koncept a nabídne novou testovací instanci. Stav původní instance se nekopíruje.
7. V přehledu instance ověřte úlohy, proměnné, aktivity a incidenty. Hlavní instance zůstává na původní verzi.

Ruční spuštění testovacího serveru a přímá kontrola definic:

```bash
docker compose -f docker-compose.sandbox.yml up -d
dotnet run -- sandbox definitions
```

Administrace je na `http://127.0.0.1:18080/camunda/`. Volba testu v terminálovém režimu otevře přímo definici v Cockpitu. V desktopovém režimu pokračuje ovládání v aplikaci.

## Publikovat nebo aktualizovat hlavní proces

**Publikovat testovací model na hlavní Camundu** přenáší celý balíček včetně doprovodných BPMN, DMN a formulářů. Před nasazením zkontrolujte soubor a server a potvrďte akci. Stejné ID procesu vytvoří novou hlavní verzi; existující instance se tím nemigrují.

Pro přímou úpravu běžících hlavních instancí otevřete **Hlavní Camunda → Modely procesů → verze → Upravit živý proces ve vizualizátoru**. Uložení se v tomto případě týká hlavního serveru. Nová pole již navštívených formulářů se vyžádají v aplikaci; po úspěšné migraci proces pokračuje se stejným ID. Nepodporovanou změnu odmítne Camunda. Po částečné chybě ověřte stav a zopakujte uložení pro dokončení obnovy. Podrobnosti jsou v [README.md](README.md#aktualizace-běžících-instancí).

Java delegáty, externí pracovníci a služby se nepřenášejí s BPMN. V testovacím prostředí potřebují vlastní instalaci a připojení k testovacím systémům. Závislosti v jiných nasazeních importujte samostatně.

## Úlohy, hodnoty a historie

V přehledu instance jsou dostupné uživatelské i externí úlohy, zprávy/signály, proměnné, pozastavení/obnovení, historie, podprocesy, úlohy enginu, přijímací aktivity, zrušení a aktualizace verze. Tlačítko **Obnovit** načte aktuální stav.

Uživatelskou úlohu lze převzít, uvolnit nebo dokončit odesláním formuláře. Externí úloha se zamyká až po zadání výstupů; její dokončení předává výsledek práce a samo neprovádí obchodní činnost. Vyčerpání pokusů může vytvořit incident. U časovače lze změnit počet pokusů nebo jej provést před termínem.

Pole se načítají z `camunda:formData`. U standardních fakturačních ukázek jsou doplněné nápovědy; další proměnné lze přidat podle názvu a typu. Technické názvy typů odpovídají Camundě:

| Typ | Zadání |
| --- | --- |
| `String` | Text |
| `Boolean` | `ano/ne` nebo `true/false` |
| `Integer`, `Long` | Celé číslo |
| `Double` | Číslo s desetinnou čárkou nebo tečkou |
| `Date` | Například `27.07.2006`, `2006-07-27` nebo datum s časovým pásmem |
| `Json` | Platný JSON; server musí daný typ podporovat |
| `Object` | Objekt Camundy s poli `value`, `type: "Object"` a `valueInfo` |
| `File` | Cesta k souboru; v desktopu lze použít výběr souboru |
| `Null` | Prázdná hodnota |

Prázdný vstup ponechá navrženou hodnotu nebo přeskočí nepovinné pole. **Zrušit zadávání** odpovídá terminálovému `:back`. Hodnoty se předávají po dokončení formuláře. Oprávnění a validaci určuje Camunda. Hodnota `demo` při převzetí úlohy není přihlášením.

Odstranění nasazení vyžaduje potvrzení a netýká se jen jedné definice: odstraňuje celý balíček. Nepoužívá kaskádu a nesmaže běžící instance; Camunda může operaci kvůli vazbám odmítnout.

## Terminál a ukázky

```bash
dotnet run -- terminal
dotnet run -- menu
dotnet run -- sandbox menu
dotnet run -- help
dotnet run -- watch
dotnet run -- visualize models/registration-console.bpmn
```

V terminálu `0` vrací zpět, `:back` ruší zadávání a Enter obnovuje přehled instance. Editor lze zavřít i Ctrl+C. Prefix `sandbox` směruje operace na port 18080; bez něj se používá hlavní připojení.

Příklad objednávky (jen v testovacím prostředí):

```bash
dotnet run -- sandbox deploy models/order-approval.bpmn
dotnet run -- sandbox start order_approval
dotnet run -- sandbox tasks <ID-instance>
dotnet run -- sandbox complete <ID-schvalovací-úlohy> samples/order-approved.json
dotnet run -- sandbox fetch prepare_order cli-worker <ID-instance>
dotnet run -- sandbox external-complete <ID-externí-úlohy> cli-worker
dotnet run -- sandbox message <ID-instance> order_delivered
```

Zamítnutí lze předat souborem `samples/order-rejected.json`. Schválení pokračuje přípravou a doručením; zamítnutí proces ukončí.

Registrační ukázku nasaďte pomocí `dotnet run -- sandbox deploy models/registration-console.bpmn`. Spusťte `console_registration`, v úloze **Vyplnit registraci** zadejte jméno, oddělení a schválení. Při schválení dokončete externí úlohu `store_registration` a předejte zprávu `registration_confirmed`. Jde o simulaci; neposílá e-maily a nezapisuje do podnikové databáze.

Standardní aplikace Camundy Invoice/ReviewInvoice má vlastní anglické názvy. V procesu `invoice` zadejte dodavatele, částku, číslo, kategorii `Misc` a přílohu. Po schválení dokončete přípravu převodu; archivaci provádí server. Zamítnutí vytvoří podproces `ReviewInvoice`, který otevřete z přehledu rodiče. Přiřaďte kontrolora `demo` a nastavte `clarified` na `ano`; potom lze fakturu znovu schválit. Tato ukázka vyžaduje serverovou aplikaci včetně Java závislostí, samotné BPMN nestačí.

## Ověření projektu

Všechny sady včetně dvou dočasných Camund spustíte příkazem `python3 tests/run_all.py`. Protokoly jsou ve složce `.test-results/`.

Postupy testů a požadavky na oddělené servery jsou v [README.md](README.md#testy). Testy s živou Camundou vytvářejí vlastní data; nespouštějte je na produkčním serveru. Běžné unit testy a desktopové testy bez živého scénáře server ani grafickou relaci nepotřebují.
