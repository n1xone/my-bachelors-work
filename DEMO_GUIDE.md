# Демонстрация BPMN Studio за 10–15 минут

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
