# Regresní testy desktopu

```bash
dotnet run --project tests/Desktop.Tests
```

Avalonia Headless ověřuje skutečné ovládací prvky bez grafické relace a bez Camundy. **10 kontrol** zahrnuje směrování tlačítek, zadávání textu, maskování tokenu, zrušení zadávání a ukončení čekajícího vstupu. Počet zahrnuje kontroly dokončení asynchronních operací.

Pro přidání celého postupu proti samostatné testovací Camundě:

```bash
AUDIT_DESKTOP_URL=http://127.0.0.1:28080/engine-rest/ dotnet run --project tests/Desktop.Tests
```

Živý scénář provádí **10 kontrol**: zvolí hlavní prostředí tlačítky, spustí jedinečný proces, pozastaví a obnoví ho, otevře hostitele webového editoru, uloží novou definici přes HTTP, vyplní migrační údaje v hlavním okně, dokončí formulář úlohy, vrátí se a ukončí aplikaci. Ověřuje také návrat po chybě nedostupného enginu. Vlastní instance, definice a dočasný pracovní adresář uklidí.

Před živým testem sestavte editor pomocí `cd BpmnEditor && npm ci && npm run build`. Desktopový test volá HTTP rozhraní editoru; interakce v prohlížeči ověřuje samostatný test Chromium. Sada neautomatizuje systémový dialog výběru souboru ani neověřuje vykreslování na Windows/macOS.
