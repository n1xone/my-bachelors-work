# Camunda.Api pro externí aplikace

Knihovna pro .NET 10 poskytuje programový přístup k procesům v Camundě 7. Desktopová aplikace, CLI a externí klient používají stejné rozhraní. Každý klient spravuje své připojení.

Programy mohou číst stav instance z vlastnosti `ProcessState.Status` nebo z pole `status` ve výstupu příkazu `state`. Například hodnota `Waiting` se ve výpisu ukázkového klienta zobrazuje jako „Čeká“. Pro automatizaci používejte hodnoty rozhraní API nebo JSON.

```mermaid
flowchart TD
    G["Desktop Avalonia"] --> U["Interaktivní ovládání"]
    T["Terminálové menu"] --> U
    U --> A["Camunda.Api · IProcessClient"]
    C["Příkazy CLI"] --> A
    D["Samostatný ProcessClient"] --> A
    V["Budoucí verifikační komponenta"] -.-> A
    A -->|"REST"| E["Camunda 7 Engine"]
```

[CamundaClient](src/Camunda.Api/CamundaClient.cs) implementuje [IProcessClient](src/Camunda.Api/IProcessClient.cs), který rozšiřuje [ICamundaClient](src/Camunda.Api/ICamundaClient.cs). Původní rozhraní zůstává použitelné i pro vlastní implementace. Knihovna má vlastní projekt bez závislosti na Avalonia, terminálu, editoru a ukázkových modelech.

Desktop zobrazí údaje z `GetStateAsync` a čeká na volbu uživatele. [Samostatný klient](demo/ProcessClient/Scenario.cs) vybere obsluhu podle skutečné úlohy, tématu nebo události. API sestaví dotazy, poskytne typovaná data a provede požadované operace. Přechody a vyhodnocení podmínek v BPMN provádí engine.

C# knihovna umožňuje přímé použití typů, asynchronních metod a rušení požadavků v jiné aplikaci. CLI zpřístupňuje vybrané operace také skriptům přes JSON. Další HTTP server by vyžadoval vlastní nasazení a správu přístupu. Pro integraci v .NET stačí reference na knihovnu.

## Samostatný program

Z kořene repozitáře můžete vytvořit klienta ve vedlejším adresáři.

```bash
dotnet new console -f net10.0 -o ../Observer
dotnet add ../Observer/Observer.csproj reference src/Camunda.Api/Camunda.Api.csproj
```

Následující příklad je celý obsah `../Observer/Program.cs`. Vypíše první stránku aktivních instancí a u každé zjistí možné další kroky. Ke spuštění použijte `dotnet run --project ../Observer`.

```csharp
using Camunda.Api;

using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
var ct = limit.Token;
using var http = CamundaClient.CreateHttpClient(
    "http://127.0.0.1:18080/engine-rest/",
    Environment.GetEnvironmentVariable("CAMUNDA_SANDBOX_USERNAME"),
    Environment.GetEnvironmentVariable("CAMUNDA_SANDBOX_PASSWORD"));
IProcessClient api = new CamundaClient(http);

foreach (var instance in await api.GetInstancesAsync(ct: ct))
{
    var state = await api.GetStateAsync(instance.Id, ct: ct);
    Console.WriteLine($"{state.InstanceId} {state.Status}");
    foreach (var action in state.CandidateActions)
    {
        Console.WriteLine($"{action.Kind} {action.ActivityId} {action.TargetId}");
        var element = state.Model?.Elements.FirstOrDefault(e => e.Id == action.ActivityId);
        foreach (var field in element?.Fields ?? [])
            Console.WriteLine($"  {field.Id} {field.Type} required={field.Required}");
    }
}
```

Volající vlastní `HttpClient` a může dodat i vlastní konfiguraci HTTP(S) s `BaseAddress` zakončenou lomítkem. Pomocná metoda nastaví časový limit 30 sekund a při zadání uživatele HTTP Basic. Jedno připojení lze sdílet mezi voláními. Všechny asynchronní metody klienta přijímají `CancellationToken`.

## Pozorování instance

