# Testy skutečného enginu

Spouštějte pouze proti dvěma samostatným testovacím Camundám 7. Sada nasazuje jedinečné procesy, spouští instance, mění proměnné a úlohy, importuje mezi servery a publikuje novou verzi. Vlastní instance a nasazení nakonec uklidí. Obě adresy jsou povinné a musí se lišit.

```bash
AUDIT_SOURCE_URL=http://127.0.0.1:28080/engine-rest/ \
AUDIT_TARGET_URL=http://127.0.0.1:28081/engine-rest/ \
dotnet run --project tests/Engine.Tests
```

Sada obsahuje **74 kontrol**.

- Souhrnný stav, vazby na model, detaily úloh a proměnných, oddělení verzí podle tenantu a chybějící instance.
- Zastaralá akce po přiřazení, pozastavení nebo dokončení, cizí zámek, vyčerpané pokusy, prodleva po chybě a samostatné cíle paralelních větví.
- Zápis a čtení String, Boolean, Integer, Long, Double, null, Date, JSON, serializovaného Object a souboru; metadata, obsah a odstranění proměnných.
- Spuštění konkrétní definice, pozastavení/obnovení, převzetí/uvolnění úlohy, formulářové proměnné, odeslání formuláře a historie procesu i aktivit.
- Odmítnutí odstranění nasazení s běžící instancí bez kaskádního mazání.
- Import, úprava, nasazení a spuštění na odděleném serveru; zdrojová definice a běžící instance zůstávají nezměněné. Publikace vytváří novou hlavní verzi bez migrace původní instance.
- Přenos celého balíčku BPMN/DMN/formulářů, zachování názvů, obsahu a tenantu.
- Signál pro jednu větev, přijímací úloha včetně paralelních větví, strom aktivit a mapování větví.
- Počet pokusů a ruční spuštění časovače; zamknutí externí úlohy, chyba, incident, opakování, načtení a obnova; zrušení procesu.

Regresní test přijímací úlohy odpovídá skutečnému REST API: `/execution` neposkytuje `activityId`; klient jej odvozuje z `executionIds` ve stromu aktivit.

Další sady jsou v `tests/Camunda.Api.Tests`, `tests/Desktop.Tests`, `tests/LiveMigration`, `tests/console_flow.py` a `tests/watch.py`. Testy neprokazují kompatibilitu s libovolným BPMN, vlastním Java kódem, externím pracovníkem nebo databázovou integrací. Sada nezastavuje ani neresetuje existující servery.
