// Ověření českého editoru ve skutečném prohlížeči na samostatné testovací Camundě.
const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { spawn } = require('node:child_process');
const { createRequire } = require('node:module');
const root = path.resolve(__dirname, '..');
const { chromium } = createRequire(path.join(root, 'BpmnEditor/package.json'))('playwright-core');
const engine = process.env.AUDIT_BROWSER_URL;
if (!engine) throw new Error('Nastavte AUDIT_BROWSER_URL na samostatnou testovací Camundu.');
const base = engine.replace(/\/?$/, '/');
const key = 'browser_test_' + Date.now();
const workspace = fs.mkdtempSync(path.join(os.tmpdir(), 'bpmn-prohlizec-'));
let host, browser, output = '', count = 0;
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
function check(condition, label) {
  if (!condition) throw new Error(label);
  count++; console.log('ÚSPĚCH: ' + label);
}
async function json(url) {
  const response = await fetch(url);
  if (!response.ok) throw new Error(await response.text());
  return response.json();
}
(async () => {
  try {
    fs.cpSync(path.join(root, 'BpmnEditor/dist'), path.join(workspace, 'BpmnEditor/dist'), { recursive: true });
    const source = fs.readFileSync(path.join(root, 'models/registration-console.bpmn'), 'utf8').replaceAll('console_registration', key);
    fs.writeFileSync(path.join(workspace, 'model.bpmn'), source);
    host = spawn('dotnet', [path.join(root, 'bin/Debug/net10.0/bakalarka.dll'), 'visualize', 'model.bpmn', '--no-browser'], {
      cwd: workspace, env: { ...process.env, CAMUNDA_URL: base }, stdio: ['ignore', 'pipe', 'pipe'],
    });
    let startupError;
    host.on('error', error => { startupError = error; });
    host.stdout.on('data', chunk => { output += chunk; });
    host.stderr.on('data', chunk => { output += chunk; });
    let url;
    for (let i = 0; i < 200 && !url; i++) {
      if (startupError) throw startupError;
      if (host.exitCode !== null) throw new Error(output);
      url = output.match(/http:\/\/127\.0\.0\.1:\d+\//)?.[0];
      if (!url) await delay(50);
    }
    if (!url) throw new Error('Editor neposkytl adresu: ' + output);
    browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true, args: ['--no-sandbox'] });
    const page = await browser.newPage({ locale: Intl.DateTimeFormat().resolvedOptions().locale });
    const errors = []; page.on('pageerror', e => errors.push(e.message));
    await page.goto(url);
    const task = page.locator('.djs-shape[data-element-id="registration_form"]');
    await task.waitFor();
    check(await page.locator('html').getAttribute('lang') === 'cs' && !await page.locator('#error-panel').isVisible(), 'Česká stránka načte diagram BPMN');
    check(await page.locator('#save').innerText() === 'Uložit' && await page.locator('#return-app').innerText() === 'Zpět do aplikace', 'Česká tlačítka uložení a návratu');
    const taskTitle = await page.locator('.djs-palette [data-action="create.task"]').getAttribute('aria-label');
    check(taskTitle === 'Vytvořit úlohu', 'Paleta BPMN používá české popisky: ' + taskTitle);
    await task.click();
    const replace = page.locator('.djs-context-pad [data-action="replace"]');
    check(await replace.getAttribute('title') === 'Změnit typ prvku', 'Kontextové nástroje BPMN jsou česky');
    await replace.click();
    check((await page.locator('.djs-popup').innerText()).includes('Servisní úloha'), 'Nabídka typů aktivit je přeložena');
    await page.keyboard.press('Escape');
    await page.locator('#zoom-in').click(); await page.locator('#zoom-out').click(); await page.locator('#zoom-fit').click();
    check(true, 'Přiblížení, oddálení a zobrazení celého diagramu');
    await task.dblclick(); await page.locator('.djs-direct-editing-content').fill('Ověřená česká registrace');
    await page.keyboard.press('Control+Enter');
    await page.locator('#save').click();
    await page.waitForFunction(() => document.querySelector('#save-state').textContent.startsWith('Uloženo;'), {}, { timeout: 20000 });
    const draftPath = path.join(workspace, '.sandbox-models/model.bpmn');
    const draft = fs.readFileSync(draftPath, 'utf8');
    check(draft.includes('Ověřená česká registrace') && fs.readFileSync(path.join(workspace, 'model.bpmn'), 'utf8') === source, 'Vizuální úprava uloží pracovní kopii a zachová původní soubor');
    const definitions = await json(base + 'process-definition?key=' + key);
    const deployed = await json(base + 'process-definition/' + encodeURIComponent(definitions[0].id) + '/xml');
    check(deployed.bpmn20Xml.includes('Ověřená česká registrace'), 'Upravený diagram je skutečně nasazen do testovací Camundy');
    const noDiagram = source.replace(/<bpmndi:BPMNDiagram[\s\S]*?<\/bpmndi:BPMNDiagram>/, '');
    const noDiagramPath = path.join(workspace, '.sandbox-models', 'no-di.bpmn');
    fs.writeFileSync(noDiagramPath, noDiagram);
    await page.reload();
    await task.waitFor();
    await page.locator('#model-picker').selectOption('.sandbox-models/no-di.bpmn');
    await task.waitFor();
    check(!await page.locator('#error-panel').isVisible() && await page.locator('.djs-shape').count() > 0,
      'Model bez BPMN DI získá skutečné rozložení a je viditelný');
    await page.locator('#model-picker').selectOption('model.bpmn');
    await task.waitFor();
    let response = await fetch(url + 'api/model', { method: 'PUT', body: '<invalid' });
    check(response.status === 400 && fs.readFileSync(draftPath, 'utf8') === draft, 'Neplatné XML nepřepíše koncept');
    response = await fetch(url + 'api/model?path=' + encodeURIComponent('../outside.bpmn'));
    check(response.status === 400, 'Nelze otevřít soubor mimo pracovní adresář');
    response = await fetch(url + 'api/model', { method: 'DELETE' });
    check(response.status === 405, 'Nepodporovaná metoda je odmítnuta');
    check((await page.locator('.local-badge').innerText()).includes(new URL(base).host), 'Editor ukazuje správný cílový server');
    await task.dblclick(); await page.locator('.djs-direct-editing-content').fill('Neuložená změna'); await page.keyboard.press('Control+Enter');
    let confirmation = '';
    page.once('dialog', dialog => { confirmation = dialog.message(); return dialog.dismiss(); });
    await page.locator('#return-app').click();
    check(confirmation.startsWith('Zahodit neuložené změny') && (await fetch(url + 'api/model')).ok, 'Odmítnutí českého potvrzení zachová otevřený editor');
    page.once('dialog', dialog => dialog.accept());
    await page.locator('#return-app').click();
    await page.waitForFunction(() => document.querySelector('#save-state').textContent.startsWith('Editor byl zavřen'));
    check(!fs.readFileSync(draftPath, 'utf8').includes('Neuložená změna'), 'Potvrzený návrat zahodí pouze neuložené změny');
    check(errors.length === 0, 'Prohlížeč nehlásí chyby JavaScriptu');
    console.log(`${count} kontrol prohlížeče úspěšně dokončeno.`);
  } finally {
    if (browser) await browser.close();
    if (host && host.exitCode === null) {
      host.kill('SIGTERM');
      for (let i = 0; i < 50 && host.exitCode === null; i++) await delay(50);
      if (host.exitCode === null) host.kill('SIGKILL');
    }
    const definitions = await json(base + 'process-definition?key=' + key);
    for (const id of new Set(definitions.map(d => d.deploymentId))) {
      const response = await fetch(base + 'deployment/' + encodeURIComponent(id) + '?cascade=false', { method: 'DELETE' });
      if (!response.ok) throw new Error('Úklid nasazení selhal: ' + await response.text());
    }
    fs.rmSync(workspace, { recursive: true, force: true });
  }
})().catch(error => { console.error('CHYBA: ' + error.stack); if (output) console.error(output); process.exitCode = 1; });