[ProcessState](src/Camunda.Api/ProcessState.cs) spojuje data z několika čtecích dotazů. S `includeDetails: false` se vynechá model a hodnoty proměnných. Tuto variantu používá přehled v GUI, CLI i automatická ukázka, která si model přečte jednou při startu.

| Údaj | Význam |
| --- | --- |
| `InstanceId`, `Instance` | Identita, přesná verze definice, business key a příznak pozastavení |
| `Status` | `Active` označuje běžící instanci bez zjištěného čekání. `Waiting` znamená viditelný bod čekání, `Suspended` pozastavení. |
| `History` | Po zániku běhové instance se vrátí historie. `Completed` a `Terminated` vyžadují odpovídající stav i čas konce. Při neprůkazném záznamu je stav `Unknown`. |
| `ActivityTree` | Strom aktivních instancí aktivit, ID větví a asynchronní přechody v `ChildTransitionInstances` |
| `UserTasks`, `ExternalTasks` | ID úloh, přiřazení, klíč aktivity, téma, pracovník, pokusy, konec zámku a chyba podle druhu úlohy |
| `Subscriptions`, `Jobs`, `Incidents`, `ChildInstances` | Čekání na události, časovače a další práce enginu, chyby a volané procesy. Každé dítě lze načíst podle jeho ID. |
| `Model`, `Variables` | [BpmnModel](src/Camunda.Api/BpmnModel.cs) pro přesnou definici a slovník typovaných proměnných běžící instance, pokud byly vyžádány |
| `CandidateActions` | Návrhy kroků pro pozorovaný stav a předanou identitu. Oprávnění a platnost zápisu vyhodnocuje Camunda. |

Stav `Waiting` může vzniknout při uživatelské, externí či přijímací úloze, odběru události, čekání na podproces nebo práci s termínem. Jiná paralelní větev může pokračovat. Incidenty se vyhodnocují samostatně. Prázdný seznam akcí sám o sobě nedokazuje uváznutí.

K propojení úlohy a modelu použijte `TaskDefinitionKey` u uživatelské úlohy nebo `ActivityId` u externí úlohy. `BpmnElement.Fields` obsahuje deklarace `camunda:formData`, včetně typu, popisku, výchozí hodnoty, voleb a validačních omezení. `Required` rozpozná výslovné `required=true`. `GetTaskFormVariablesAsync` vrátí hodnoty dostupné pro formulář. Samotná přítomnost proměnné neznamená povinný vstup. Externí HTML formuláře, výrazy a pravidla obchodních služeb musí interpretovat jejich obsluha.

## Provedení kroku

Příklad po spuštění ukázky na testovacím serveru využívá stejné proměnné `api` a `ct` jako výše. Vybere verzi v tenantu ukázky a zamítne jednu novou objednávku. Vstup `approved` zná obsluha objednávky.

```csharp
var version = (await api.GetVersionsAsync("order_approval", "api-demo", maxResults: 1, ct: ct)).Single();
var order = await api.StartByDefinitionAsync(version.Id, businessKey: $"DEMO-{Guid.NewGuid():N}", ct: ct);
var before = await api.GetStateAsync(order.Id, ct: ct);
var review = before.CandidateActions.Single(a =>
    a.Kind == ActionKind.SubmitForm && a.ActivityId == "review_order");
var inputs = new Dictionary<string, Variable> { ["approved"] = Variable.Boolean(false) };
var result = await api.ExecuteActionAsync(review, inputs, ct: ct);
var after = await api.GetStateAsync(order.Id, ct: ct);
Console.WriteLine($"{result.Outcome} {before.Status} → {after.Status}");
```

Očekávaný výsledek je `Applied Waiting → Completed`. Kód celého automatického klienta včetně dalších větví je v [Program.cs](demo/ProcessClient/Program.cs) a [Scenario.cs](demo/ProcessClient/Scenario.cs).

