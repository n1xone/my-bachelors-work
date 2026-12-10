# Regresní testy živých migrací

```bash
CAMUNDA_URL=http://127.0.0.1:28080/engine-rest/ dotnet run --project tests/LiveMigration
```

Použijte samostatnou testovací Camundu 7. Bez proměnné `CAMUNDA_URL` se použije localhost:8080. Sada vytváří jedinečné modely a vlastní instance, volá skutečnou obsluhu uložení a nakonec uklidí své běhy a nasazení. Nespouštějte ji na serveru, kde nejsou testovací data povolena.

Sada má **174 kontrol**: 6 v základním scénáři, 164 v matici a 4 v dávkové části.

Pokrytí:

- Zachování ID instance, ID aktuálních úloh a dokončené historie.
- Doplnění povinných polí navštíveného formuláře, odstranění zastaralých běhových proměnných a zachování nesouvisejících dat.
- Skutečné provedení nové budoucí cesty a opakované uložení bez nové migrace.
- Změna pouze schématu, odložení budoucích formulářů, úprava aktuálního formuláře.
- Přeskočení nepovinného pole, opakované zadání prázdného povinného pole.
- Převod String na Long s chybným prvním vstupem, výčet povolených hodnot a číselné minimum.
- Přejmenování pole s výslovným zadáním nové hodnoty a odstraněním původní proměnné.
- Zrušení vstupu obnovující původní provádění a data; zachování původního pozastavení.
- Externí úlohy, časovače, odběry zpráv a paralelní podprocesy.
- Výslovné mapování přejmenované aktuální aktivity; odmítnutí nekompatibilní náhrady beze změny instance.
- Simulované odmítnutí migrace serverem, chyba odstranění po úspěšné migraci a ztracená úspěšná odpověď.
- Obnova rozpracované aktualizace novým objektem konzole bez restartu instance.
- Neplatné BPMN, instance z více verzí, smíšený stav pozastavení a oddělení stejného klíče podle tenantu.

Poruchové scénáře vkládají jednu definovanou chybu do HTTP komunikace se skutečným enginem. Nesimulují pád serveru nebo databáze. Ověřují obsluhu uložení, nikoli klikání v prohlížeči. Výsledek neprokazuje kompatibilitu libovolné změny BPMN, vlastních Java validátorů, externích HTML formulářů, všech vícenásobných aktivit ani obchodních služeb.

Záznam obnovy v `.sandbox-models/.live-updates/` obsahuje názvy proměnných, nikoli hodnoty. Testy chrání opravy nepovinných polí, kontroly výčtů a číselných mezí i opakovaného odstranění proměnných po úspěšné migraci.
