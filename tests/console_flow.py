"""Test konzole na skutečné Camundě. Vytváří vlastní instance a uklízí nedokončené běhy.
Použití: CAMUNDA_URL=... python3 tests/console_flow.py; samostatný server s ukázkou Invoice.
"""
import json
import os
from pathlib import Path
import subprocess
import urllib.request
import urllib.parse
import uuid

root = Path(__file__).resolve().parents[1]
base = os.environ.get('CAMUNDA_URL', 'http://localhost:18080/engine-rest/').rstrip('/') + '/'
env = {**os.environ, 'CAMUNDA_URL': base}
labels = []

def get(path):
    return json.load(urllib.request.urlopen(base + path, timeout=10))

def cli(args, lines=None):
    result = subprocess.run(['dotnet', str(root / 'bin/Debug/net10.0/bakalarka.dll'), *args],
                            input=lines, capture_output=True, text=True, env=env, cwd=root, timeout=40)
    if result.returncode != 0 or '  ! ' in result.stdout:
        raise AssertionError(result.stdout + result.stderr)
    return result.stdout

def start(key, variables=None):
    definitions = sorted(get('process-definition'), key=lambda d: (d['key'].casefold(), -d['version']))
    number = next(i+1 for i, d in enumerate(definitions) if d['key'] == key)
    label = 'console-test-' + uuid.uuid4().hex
    labels.append(label)
    # Hlavni menu / definice / spusteni / oznaceni / znama pole / zadani dalsich promennych.
    return label, ['1', str(number), '1', label, *(variables or []), '']

def assert_completed(label):
    rows = get('history/process-instance?processInstanceBusinessKey=' + urllib.parse.quote(label))
    assert len(rows) == 1 and rows[0]['state'] == 'COMPLETED', rows
    return rows[0]

try:
    cli(['deploy', 'models/registration-console.bpmn'])
    cli(['deploy', 'models/order-approval.bpmn'])
    label, lines = start('console_registration')
    lines += ['1','1','2','']  # úlohy / první / převzít / demo
    lines += ['1','1','3']     # uvolnit
    lines += ['1','1','1','Testovací student','IT','true','']  # odeslat formulář
    lines += ['2','1','1','']  # externí úloha / dokončit / bez proměnných
    lines += ['3','1','']      # přímé potvrzení zprávou
    lines += ['','0']         # dokončená historie / konec
    output = cli(['menu'], '\n'.join(lines) + '\n')
    assert 'Úloha převzata' in output and 'Úloha uvolněna' in output
    assert 'Žádné e-maily nebyly odeslány' in output
    assert_completed(label)
    print('ÚSPĚCH: registrace v konzoli, formulář, převzetí a uvolnění, přesný externí zámek, zpráva a dokončení')

    label, lines = start('order_approval')
    lines += ['1','1','1','false','','','0']
    cli(['menu'], '\n'.join(lines) + '\n')
    assert_completed(label)
    print('ÚSPĚCH: objednávka zamítnuta typovaným logickým vstupem')

    label, lines = start('invoice', ['Ukázkový dodavatel','100','INV-CONSOLE','Misc',''])
    lines += ['1','1','1','true','']  # schválit fakturu
    lines += ['1','1','1','']         # připravit bankovní převod
    lines += ['0','0']               # návrat do nabídky během asynchronní archivace
    cli(['menu'], '\n'.join(lines) + '\n')
    import time
    for _ in range(30):
        rows = get('history/process-instance?processInstanceBusinessKey=' + label)
        if rows[0]['state'] == 'COMPLETED': break
        time.sleep(.2)
    assert_completed(label)
    print('ÚSPĚCH: standardní faktura spuštěna a schválena z konzole; archivace enginu dokončena')

    label, lines = start('invoice', ['Ukázkový dodavatel','100','INV-REVIEW','Misc',''])
    lines += ['1','1','1','false','']  # zamítnutí volá ReviewInvoice
    lines += ['7','1']               # otevřít podproces ve stejné konzoli
    lines += ['1','1','1','demo','']  # přiřadit kontrolora
    lines += ['1','1','1','true','','']  # upřesnit; historie podprocesu
    lines += ['1','1','1','true','']  # rodič: schválit upřesněnou fakturu
    lines += ['1','1','1','']        # připravit bankovní převod
    lines += ['0','0']
    cli(['menu'], '\n'.join(lines) + '\n')
    for _ in range(30):
        rows = get('history/process-instance?processInstanceBusinessKey=' + label)
        if rows[0]['state'] == 'COMPLETED': break
        time.sleep(.2)
    assert_completed(label)
    print('ÚSPĚCH: zamítnutí faktury otevře podproces ReviewInvoice; upřesnění vrátí řízení rodiči a proces dokončí')

    label, lines = start('ReviewInvoice')
    lines += ['1','1','1','demo','']  # přiřadit kontrolora
    lines += ['1','1','1','true','','','0']  # upřesnit, dokončená historie, konec
    cli(['menu'], '\n'.join(lines) + '\n')
    assert_completed(label)
    print('ÚSPĚCH: přiřazení a upřesnění standardního ReviewInvoice z konzole')
finally:
    for label in labels:
        for process in get('process-instance?businessKey=' + urllib.parse.quote(label)):
            req = urllib.request.Request(base + 'process-instance/' + process['id'] + '?deleteReason=console-test-cleanup', method='DELETE')
            urllib.request.urlopen(req, timeout=10).close()