| `ActionKind` | Cíl a vstupy |
| --- | --- |
| `SubmitForm` | ID úlohy a slovník hodnot. Pozastavené a delegované úlohy ve stavu PENDING se vynechají. U přiřazené úlohy musí odpovídat `ProcessActor.UserId`. |
| `LockExternal` | ID úlohy, `ProcessActor.WorkerId` a doba zámku v ms, standardně 30 000. Nulový počet pokusů, cizí zámek nebo nečitelný čas brání návrhu. |
| `CompleteExternal` | ID zamčené úlohy a výstupní proměnné. Pracovník musí mít odpovídající zámek. |
| `CorrelateMessage` | Jméno zprávy a ID instance. Při více pozorovaných odběrech stejné zprávy se korelace nenavrhuje. |
| `SendSignal` | Jméno a konkrétní `ExecutionId`. Signál se směruje na danou větev. |
| `TriggerReceiveTask` | ID větve přijímací úlohy a hodnoty. Nový průchod stejným prvkem má jiné `ActivityInstanceId`. U příjmu zprávy má přednost korelace. |

Pracovník používá jedinečné ID. Po úspěchu `LockExternal` si uchová `actor = actor with { LockedTask = result.LockedTask }` a znovu načte stav s tímto aktérem. U `FetchAndLockAsync` lze stejně použít vrácenou úlohu. Každou zamčenou práci sleduje zvlášť. Samotný údaj `WorkerId` může být v enginu vyplněn i v době čekání po chybě. API porovnává vlastníka, ID úlohy, pokusy a konec zámku. Čas posuzuje podle hodin klienta. Při čtení vstupů přes `GetExternalTaskVariablesAsync` se zohlední proměnné větve. Po dokončení či nahlášení chyby zahoďte údaje o zámku. Při přerušení po zamčení může být úloha nedostupná do vypršení zámku.

### Výsledky a souběh

`ExecuteActionAsync` před zápisem načte nový stav a ověří kandidáta včetně identifikátorů. Změna mezi kontrolou a zápisem je stále možná. `ProcessActor` pouze pomáhá filtrovat úlohy. Oprávnění vyplývají z přihlášení.

- `Applied` znamená potvrzenou operaci. Další stav zjistíte novým čtením.
- `Stale` označuje změnu cíle, ztrátu zámku, nedostupný cíl nebo konflikt. Vyberte akci z aktuálního pozorování.
- `Rejected` označuje nepodporovanou akci nebo odmítnutí požadavku, například kvůli právům nebo vstupům.
- `Unknown` připouští provedení zápisu, například při výpadku spojení či odpovědi 5xx. Zahrnuje i situaci, kdy engine potvrdil zamčení, ale podrobnosti zámku se nepodařilo načíst. Před dalším rozhodnutím zkontrolujte instanci a historii.

Výsledek nese původní akci, případný HTTP stav a podrobnosti chyby. Klient automaticky neopakuje zápisy. Chyby čtení a přímých operací se hlásí jako `CamundaException` s `StatusCode` a `ResponseBody`, případně `HttpRequestException` při chybě spojení. Pokud instanci nenajde ani historie, předá se chyba 404. Chybné argumenty vyvolají `ArgumentException`, zrušení volajícím `OperationCanceledException`. Také při zrušení během zápisu může být výsledek nejistý.

## Přehled přímých operací

Následující metody mají příponu `Async`. U seznamů se používají parametry `firstResult` a `maxResults`, standardně 0 a 100. Všechny stránky lze načíst pomocí `Pagination.ReadAllAsync((o, n) => api.GetDefinitionsAsync(o, n, ct))`.

