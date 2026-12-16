# Защита BPMN Studio за 8 минут

Цель показа — запустить четыре процесса без GUI, увидеть, как клиент принимает решения, и проверить результат в окне Avalonia. Все команды основного показа выполняются из корня проекта в одном терминале Bash. [Подробный разбор и 25 вопросов](DEFENSE_GUIDE_RU.md).

## Подготовка до встречи

Нужны .NET 10 SDK, запущенный Docker с Compose и графический сеанс. Заранее загрузите образ, соберите проекты и закройте окно приложения. Для показа API и истории редактор в браузере не требуется.

```bash
docker compose -f docker-compose.sandbox.yml pull
dotnet build
dotnet build demo/ProcessClient
```

Откройте в IDE четыре вкладки в порядке показа. Это [интерфейс](src/Camunda.Api/IProcessClient.cs#L36), [цикл программы](demo/ProcessClient/Scenario.cs#L15), [состояние](src/Camunda.Api/CamundaClient.State.cs#L30) и [действия](src/Camunda.Api/CamundaClient.Actions.cs#L23). Оставьте свободным порт 18080. Если он занят своей уже работающей песочницей, используйте её только при уверенности, что это тестовая среда. В журнале ориентируйтесь по ID текущего запуска.

## 0:00–1:00 · Архитектура и запуск движка

Покажите [схему](API.md). GUI, CLI и ProcessClient используют общую библиотеку. Человек выбирает действие в окне, а программа выбирает обработчик по данным движка. За переходы BPMN отвечает Camunda.

```bash
unset CAMUNDA_DEMO_URL
export COMPOSE_PROJECT_NAME=bakalarka-defense
docker compose -f docker-compose.sandbox.yml up -d
curl -fsS --retry 30 --retry-all-errors --retry-delay 2 http://127.0.0.1:18080/engine-rest/version
```

Имя Compose отделяет демонстрацию от обычного проекта. Дождитесь JSON с версией. На репетиции пришло `{"version":"7.24.0"}`. Если запрос так и не прошёл, посмотрите `docker compose -f docker-compose.sandbox.yml logs --tail 30`. Переходите к клиенту после успешного ответа.

## 1:00–3:00 · Запуск без GUI

Покажите [ProcessClient.csproj](demo/ProcessClient/ProcessClient.csproj). Единственная ссылка на другой проект ведёт к `Camunda.Api`. Запустите клиент при закрытом окне Avalonia.

```bash
dotnet run --project demo/ProcessClient -- all
```

Клиент сам разворачивает две модели в тестовом пространстве `api-demo`, выбирает версии и получает ID новых экземпляров. Оставьте журнал на экране. Если программа закончила работу быстро, прокрутите вывод к `[new]`.

- В строке `Waiting | SubmitForm reg` видна обнаруженная задача. Следующая строка с `Applied` подтверждает передачу формы движку.
- Покажите `LockExternal check_user` и затем `CompleteExternal check_user`. Только после получения блокировки клиент читает входные данные и возвращает `userExists`.
- Сравните `userExists=False` и `userExists=True`. Покажите, в какой ветке появилась задача `create_account`.
- После сообщения `approve_user` в одном наблюдении видны `db_save` и `send_email`. BPMN разрешает параллельную работу. Демо обрабатывает их по одной, каждый раз заново читая состояние. Реальные БД и почта здесь имитируются.

| Аргумент | Решение | Строка из истории |
| --- | --- | --- |
| `new` | Новая регистрация | `COMPLETED \| konec end_create_reg` |
| `existing` | Адрес уже известен | `COMPLETED \| konec end_reg` |
| `approve` | Заказ одобрен | `COMPLETED \| konec order_completed` |
| `reject` | Заказ отклонён | `COMPLETED \| konec order_rejected` |

В конце ожидается `Hotovo. Ověřených scénářů: 4.` Для короткого повтора замените `all` на `existing`. При каждом запуске создаются новые экземпляры.

## 3:00–5:00 · Подтверждение в GUI

```bash
dotnet run
```

1. Выберите **Testovací Camunda · bezpečné testování**. В верхней строке должен быть адрес `127.0.0.1:18080`. Если основной сервер выключен, при загрузке каталога возможна запись о его недоступности. Историю открывайте на тестовом сервере.
2. Нажмите **Historie procesů**. Найдите по ID из журнала две строки **BAKALARKA** и две **Schválení objednávky** со статусом **Dokončen**. Самые свежие записи идут первыми. Версия в чистой песочнице обычно v1.
3. Откройте экземпляр `[new]`. Сверьте ID и покажите **Save user to DB**, **Send confirmation email** и **Výsledek registrace**. При необходимости прокрутите правую панель. Нажмите **Pokračovat** и откройте `[existing]`. Обратите внимание, что эта ветка заканчивается сразу после проверки пользователя.
4. Если спросят о переменных, откройте **Modely procesů → Verze již nasazené v sandboxu → order_approval · tenant=api-demo → Spustit tuto verzi**. Задайте метку, нажмите **Pokračovat** и пропустите дополнительные переменные. В карточке выберите **Proměnné → Přidat proměnné**, введите `testAmount`, выберите **Integer**, введите `42`, пропустите следующую переменную. Снова откройте **Proměnné**. Завершите этот заказ через **Úlohy → Schválit objednávku → Vyplnit údaje a dokončit**, введите `ne`, пропустите дополнительную переменную. В истории завершённых процессов видны шаги и статусы. Текущие значения показывает карточка активного экземпляра.

## 5:00–7:00 · Исходный код

| Что открыть | Что объяснить |
| --- | --- |
| [IProcessClient.cs, 4 и 36–45](src/Camunda.Api/IProcessClient.cs#L36) | Публичный контракт расширяет прежние операции. На вход идут ID, сведения об исполнителе и данные, на выходе типизированные объекты. |
| [Scenario.cs, 15–48](demo/ProcessClient/Scenario.cs#L15) | Чтение состояния, выбор поддерживаемого действия, подготовка данных, исполнение, повторное чтение. В `Supports` и `InputsAsync` лежат правила примеров. |
| [CamundaClient.State.cs, 30–44 и 82–126](src/Camunda.Api/CamundaClient.State.cs#L30) | Метод собирает факты и отбирает кандидатов. При остановке процесса или чужой блокировке соответствующее действие отсутствует. |
| [CamundaClient.Actions.cs, 21–56](src/Camunda.Api/CamundaClient.Actions.cs#L21) | Перед записью проверяется свежий список. Если действие исчезло, возвращается `Stale`. Окончательное решение принимает движок. |
| [Карточка GUI, 11](Console/InteractiveConsole.Instance.cs#L11) и [CLI, 202–204](Program.cs#L202) | Оба вызывают тот же `GetStateAsync`. GUI показывает данные человеку, CLI сериализует их в JSON. |

## 7:00–8:00 · Верификация и заключение

Откройте [BpmnModel.cs, 15–39](src/Camunda.Api/BpmnModel.cs#L15). Покажите `SourceRef` и `TargetRef`. Будущая компонента может сопоставить граф версии с наблюдаемыми активностями и проверить ход тестового выполнения по истории. Отсутствие предложенного действия само по себе не доказывает тупик.

**Короткая речь на чешском**

> Cílem mé práce je umožnit programový přístup k procesům běžícím v Camundě. Vytvořil jsem knihovnu v C#, kterou používá grafická aplikace, příkazová řádka i samostatný klient. Teď spustím klienta se zavřeným grafickým rozhraním.
>
> Klient načte stav instance a podle nalezené úlohy vybere obsluhu. Tady vidíme dvě různé větve registrace. Klient vrátí výsledek kontroly uživatele a Camunda podle modelu rozhodne, kudy proces pokračuje. Stejný postup funguje i pro objednávky.
>
> V historii můžeme podle ID ověřit, že jde o stejné instance. Budoucí verifikační komponenta může načíst model, sledovat aktivní prvky a porovnávat skutečný průběh s očekávaným chováním.

Закройте окно через **Zpět k výběru Camundy → Zavřít aplikaci**. В том же терминале остановите созданную для показа песочницу.

```bash
docker compose -f docker-compose.sandbox.yml stop
unset COMPOSE_PROJECT_NAME
```

---

Следующее приложение описывает отдельный старый сценарий с основной Camunda и ручными шагами. Для восьмиминутного показа достаточно разделов выше.

## Расширенный ручной показ

Команды выполняются из корня проекта в Bash. Для работы нужны Docker, Docker Compose, .NET 10 SDK, Node.js с npm, Python 3 и графический сеанс с браузером.

## Перед показом

```bash
docker start camunda7
curl -fsS http://localhost:8080/engine-rest/version
npm --prefix BpmnEditor ci
npm --prefix BpmnEditor run build
dotnet build
dotnet run --no-build
```

Ответ REST содержит версию двигателя. Выберите **Hlavní Camunda · hlavní server**. Для регистрации актуальна **BAKALARKA | prace_1 | v18**. Для записи из редактора и миграции используйте отдельную среду на порту 18080. На основном сервере в ходе показа работайте с созданными вами экземплярами, помеченными business key с префиксом `DEMO-`.

## 0–3 минуты. Структура и запуск регистрации

В окне выберите **Modely procesů → BAKALARKA | prace_1 | v18 → Spustit tuto verzi**. Введите business key, например `DEMO-defense-01`. В поле добавления переменной нажмите **Pokračovat** без значения. В карточке процесса откройте **Úlohy → Fill registration form → Vyplnit údaje a dokončit**.

Заполните поля по порядку:

| Поле | Синтетическое значение |
|---|---|
| Name | Anna |
| Surname | Novak |
| Date of birth | 2001-02-03 |
| Email | anna@example.invalid |
| Password | DemoSynthetic123 |

Пропустите поле добавления ещё одной переменной. Скопируйте ID экземпляра из карточки. В терминале задайте `ID` равным этому UUID. Ниже `$ID` означает именно созданный для показа экземпляр.

## 3–8 минут. Задачи, ветвление и история

```bash
dotnet run --no-build -- external-tasks "$ID"
python3 demo/registration_worker.py "$ID" check_user
python3 demo/registration_worker.py "$ID" create_account
dotnet run --no-build -- subscriptions "$ID"
dotnet run --no-build -- message "$ID" approve_user
dotnet run --no-build -- external-tasks "$ID"
```

После `approve_user` ожидаются `db_save` и `send_email`. Завершите `db_save`, нажмите **Obnovit** и покажите, что итоговой пользовательской задачи ещё нет. Завершите `send_email` и обновите карточку.

```bash
python3 demo/registration_worker.py "$ID" db_save
dotnet run --no-build -- tasks "$ID"
python3 demo/registration_worker.py "$ID" send_email
curl -fsS "http://localhost:8080/engine-rest/task?processInstanceId=$ID"
```

Откройте **Proměnné** и найдите `resultMessage`. Затем откройте **Úlohy → Výsledek registrace → Vyplnit údaje a dokončit**, оставьте значения по умолчанию и завершите форму. В истории ожидаются `COMPLETED` и шаги обеих параллельных веток.

```bash
dotnet run --no-build -- history "$ID"
dotnet run --no-build -- activity-history "$ID"
```

Скажите, что обработчик имитирует вывод внешней работы. Для `check_user` его единственный демонстрационный адрес существующего пользователя — `existing@example.invalid`. Для `create_account`, `db_save` и `send_email` он передаёт Camunda подтверждение выполнения. Реальные записи в бизнес-БД и письма при этом отсутствуют.

## 8–12 минут. Редактор и API

Откройте второе окно терминала. Запустите песочницу и редактор.

```bash
docker compose -f docker-compose.sandbox.yml up -d
curl -fsS http://127.0.0.1:18080/engine-rest/version
dotnet run --no-build -- sandbox visualize models/order-approval.bpmn
```

Если песочница только запустилась, дождитесь ответа `version`. В редакторе проверьте адрес назначения **127.0.0.1:18080**, измените подпись задачи двойным кликом, подтвердите редактирование Ctrl+Enter и нажмите **Uložit**. **Zpět do aplikace** закрывает сеанс редактора. Покажите созданную версию заказа командой:

```bash
dotnet run --no-build -- sandbox definitions
```

Покажите на исходниках, что GUI и CLI вызывают общие операции в `Console/InteractiveConsole*.cs`, библиотека `src/Camunda.Api` формирует HTTP-запросы, а `BpmnEditorHost.cs` соединяет браузерную рабочую копию с операциями приложения. Сам движок хранит состояние, задачи и историю. Модель определяет переходы, а внешний обработчик возвращает результат работы. Начальная точка запуска находится в `Program.cs`, главное окно — в `Desktop/DesktopApp.cs`.

## Дополнительные сценарии

- **Валидация.** На новом экземпляре `DEMO-…` введите `99` вместо имени и `bad` вместо email. После `check_user` и `create_account` обновите карточку. Откроется новая форма регистрации. В **Proměnné → validationErrors** видны причины. Повторите форму с корректными полями.
- **Существующий пользователь.** В новой форме введите `existing@example.invalid`. Обработайте `check_user`. Camunda завершит ветку без создания аккаунта.
- **Быстрый таймер.** На созданной для показа регистрации, ожидающей заполнения формы, выберите **Joby / chyby →** строка таймера **→ Provést nyní (i časovač před jeho termínem)**. История экземпляра покажет `reg_error`. Этот способ исполняет job досрочно. Естественное срабатывание обоих таймеров проверяется отдельно.
- **Пауза и переменные.** На своём активном экземпляре переключите **Pozastavit / obnovit** дважды. В **Proměnné** добавьте `demoAmount` типа `Double` со значением `1,5`. После обновления значение равно `1.5`.
- **Инцидент и повтор.** В песочнице на внешней задаче выберите **Nahlásit chybu při zpracování**, задайте тестовое сообщение и ноль попыток. Затем выберите **Nastavit opakované pokusy**, установите 3 и завершите задачу. Инцидент исчезнет.
- **Миграция.** В тестовой Camunda запустите заказ до пользовательской задачи. Откройте эту версию в редакторе песочницы, измените подпись задачи, сохраните и вернитесь к экземпляру. ID экземпляра и ID текущей задачи должны сохраниться, версия определения увеличится. Подробные проверки несовместимых изменений, отката и восстановления выполняет изолированный `python3 tests/run_all.py`.
- **Другие модели.** `dotnet run --no-build -- sandbox demo` разворачивает и выполняет упрощённую регистрацию и заказ, включая ветки одобрения и отказа. Стандартные Invoice и ReviewInvoice доступны на основной Camunda. Для их сквозной проверки с Java-компонентами используется временный движок из `tests/run_all.py`.

## Завершение

В редакторе нажмите **Zpět do aplikace** и закройте вкладку. В Avalonia вернитесь к выбору среды и нажмите **Zavřít aplikaci**. В терминальной наблюдалке нажмите Ctrl+C. При необходимости остановите только запущенную для показа песочницу:

```bash
docker compose -f docker-compose.sandbox.yml stop
```

Основную Camunda для защиты оставьте запущенной. Команда `docker stop camunda7` нужна только тогда, когда работу с основной средой действительно требуется остановить.
