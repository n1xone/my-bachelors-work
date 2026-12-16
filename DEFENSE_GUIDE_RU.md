# Как объяснить Camunda.Api на защите

Для репетиции открой [план на восемь минут](DEMO_GUIDE.md). Здесь собраны объяснения к исходникам. Ссылки с номерами строк относятся к версии проекта, подготовленной для защиты. В конце есть 25 вопросов на двух языках.

## Если запомнить всего три вещи

1. **Что я разработал.** Я сделал библиотеку C#, через которую программа может узнать состояние работающего процесса, получить возможные действия, выполнить выбранное и проверить результат.
2. **Кто принимает решения.** Клиент выбирает, как обработать известную задачу и какие данные вернуть. Camunda по модели BPMN определяет, какая ветка станет активной. Например, клиент передаёт `approved=false`, а переход к `order_rejected` записан в модели.
3. **Как это доказать.** Закрываю GUI, запускаю отдельный исполняемый проект, показываю четыре разных конца процессов. Затем открываю GUI на том же движке и сверяю ID и историю. Оба клиента могут работать независимо.

## Что именно называется API

API — это договор между автором программного компонента и его пользователем. В нашем случае пользователь — другой разработчик. Он видит, какие методы можно вызвать, что им передать, какие объекты они вернут и как обработать ошибку.

Представь, что разработчик верификатора уже знает ID экземпляра. Он пишет `await api.GetStateAsync(id)` и получает `ProcessState`. Внутри библиотека читает несколько ресурсов Camunda. Внешнему коду достаточно имён C#-методов и свойств.

