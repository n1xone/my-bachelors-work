"""Spustí všechny regresní sady na dvou dočasných Camundách; uživatelské servery nemění."""
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import time
import urllib.request
import uuid

root = Path(__file__).resolve().parents[1]
run_id = uuid.uuid4().hex[:12]
results = root / '.test-results' / run_id
results.mkdir(parents=True)
containers = []
summary = []
env = dict(os.environ)
env['DOTNET_CLI_UI_LANGUAGE'] = 'cs-CZ'
for name in ['CAMUNDA_USERNAME', 'CAMUNDA_PASSWORD', 'CAMUNDA_SANDBOX_USERNAME', 'CAMUNDA_SANDBOX_PASSWORD',
             'CAMUNDA_DEMO_USERNAME', 'CAMUNDA_DEMO_PASSWORD',
             'AUDIT_DESKTOP_URL', 'AUDIT_SOURCE_URL', 'AUDIT_TARGET_URL', 'AUDIT_BROWSER_URL']:
    env.pop(name, None)


def run(label, command, extra=None, cwd=root):
    print('SPUŠTĚNO: ' + label, flush=True)
    log = results / (label + '.log')
    started = time.monotonic()
    with log.open('w') as output:
        try:
            completed = subprocess.run(command, cwd=cwd, env={**env, **(extra or {})}, stdout=output,
                                       stderr=subprocess.STDOUT, text=True, timeout=600)
            code = completed.returncode
        except subprocess.TimeoutExpired:
            code = 124
    summary.append({'sada': label, 'navratovy_kod': code, 'sekundy': round(time.monotonic() - started, 2), 'protokol': str(log.relative_to(root))})
    if code:
        raise RuntimeError(f'Sada {label} selhala (kód {code}). Protokol: {log}')
    print('ÚSPĚCH: ' + label, flush=True)


def engine(name, examples):
    container = f'bakalarka-test-{run_id}-{name}'
    containers.append(container)
    command = ['docker', 'run', '-d', '--name', container, '-p', '127.0.0.1::8080',
               os.environ.get('CAMUNDA_TEST_IMAGE', 'camunda/camunda-bpm-platform:run-latest')]
    if not examples:
        command += ['./camunda.sh', '--webapps', '--rest']
    subprocess.run(command, check=True, stdout=subprocess.DEVNULL, timeout=180)
    binding = subprocess.check_output(['docker', 'port', container, '8080/tcp'], text=True).strip().splitlines()[0]
    url = 'http://' + binding + '/engine-rest/'
    deadline = time.monotonic() + 120
    print('ČEKÁNÍ: ' + url, flush=True)
    while time.monotonic() < deadline:
        try:
            with urllib.request.urlopen(url + 'version', timeout=3) as response:
                version = json.load(response)['version']
                print(f'PŘIPRAVENO: Camunda {version} ({name})', flush=True)
                return url
        except (OSError, ValueError):
            time.sleep(1)
    raise RuntimeError('Testovací Camunda se nepřipravila: ' + container)


failed = False
try:
    browser = env.get('CHROMIUM_PATH') or shutil.which('chromium') or shutil.which('google-chrome')
    if not browser:
        raise RuntimeError('Chybí Chromium. Nastavte CHROMIUM_PATH na jeho spustitelný soubor.')
    env['CHROMIUM_PATH'] = browser
    run('instalace-editoru', ['npm', 'ci'], cwd=root / 'BpmnEditor')
    run('sestaveni-editoru', ['npm', 'run', 'build'], cwd=root / 'BpmnEditor')
    run('lokalizace', ['node', 'tests/localization.mjs'])
    run('sestaveni-debug', ['dotnet', 'build'])
    run('sestaveni-release', ['dotnet', 'build', '-c', 'Release'])
    run('sestaveni-klienta', ['dotnet', 'build', 'demo/ProcessClient'])
    run('api', ['dotnet', 'run', '--project', 'tests/Camunda.Api.Tests'])
    run('desktop', ['dotnet', 'run', '--project', 'tests/Desktop.Tests'])
    run('sledovani', [sys.executable, 'tests/watch.py'])
    source = engine('zdroj', examples=True)
    target = engine('cil', examples=False)
    run('konzole', [sys.executable, 'tests/console_flow.py'], {'CAMUNDA_URL': source})
    run('migrace', ['dotnet', 'run', '--project', 'tests/LiveMigration'], {'CAMUNDA_URL': source})
    run('engine', ['dotnet', 'run', '--project', 'tests/Engine.Tests'], {'AUDIT_SOURCE_URL': source, 'AUDIT_TARGET_URL': target})
    run('desktop-zive', ['dotnet', 'run', '--project', 'tests/Desktop.Tests'], {'AUDIT_DESKTOP_URL': source})
    run('prohlizec', ['node', 'tests/browser_flow.cjs'], {'AUDIT_BROWSER_URL': target})
    run('registrace-regrese', [sys.executable, 'tests/registration_regression.py'], {'AUDIT_REGISTRATION_URL': source})
    run('ukazky', ['dotnet', str(root / 'bin/Debug/net10.0/bakalarka.dll'), 'demo'], {'CAMUNDA_URL': source})
    run('externi-klient', [sys.executable, 'tests/process_client.py'], {'AUDIT_CLIENT_URL': target})
except (RuntimeError, OSError, subprocess.SubprocessError) as error:
    failed = True
    print('CHYBA: ' + str(error), file=sys.stderr, flush=True)
finally:
    for container in containers:
        with (results / (container + '.log')).open('w') as output:
            subprocess.run(['docker', 'logs', container], stdout=output, stderr=subprocess.STDOUT)
        subprocess.run(['docker', 'rm', '-f', '-v', container], stdout=subprocess.DEVNULL, check=True)
    (results / 'souhrn.json').write_text(json.dumps({'uspech': not failed, 'sady': summary}, ensure_ascii=False, indent=2) + '\n')
    print('PROTOKOLY: ' + str(results), flush=True)
sys.exit(1 if failed else 0)