| Oblast | Metody |
| --- | --- |
| Definice a model | `GetDefinitions`, `GetDefinition`, `GetVersions`, `GetBpmn`, `GetModel`. Bez tenantu vybere `GetVersions` pouze verze bez tenantu. |
| Nasazení | `Deploy`, `DeployResources`, `GetDeploymentResources`, `GetDeploymentResource`, `DeleteDeployment` |
| Instance | `Start`, `StartByDefinition`, `GetInstances`, `GetInstance`, `GetChildInstances`, `SetSuspended`, `Cancel` |
| Aktivity a události | `GetActivities`, `GetExecutions`, `GetSubscriptions`, `TriggerExecution`, `CorrelateMessage`, `SendSignal` |
| Uživatelské úlohy | `GetTasks`, `GetTask`, `GetTaskFormVariables`, `ClaimTask`, `UnclaimTask`, `SubmitTaskForm`, `CompleteTask` |
| Externí úlohy | `GetExternalTasks`, `GetExternalTask`, `GetExternalTaskVariables`, `FetchAndLock`, `LockExternalTask`, `CompleteExternalTask`, `FailExternalTask`, `SetExternalTaskRetries` |
| Data | `GetVariables`, `GetVariable`, `GetVariableData`, `SetVariables`, `DeleteVariables` |
| Úlohy enginu a incidenty | `GetJobs`, `SetJobRetries`, `ExecuteJob`, `GetIncidents` |
| Historie | `GetProcessHistory`, `GetHistory`, `GetActivityHistory` |
| Migrace | `GenerateMigration`, `ValidateMigration`, `Migrate` |

`Variable` obsahuje `Type`, JSON hodnotu `Value` a volitelná metadata `ValueInfo`. Existují tovární metody pro String, Boolean, Integer, Long, Double, File a Null. Typy Date, Json a serializovaný Object lze vytvořit konstruktorem podle formátu enginu. Obsah binárního souboru se čte samostatně do paměti. [Datové typy](src/Camunda.Api/Models.cs) a [REST API Camundy 7.24](https://docs.camunda.org/rest/camunda-bpm-platform/7.24/).

## Použití při verifikaci

1. Pro každé `DefinitionId` načíst `GetModelAsync` a uložit původní XML. Z prvků a vazeb `SourceRef` a `TargetRef` lze sestavit graf, včetně podmínek a výchozích toků. Pro další sémantiku, například časové výrazy, použít XML.
2. V `ActivityTree` spojit `ActivityId` se statickým prvkem. Zachovat i konkrétní ID výskytu a větve, protože stejná aktivita může běžet vícekrát. Evidovat hodnoty proměnných, čekání a incidenty podle dostupných práv.
3. Porovnat pozorování s dovolenými stavy modelu. Pro experiment na odděleném enginu vybrat kandidáta, dodat testovací data, provést akci a znovu načíst stav. Při změně `DefinitionId` načíst příslušnou verzi grafu.
4. Výsledek porovnat s historií procesu a aktivit. Krátké přechody mezi dotazy mohou uniknout a souběžné změny mohou ovlivnit i stránkování. Snímek není atomický. Závěry o dosažitelnosti nebo uváznutí vyžadují vlastní formální analýzu a znalost okolí procesu.

## Ověření a ukázka

[Spuštění automatické ukázky](README.md#programové-řízení-bez-gui) používá testovací port 18080 a tenant `api-demo`. Klient spouští přesné definice z vlastního nasazení. Přihlášení používá `CAMUNDA_SANDBOX_USERNAME` a `CAMUNDA_SANDBOX_PASSWORD`. Jinou testovací adresu lze nastavit pomocí `CAMUNDA_DEMO_URL` a případně `CAMUNDA_DEMO_USERNAME`, `CAMUNDA_DEMO_PASSWORD`. Hlavní `CAMUNDA_URL` klient nečte. Lokální port 8080 odmítá.

Celá ukázka má limit dvě minuty, jedna instance 32 akcí. Návratové kódy jsou 0 pro ověřený výsledek, 1 při chybě nebo překročení limitu, 2 pro chybný argument, 3 při čekání či chybějící obsluze a 130 při Ctrl+C. Rozpracovanou instanci lze dohledat podle vypsaného ID. Příkaz `dotnet run -- sandbox state ID` vypíše lehký snímek JSON pro výchozí testovací server bez identity pracovníka a bez hodnot procesních proměnných.

```bash
dotnet build demo/ProcessClient -c Release
dotnet run --project tests/Camunda.Api.Tests
python3 tests/run_all.py
```

První dvě kontroly fungují bez enginu. [Celá sada](README.md#testy) používá dvě dočasné Camundy a zahrnuje i samostatný proces externího klienta. Pokusy s neznámou úlohou, cyklem a časovačem probíhají na dočasných kopiích modelů.