| Уровень | Что видит вызывающая сторона | Где посмотреть |
| --- | --- | --- |
| Наш C# API | Методы, аргументы, модели, исключения, результаты операций | [IProcessClient.cs, 4–45](src/Camunda.Api/IProcessClient.cs#L4) |
| Реализация API | Получение и сопоставление данных, фильтрация действий, работа с HTTP | [CamundaClient.State.cs, 8–71](src/Camunda.Api/CamundaClient.State.cs#L8) |
| Camunda REST API | Сетевые запросы к ресурсам движка. Например, отправка полей через `POST task/{id}/submit-form` | [CamundaClient.Operations.cs, 19–26](src/Camunda.Api/CamundaClient.Operations.cs#L19) |
| Camunda Engine | Исполнение BPMN, условия переходов, состояние, задачи и история | [Пример условия в модели, 18–19](models/order-approval.bpmn#L18) |

**Почему библиотека — полноценный API.** Приложение .NET подключает её через `ProjectReference`, компилятор проверяет аргументы и тип результата. Вызов метода происходит внутри программы. Сеть нужна на следующем участке, между библиотекой и Camunda. Собственный веб-сервер добавил бы ещё одну развёртываемую службу. Для этой интеграции достаточно библиотеки. Для работы со скриптами уже есть CLI с JSON. Локальный HTTP-хост редактора обслуживает браузерную диаграмму, у него отдельная задача.

```mermaid
flowchart TD
    G["Окно Avalonia"] --> M["InteractiveConsole и Terminal"]
    T["Меню терминала"] --> M
    M --> A["Camunda.Api"]
    C["Команды CLI"] --> A
    P["ProcessClient"] --> A
    V["Будущий верификатор"] -.-> A
    A -->|"HTTP и JSON"| E["Camunda Engine"]
```

Каждая запущенная программа создаёт свой объект `CamundaClient`. Общими являются код, контракт и данные на одном движке. GUI может быть закрыт во время работы клиента.

## Слова и идентификаторы, которые легко перепутать

| Термин | Что это значит на примере заказа |
| --- | --- |
| `Key` | Ключ процесса `order_approval`. Может встречаться в нескольких версиях и у разных tenant. |
| `DeploymentId` | ID размещённого пакета ресурсов. Один пакет может содержать несколько определений. |
| `DefinitionId` | ID конкретной версии модели. По нему можно загрузить XML нужной версии. |
| `InstanceId` | ID одного выполнения модели. Два запуска одной версии дают два разных ID. |
| `BusinessKey` | Удобная метка прикладной системы, например `DEMO-…`. Её создаёт клиент. |
| `ActivityId` | Обозначение узла в модели, например `review_order`. У пользовательской задачи ему соответствует `TaskDefinitionKey`. |
| `ActivityInstanceId` | Отдельное посещение шага. При новом проходе цикла оно меняется. |
| `TargetId` | Конкретная цель предлагаемой операции. У формы это ID runtime-задачи, у сообщения — ID подписки для перепроверки, у принимающего шага — ID ветви. |
| `ExecutionId` | ID ветви исполнения, важен при параллельной работе и адресации сигнала. |
| `TopicName`, `WorkerId` | Тема внешней задачи и идентификатор обработчика, который получил блокировку. |

## Карта исходников

### Контракт и данные

**[src/Camunda.Api/IProcessClient.cs, 4–45](src/Camunda.Api/IProcessClient.cs#L4)**. Покажи наследование на строке 4 и две последние сигнатуры. Интерфейс расширяет [ICamundaClient](src/Camunda.Api/ICamundaClient.cs), где уже есть запуск, завершение задач, изменение переменных, события, история и миграция. Реализация обоих контрактов — один класс `CamundaClient`. Ключевое слово `partial` позволяет разместить его методы в нескольких файлах.

Фрагмент из строк 36–37 и 43–45.

```csharp
Task<ProcessState> GetStateAsync(string instanceId, ProcessActor? actor = null,
    bool includeDetails = true, CancellationToken ct = default);
Task<ActionResult> ExecuteActionAsync(ProcessAction action,
    IReadOnlyDictionary<string, Variable>? variables = null, ProcessActor? actor = null,
    long lockDuration = 30000, CancellationToken ct = default);
```

`Task<T>` обозначает асинхронную операцию. После `await` получаешь значение типа `T`. Знак `?` допускает отсутствие значения. Токен `ct` позволяет прервать ожидание. Если запрос уже ушёл, прерывание клиента само по себе не откатывает работу движка.

**[src/Camunda.Api/ProcessState.cs, 7–52](src/Camunda.Api/ProcessState.cs#L7)**. Здесь описаны объекты для обмена данными. Их создаёт библиотека, читают GUI, CLI и обработчик сценариев. Покажи `ProcessAction` на строках 22–25 и последний блок `ProcessState` на строках 38–52.

- `ProcessState` — результат наблюдения одного экземпляра. У активного процесса заполнены `Instance` и дерево активностей. У завершённого есть `History`.
- `ProcessActor` — сведения об исполнителе и подтверждённой блокировке. Сами права задаются в Camunda.
- `ProcessAction` — предложение с типом операции и точными идентификаторами цели. `CandidateActions` — список этих предложений на момент чтения.
- `ActionResult` — ответ на попытку действия. В нём есть исходное действие, результат, при необходимости HTTP-статус, ошибка или подтверждение блокировки.

**[src/Camunda.Api/Models.cs, 7–96](src/Camunda.Api/Models.cs#L7)**. Общие типы для методов обеих версий интерфейса. Покажи `Variable.Boolean` на строке 14 и `ExternalTask` на строках 69–82. Строка «false» и логическое значение false имеют разные типы. `Variable` хранит тип, JSON-значение и при необходимости метаданные. Задачи содержат данные о приостановке, назначении или сроке блокировки.

### Как читается модель

**[src/Camunda.Api/CamundaClient.Queries.cs, 5–38](src/Camunda.Api/CamundaClient.Queries.cs#L5)**. Здесь реализованы запросы деталей по ID. `GetVersionsAsync` получает ключ, tenant и границы страницы и возвращает версии от новой к старой. По умолчанию выбираются определения без tenant. `GetTaskAsync` и `GetExternalTaskAsync` возвращают отдельные задачи. `GetVariableAsync` возвращает значение по имени, `GetVariableDataAsync` — байты файла. Покажи строки 16–20. Так `Scenario.RunAsync` загружает модель для проверки конечных событий.

```csharp
var definition = await GetDefinitionAsync(definitionId, ct);
var xml = await GetBpmnAsync(definitionId, ct);
return BpmnModel.Parse(xml.Bpmn20Xml, definition.Key);
```

**[src/Camunda.Api/BpmnModel.cs, 9–64](src/Camunda.Api/BpmnModel.cs#L9)**. `Parse` принимает XML и ключ процесса. Это важно для файла с несколькими процессами. Возвращается `BpmnModel` со списком `BpmnElement`. Покажи строки 26–38. Для связи `sequenceFlow` доступны начало, конец и условие. Для узла доступны тип, имя, родитель и при наличии тема и поля. `ReadFields` используется редактором переменных GUI и терминала. Оно возвращает описания полей, варианты перечислений и ограничения. Значение `Required` отражает явно объявленное `required=true`. Правила внешней формы или бизнес-сервиса могут требовать дополнительных данных.

**[src/Camunda.Api/Pagination.cs, 4–19](src/Camunda.Api/Pagination.cs#L4)**. `ReadAllAsync` принимает функцию чтения страницы с аргументами «смещение» и «размер». Собирает список до первой неполной страницы. Используется при чтении задач, определений и истории. Покажи его на примере 101 задачи. Первая страница вернёт 100, вторая — ещё одну. Общий код перенесён из консольной части в библиотеку.

### Как работает GetStateAsync

**[src/Camunda.Api/CamundaClient.State.cs, 8–143](src/Camunda.Api/CamundaClient.State.cs#L8)**. Эту функцию вызывают все три клиента, а также сама библиотека перед записью.

1. Строки 12–26. По ID ищем работающий экземпляр. При ответе 404 проверяем историю. Для `Completed` нужны состояние `COMPLETED` и время конца. Для прерванного процесса предусмотрен `Terminated`. Неполное свидетельство даёт `Unknown`. Если история тоже отвечает 404, ошибка передаётся вызывающему коду.
2. Строки 54–71. `ReadRuntimeAsync` объединяет дерево активностей, задачи, подписки, инциденты, работы движка и дочерние экземпляры. При `includeDetails: true` добавляются модель и переменные. При `false` эти два поля остаются пустыми.
3. Строки 30–51. Повторно проверяем версию и паузу. В случае изменения версии или паузы и при исчезновении данных во время первого чтения предусмотрена ещё одна попытка чтения. Приостановленный процесс возвращается без кандидатов.
4. Строки 36–44. Наблюдаемые задачи, подписки, дочерние процессы, работа с заданным сроком или принимающая задача дают `Waiting`. Другая параллельная ветка при этом может двигаться. При отсутствии этих признаков работающая инстанция получает `Active`. Инциденты проверяются отдельно.
5. Строки 82–126. `Candidates` превращает наблюдаемые объекты в предложения для конкретного исполнителя. Покажи этот фрагмент из строк 40–44.

```csharp
return state with
{
    Status = waiting ? ProcessStatus.Waiting : ProcessStatus.Active,
    CandidateActions = Candidates(state, receive, actor).ToArray()
};
```

`with` создаёт копию записи с обновлёнными полями. Чтение состояния не вызывает выполнение процесса.

| Что увидела библиотека | Что может появиться в списке |
| --- | --- |
| Пользовательская задача без назначения или для указанного пользователя | `SubmitForm`, если задача активна и нет ожидающего делегирования |
| Свободная внешняя задача с доступными попытками | `LockExternal`. Для выполнения понадобится `WorkerId`. |
| Внешняя задача с подтверждённым собственным действующим захватом | `CompleteExternal` |
| Единственная видимая подписка на данное имя сообщения в экземпляре | `CorrelateMessage` |
| Подписка на сигнал для конкретной ветви | `SendSignal` |
| Принимающая задача без подписки на сообщение в этой ветви | `TriggerReceiveTask` |

Здесь шесть видов действий. Остальные операции библиотеки, например пауза, отмена, настройка повторов и миграция, вызываются отдельно. Внешняя программа обрабатывает лишь знакомые ей случаи. Кандидат не гарантирует, что запись будет разрешена.

### Как работает ExecuteActionAsync

**[src/Camunda.Api/CamundaClient.Actions.cs, 7–135](src/Camunda.Api/CamundaClient.Actions.cs#L7)**. На вход подаются выбранное предложение, значения, сведения об исполнителе, длительность блокировки в миллисекундах и токен. Результат — `ActionResult`.

- Строки 11–29. Проверяются аргументы, затем заново запрашивается состояние. Предложения — записи C#, поэтому сравниваются их поля. При изменении цели, версии, назначения или блокировки старое предложение может исчезнуть.
- Строки 33–56. По `Kind` выбирается соответствующая операция библиотеки. Например, `SubmitForm` вызывает `SubmitTaskFormAsync`.
- Строки 58–76. Обрабатываются конфликт, отказ сервера и сбои связи. Вызов записи автоматически не повторяется.
- Строки 79–97. После захвата читается фактический владелец и срок блокировки. Строки 99–134 позволяют рабочему получить значения с учётом локальных переменных ветви.

**Что показать при вопросе о гонке.** Другой сотрудник мог взять задачу после первого чтения. Перед записью проверяется следующее условие, строки 28–29.

```csharp
if (!current.CandidateActions.Contains(action))
    return new(action, ActionOutcome.Stale, Error: "Akce už neodpovídá pozorovanému stavu.");
```

Между повторной проверкой и запросом всё ещё может пройти другое действие. Окончательный ответ даёт сервер.

| Исход | Как понимать и что делать |
| --- | --- |
| `Applied` | Движок подтвердил операцию. Снова запросить состояние, чтобы узнать следующий шаг. |
| `Stale` | Сведения устарели, цель исчезла или возник конфликт. Нужен свежий выбор. |
| `Rejected` | Запрос отклонён, например из-за прав. Проверить входные данные и ответ сервера. |
| `Unknown` | Запись могла состояться. Сначала проверить состояние и историю. |

Ошибки первоначального чтения могут выйти исключением. Ошибочные аргументы и отмена вызывающим кодом также могут привести к исключению. В демонстрации при неподтверждённой операции выполнение останавливается.

**Почему недостаточно имени работника.** После сообщения об ошибке у задачи может остаться прежний `WorkerId`, а время блокировки может означать ожидание повторной попытки. В [State.cs, 129–142](src/Camunda.Api/CamundaClient.State.cs#L129) сравниваются ID задачи, работник, число попыток и срок захвата с ранее полученным подтверждением. После `LockExternal` клиент сохраняет этот объект в `actor.LockedTask`. При нуле попыток автоматического захвата нет.

## Где находятся три клиента

### Обычное окно и терминал

- [Program.cs, 8–12](Program.cs#L8) — точка входа приложения. При запуске без аргументов открывается `DesktopApp`. В [Desktop/DesktopApp.cs, 64–85](Desktop/DesktopApp.cs#L64) метод `RunSessionAsync` получает от пользователя среду, создаёт клиент и передаёт его в `InteractiveConsole`. В [Console/CamundaConnections.cs, 7–26](Console/CamundaConnections.cs#L7) выбираются адрес и переменные окружения для подключения. Имя класса `InteractiveConsole` историческое. Он обслуживает также окно через объект `Terminal`.
- [Console/InteractiveConsole.Instance.cs, 11–27](Console/InteractiveConsole.Instance.cs#L11) — карточка принимает ID, вызывает `api.GetStateAsync` и выводит задачи и статус. На строке 87 кнопка паузы вызывает `SetSuspendedAsync`. На строке 137 раздел **Proměnné** отдельно читает значения активного процесса. [Console/InteractiveConsole.Tasks.cs, 7–75](Console/InteractiveConsole.Tasks.cs#L7) передаёт ручной ввод в методы работы с задачами.
- [Console/InteractiveConsole.cs, 269–322](Console/InteractiveConsole.cs#L269) — **Historie procesů**. Методы `HistoryListAsync` и `ShowHistoryAsync` читают историю процессов и выполненных активностей. Отсюда в окне появляются ID экземпляра, статус и список шагов. Поля завершённой формы этот экран не показывает.
- [Program.cs, 116 и 202–204](Program.cs#L202) — команда CLI `dotnet run -- sandbox state ID`. Вместо `ID` подставляют идентификатор из журнала. Этот дополнительный запрос нужен только для осмотра. Ответ — JSON без значений переменных и без личности исполнителя.

Сравни две строки из карточки GUI и CLI. В обеих используется общий API.

```csharp
var state = await api.GetStateAsync(id, includeDetails: false, ct: ct);
```

```csharp
Print(await api.GetStateAsync(Arg(1), includeDetails: false, ct: ct));
```

### Самостоятельное приложение

**[demo/ProcessClient/ProcessClient.csproj, 3–11](demo/ProcessClient/ProcessClient.csproj#L3)**. Это отдельный исполняемый проект .NET 10. У него одна проектная ссылка на библиотеку. Два файла BPMN копируются при сборке в каталог программы. Покажи строку 9.

```xml
<ProjectReference Include="../../src/Camunda.Api/Camunda.Api.csproj" />
```

**[demo/ProcessClient/Program.cs, 3–73](demo/ProcessClient/Program.cs#L3)**. Вход — имя варианта из командной строки или `all`. В строках 5–11 перечислены модели и ожидаемые результаты. В строках 20–35 настроены Ctrl+C, общий таймаут две минуты и подключение. Адрес по умолчанию — тестовая Camunda на 18080. Переопределение через `CAMUNDA_DEMO_URL`. Локальный порт 8080 отклоняется. Для настройки соединения вызывается фабрика библиотеки. Объект `HttpClient` освобождается через `using`.

Строки 36–57 показывают, как программа получает ID без участия человека. Клиент загружает файлы через `DeployResourcesAsync`, запоминает ID пакетов, получает определения, проверяет tenant и принадлежность к развёрнутому пакету. В начале каждого варианта запускает конкретную версию. Строки 55 и 57 содержат эти вызовы.

```csharp
var instance = await api.StartByDefinitionAsync(model.Id, businessKey: "DEMO-" + Guid.NewGuid().ToString("N"), ct: ct);
```

```csharp
var result = await scenario.RunAsync(api, instance, ct);
```

Итог программы — журнал и код выхода. 0 означает проверенный результат, 1 — ошибку или лимит, 2 — неверный аргумент, 3 — контролируемое ожидание или отсутствие обработчика, 130 — Ctrl+C. При остановке активный экземпляр можно найти по его ID.

**[demo/ProcessClient/Scenario.cs, 8–95](demo/ProcessClient/Scenario.cs#L8)**. Здесь находится цикл автоматического управления. Метод `RunAsync` принимает общее API, только что запущенный экземпляр и токен. Именно этот файл стоит дольше всего держать открытым на защите.

1. Строки 10–15. Создаётся ID обработчика. Один раз читается модель и выбираются ID конечных событий. Далее на каждой итерации запрашивается состояние того же экземпляра.
2. Строки 16–23. При завершении клиент ищет в истории действительно выполненные конечные события и сравнивает их с `ExpectedEnd`. Статус `COMPLETED` возможен и при отказе в заказе.
3. Строки 25–41. Проверяются инциденты, версия и предел в 32 операции. `FirstOrDefault` выбирает первое поддерживаемое предложение. Если клиент уже держит блокировку, он ищет завершение этой работы. При отсутствии подходящей операции программа останавливается.
4. Строки 43–48. Получаются входы, выполняется действие, в журнал попадает результат. В следующей итерации читается обновлённое состояние.
5. Строки 52–62. `Supports` получает предложение и возвращает `true` или `false`. Смотрит на ключ процесса, вид действия и ID активности либо тему или имя сообщения. Строки 64–94. `InputsAsync` создаёт словарь типизированных значений или возвращает `null`, когда шаг не требует дополнительных данных.

Покажи строки 33–34 и 43–44.

```csharp
var action = state.CandidateActions.FirstOrDefault(a => Supports(a) &&
    (actor.LockedTask is null || a.Kind == ActionKind.CompleteExternal));
```

```csharp
var inputs = await InputsAsync(api, action, actor, ct);
var result = await api.ExecuteActionAsync(action, inputs, actor, ct: ct);
```

**Что задано заранее.** Автор задаёт тестовые данные, известные обработчики и ожидаемый конец каждого варианта. Программа узнаёт текущие задачи и их порядок от движка. Например, в `existing` после `check_user` новых действий уже нет. В `new` появляется `create_account`. На репетиции во временной копии заказа ожидание сообщения перенесли перед формой. Тот же клиент сначала выполнил `CorrelateMessage`, затем `SubmitForm`. Так проверялась зависимость от фактического состояния.

## Полный путь операции на примере отклонённого заказа

Команда для отдельного показа на подготовленной тестовой Camunda — `dotnet run --project demo/ProcessClient -- reject`.

1. **Запуск.** В [Program.cs, 55–57](demo/ProcessClient/Program.cs#L55) `StartByDefinitionAsync` возвращает `ProcessInstance`. Его ID обозначает конкретный заказ.
2. **Обнаружение.** В [Scenario.cs, 15](demo/ProcessClient/Scenario.cs#L15) цикл получает `Waiting`. Внутри [State.cs, 63 и 87–93](src/Camunda.Api/CamundaClient.State.cs#L87) получена задача с ключом `review_order`, из неё сформировано предложение `SubmitForm`. `TargetId` содержит выданный Camunda ID задачи.
3. **Данные.** В [Scenario.cs, 58 и 78–79](demo/ProcessClient/Scenario.cs#L78) срабатывает обработчик заказа. Для варианта `reject` выражение `Name == "approve"` даёт false. В библиотеку передаётся словарь с `Variable.Boolean(false)`.
4. **Перепроверка и запись.** [Actions.cs, 23–37](src/Camunda.Api/CamundaClient.Actions.cs#L23) ещё раз получает доступные действия. Если цель совпадает, вызывается `SubmitTaskFormAsync` с ID задачи и значениями.
5. **HTTP внутри библиотеки.** В [CamundaClient.Operations.cs, 23–26](src/Camunda.Api/CamundaClient.Operations.cs#L23) строится запрос. В [CamundaClient.cs, 72–89](src/Camunda.Api/CamundaClient.cs#L72) библиотека создаёт JSON, отправляет запрос и проверяет код ответа. Для операций с данными есть перегрузка `SendAsync<T>` на строках 55–70, которая также читает тело ответа.

```csharp
SendAsync(HttpMethod.Post, $"task/{E(taskId)}/submit-form", new
{
    variables
}, ct);
```

6. **Решение движка.** В [order-approval.bpmn, 10–19](models/order-approval.bpmn#L10) у шлюза `approval_decision` задан основной переход по условию `approved == true` и выход по умолчанию `f_reject`. При false движок проходит к `order_rejected`.
7. **Возврат.** После успешной записи на [строке 56](src/Camunda.Api/CamundaClient.Actions.cs#L56) возвращается `ActionResult` с `Applied`. При следующем чтении библиотека переходит к истории и видит `Completed`. Клиент проверяет ID конца и печатает `COMPLETED | konec order_rejected`. Это два разных факта — успешная запись и ожидаемый итог процесса.

## Универсальность, ограничения и верификация

На вопрос «что нужно добавить для новой BPMN?» сначала уточни цель. Чтобы читать определения, дерево, задачи и историю, достаточно ID и прав доступа. Чтобы автоматически принять решение по кредиту, например, клиенту понадобится соответствующее правило и значения. Для поддерживаемых видов задач реализация библиотеки общая. При новом виде операции возможность её выполнения нужно оценивать отдельно.

Будущий верификатор может выполнить следующие шаги.

1. Загрузить точную версию через `GetModelAsync` и при необходимости XML через `GetBpmnAsync`. Построить граф по `SourceRef` и `TargetRef`, учесть условия и вложенность.
2. Сопоставить наблюдаемые `ActivityId` с графом. Сохранить конкретные ID посещений и ветвей. При смене версии загрузить актуальную модель.
3. На отдельном движке подать тестовые входы, наблюдать состояние и сравнить историю с проверяемым свойством. Например, в корректной регистрации `show_results` должно появиться только после завершения обеих параллельных работ.
4. Отделить результат наблюдения одного выполнения от доказательства для всех допустимых путей. Полноценное построение пространства состояний и доказательство свойств — задача будущей компоненты.

Ограничения, которые стоит назвать самому. Снимок складывается из нескольких HTTP-запросов. Короткий переход может произойти между ними. Доступ к истории и видимость задач зависят от движка и прав. Ожидание сообщения, таймера или чужой задачи допустимо по модели. Реестр пользователей, отправка почты, бизнес-БД и доставка в демонстрации имитируются.

### Как подтвердить ответ тестом

- [StateTests.cs](tests/Camunda.Api.Tests/StateTests.cs) проверяет выбор действий, повторный вход в шаг, смену версии, конфликт, отказ в доступе и потерю ответа на управляемых ответах HTTP.
- [Engine.Tests](tests/Engine.Tests/Program.cs) проверяет реальные блокировки, локальные переменные, состояния и несколько моделей на отдельных Camunda.
- [process_client.py](tests/process_client.py) запускает программу с закрытым стандартным вводом. Для проверки неизвестной задачи, цикла и таймера меняются только временные копии BPMN.
- [registration_regression.py](tests/registration_regression.py) проверяет возврат к форме и синхронизацию обеих ветвей. [run_all.py](tests/run_all.py) запускает весь набор командой `python3 tests/run_all.py` на временных движках.

## 25 вопросов преподавателя с ответами

### 1. Какова главная цель работы?

**RU.** Дать другой программе доступ к работающим процессам Camunda. Через мой API она может получить состояние, выполнить действие и проверить результат.

**CZ. Jaký je hlavní cíl práce?** Umožnit jiné aplikaci programový přístup k procesům běžícím v Camundě. Přes moje API může zjistit stav, provést akci a ověřit výsledek.

### 2. В чём твой собственный вклад?

**RU.** Я разработал библиотеку C#, которая объединяет данные движка, связывает задачи с элементами BPMN и предлагает возможные действия. Также я реализовал независимый клиент и тесты.

**CZ. V čem spočívá váš vlastní přínos?** Navrhl jsem a implementoval knihovnu v C#, která spojuje údaje z enginu, propojuje úlohy s prvky BPMN a nabízí možné akce. Vytvořil jsem také samostatného klienta a testy.

### 3. Чем твой API отличается от Camunda REST API?

**RU.** REST API движка принимает HTTP-запросы. Моя библиотека даёт типизированные методы C# и собирает несколько ответов в понятное состояние одного экземпляра.

**CZ. Jak se vaše API liší od REST API Camundy?** REST API enginu přijímá požadavky HTTP. Moje knihovna poskytuje typované metody v C# a skládá několik odpovědí do přehledu stavu jedné instance.

### 4. Почему библиотека считается API без собственного сервера?

**RU.** API определяет, как одна программа может использовать другой компонент. В .NET достаточно подключить библиотеку и вызывать её публичные методы.

**CZ. Proč je knihovna API i bez vlastního serveru?** API určuje, jak může program používat jinou komponentu. V prostředí .NET stačí přidat odkaz na knihovnu a volat její veřejné metody.

### 5. Как доказать независимость от GUI?

**RU.** Я закрываю окно и запускаю ProcessClient. У него собственная точка входа и единственная проектная ссылка на Camunda.Api. Затем показываю те же ID в истории.

**CZ. Jak prokážete nezávislost na grafickém rozhraní?** Zavřu okno a spustím ProcessClient. Má vlastní vstupní bod a odkazuje pouze na projekt Camunda.Api. Potom ukážu stejná ID v historii.

### 6. Где GUI и клиент вызывают один метод?

**RU.** В карточке экземпляра в `InteractiveConsole.Instance.cs` и в цикле `Scenario.RunAsync` вызывается `GetStateAsync`. GUI ждёт решения человека, клиент сам выбирает обработчик.

**CZ. Kde GUI a klient volají stejnou metodu?** Přehled instance v souboru `InteractiveConsole.Instance.cs` i smyčka `Scenario.RunAsync` volají `GetStateAsync`. V GUI rozhoduje člověk, klient vybírá obsluhu sám.

### 7. Зачем два интерфейса?

**RU.** `ICamundaClient` содержит исходные операции. `IProcessClient` наследует их и добавляет анализ модели, сводку и выполнение предложенных действий. Оба реализует один класс.

**CZ. Proč používáte dvě rozhraní?** Původní operace jsou v `ICamundaClient`. Rozhraní `IProcessClient` je dědí a přidává práci s modelem, souhrnný stav a provedení navržené akce. Obě rozhraní implementuje stejná třída.

### 8. Чем отличается определение от экземпляра?

**RU.** Определение задаёт модель конкретной версии. Экземпляр — отдельное выполнение этой версии со своими данными, задачами и историей.

**CZ. Jaký je rozdíl mezi definicí a instancí procesu?** Definice popisuje model v konkrétní verzi. Instance je jedno spuštění této verze s vlastními údaji, úlohami a historií.

### 9. Откуда берутся ID?

**RU.** После запуска Camunda возвращает ID экземпляра. Следующие запросы возвращают задачи, подписки и их ID. Клиент сам генерирует только служебные метки, например свой WorkerId.

**CZ. Odkud získáváte identifikátory?** Po spuštění vrátí Camunda ID instance. Další dotazy vracejí úlohy, odběry událostí a jejich ID. Klient si vytváří vlastní označení, například WorkerId.

### 10. Что делает GetStateAsync?

**RU.** По ID собирает дерево активностей, задачи, события, инциденты и другие данные. Определяет наблюдаемое состояние и формирует список возможных шагов. Для завершённой инстанции проверяет историю.

**CZ. Co dělá metoda GetStateAsync?** Podle ID načte strom aktivit, úlohy, události, incidenty a další údaje. Určí pozorovaný stav a sestaví seznam možných kroků. U ukončené instance ověří historii.

### 11. Можно ли считать снимок атомарным?

**RU.** Нет. Это несколько запросов. Библиотека повторно проверяет версию и паузу, но параллельная ветка всё равно может продвинуться между чтениями.

**CZ. Je snímek stavu atomický?** Ne. Vzniká z několika dotazů. Knihovna znovu ověří verzi a pozastavení, ale souběžná větev může mezi dotazy postoupit.

### 12. Что такое CandidateActions?

**RU.** Возможные действия, выведенные из наблюдаемого состояния. Каждое содержит вид операции и идентификаторы цели. При выполнении движок проверяет права и актуальность запроса.

**CZ. Co obsahuje CandidateActions?** Možné akce odvozené z pozorovaného stavu. Každá obsahuje druh operace a identifikátory cíle. Při provedení engine ověří oprávnění a platnost požadavku.

### 13. Что произойдёт, если задачу уже выполнили?

**RU.** Перед записью API снова читает состояние. Если предложения уже нет, вернёт `Stale`. Конфликт может также обнаружить сервер во время записи.

**CZ. Co se stane, když už někdo úlohu dokončil?** Před zápisem API znovu načte stav. Pokud původní akce chybí, vrátí `Stale`. Konflikt může zjistit také server při zápisu.

### 14. Где выбирается следующий шаг?

**RU.** Camunda активирует элементы по правилам модели. В `Scenario.cs` клиент применяет `Supports` к текущим предложениям и готовит входы через `InputsAsync`.

**CZ. Kde se vybírá další krok?** Camunda aktivuje prvky podle pravidel modelu. Klient v souboru `Scenario.cs` vybere podporovanou akci pomocí `Supports` a připraví vstupy přes `InputsAsync`.

### 15. Как показать, что последовательность не зашита в программе?

**RU.** Одни и те же обработчики получают разные следующие задачи при изменении входных данных. При отдельной проверке я переставил шаги во временной копии модели и клиент выполнил их в новом порядке.

**CZ. Jak doložíte, že pořadí kroků není pevně dané v programu?** Stejné obsluhy dostanou při změně vstupů jiné navazující úlohy. Při samostatném testu jsem změnil pořadí kroků v dočasné kopii modelu a klient je provedl v novém pořadí.

### 16. Что потребуется для другой модели?

**RU.** Существующие методы позволяют читать её структуру и состояние. Для автоматической обработки новых бизнес-задач разработчик добавит правила в клиент.

**CZ. Co bude potřeba pro jiný model?** Stávající metody umožní číst jeho strukturu a stav. Pro automatické zpracování nových obchodních úloh doplní vývojář pravidla do klienta.

### 17. Чем различаются User Task и External Task?

**RU.** Пользовательская задача обычно требует решения человека. В демо это решение моделирует клиент. Внешняя задача публикуется по теме, затем обработчик захватывает её и возвращает результат.

**CZ. Jak se liší uživatelská a externí úloha?** Uživatelská úloha obvykle vyžaduje rozhodnutí člověka. V ukázce ho simuluje klient. Externí úloha má téma, pracovník ji zamkne a předá výsledek.

### 18. Как обрабатывается конкуренция двух работников?

**RU.** Camunda управляет временной блокировкой задачи. API сверяет владельца, срок и число попыток с подтверждением захвата. Работник с устаревшими данными должен повторно запросить состояние.

**CZ. Jak řešíte souběh dvou pracovníků?** Camunda spravuje časově omezený zámek úlohy. API porovnává vlastníka, konec platnosti a počet pokusů s údaji při převzetí. Pracovník se zastaralými údaji musí znovu načíst stav.

### 19. Что происходит при ошибке внешней работы?

**RU.** Работник может вызвать `FailExternalTaskAsync`, передать причину, остаток попыток и задержку. При нуле попыток в проверенном сценарии появляется инцидент. Демо при инциденте останавливается.

**CZ. Co se stane při chybě externí práce?** Pracovník může zavolat `FailExternalTaskAsync` a předat příčinu, počet zbývajících pokusů a prodlevu. Při nule pokusů v ověřeném scénáři vznikne incident. Ukázkový klient se zastaví.

### 20. Почему нельзя автоматически повторить запись после таймаута?

**RU.** Сервер мог выполнить действие, а ответ потерялся. Результат может быть `Unknown`. Сначала нужно проверить состояние и историю.

**CZ. Proč po vypršení časového limitu automaticky neopakujete zápis?** Server mohl akci provést a odpověď se mohla ztratit. Výsledkem může být `Unknown`. Nejdříve je třeba ověřit stav a historii.

### 21. Как получить обязательные поля?

**RU.** Я читаю поля `camunda:formData`, их типы и ограничения из XML. Текущие значения запрашиваю через `GetTaskFormVariablesAsync`. Для внешней формы могут потребоваться дополнительные сведения.

**CZ. Jak zjistíte povinná pole?** Z XML načtu pole `camunda:formData`, jejich typy a omezení. Aktuální hodnoty získám přes `GetTaskFormVariablesAsync`. U externího formuláře mohou být potřeba další informace.

### 22. Что доказывает параллельная регистрация?

**RU.** После подтверждения одновременно видны `db_save` и `send_email`. Клиент завершает их по очереди. Тест проверяет, что после первой задачи итоговая форма ещё недоступна.

**CZ. Co ukazuje paralelní část registrace?** Po potvrzení jsou současně vidět `db_save` a `send_email`. Klient je dokončuje postupně. Test ověřuje, že po první úloze ještě není dostupný výsledný formulář.

### 23. Пустой список действий означает deadlock?

**RU.** Нет. Процесс может ждать таймер, сообщение, подчинённый процесс или другого работника. Для доказательства тупика нужно учитывать модель и допустимые внешние события.

**CZ. Znamená prázdný seznam akcí uváznutí procesu?** Ne. Proces může čekat na časovač, zprávu, podproces nebo jiného pracovníka. Důkaz uváznutí vyžaduje znalost modelu a možných vnějších událostí.

### 24. Как программа реагирует на неизвестный шаг или цикл?

**RU.** Если подходящего обработчика нет, клиент сообщает причину и выходит с кодом 3. На один экземпляр приходится максимум 32 операции. На весь запуск отведены две минуты.

**CZ. Jak program reaguje na neznámý krok nebo cyklus?** Pokud chybí vhodná obsluha, klient vypíše důvod a skončí s kódem 3. Pro jednu instanci platí mez 32 operací. Celý běh má časový limit dvě minuty.

### 25. Как верификатор сможет использовать твою работу?

**RU.** Он сможет загрузить граф модели, сопоставить узлы с активными шагами, подать тестовые значения и сравнить историю со свойствами модели. Моя работа предоставляет программный доступ. Доказательство свойств для всех путей потребует отдельного алгоритма.

**CZ. Jak může vaši práci využít verifikační komponenta?** Může načíst graf modelu, přiřadit aktivní kroky k uzlům, zadat testovací hodnoty a porovnat historii s požadovanými vlastnostmi. Moje práce poskytuje programový přístup. Důkaz vlastností pro všechny průchody vyžaduje samostatný algoritmus.
