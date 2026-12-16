"""Černá skříňka externího klienta a příkazu state na dočasné Camundě z run_all.py."""
import json
import os
from pathlib import Path
import re
import shutil
import socket
import subprocess
import tempfile

root = Path(__file__).resolve().parents[1]
url = os.environ['AUDIT_CLIENT_URL']
client = root / 'demo/ProcessClient/bin/Debug/net10.0'
cli = root / 'bin/Debug/net10.0/bakalarka.dll'


def run(program, *args, expected=0, address=url):
    env = {**os.environ, 'CAMUNDA_DEMO_URL': address, 'CAMUNDA_URL': address}
    proc = subprocess.run(['dotnet', str(program), *args], env=env, stdin=subprocess.DEVNULL,
                          capture_output=True, text=True, timeout=150)
    if proc.returncode != expected:
        raise AssertionError(f'Kód {proc.returncode}, očekáván {expected}\n{proc.stdout}\n{proc.stderr}')
    return proc.stdout + proc.stderr


def instance(log):
    return re.search(r', instance (\S+)', log).group(1)


log = run(client / 'ProcessClient.dll', 'all')
print(log)
assert re.findall(r'Dokončeno \| koncová událost (\w+)', log) == ['end_create_reg', 'end_reg', 'order_completed', 'order_rejected']
assert 'Dokončit externí úlohu db_save' in log and 'Dokončit externí úlohu send_email' in log
assert 'Odeslat formulář reg' in log and 'Doručit zprávu approve_user' in log
assert 'userPassword' not in log and 'example.invalid' not in log
finished = json.loads(run(cli, 'state', instance(log)))
assert finished['status'] == 'Completed' and finished['candidateActions'] == []
print('ÚSPĚCH: čtyři koncové události a historie přes CLI bez interakce s GUI')

with socket.socket() as offline:
    offline.bind(('127.0.0.1', 0))
    address = f'http://127.0.0.1:{offline.getsockname()[1]}/engine-rest/'
    assert 'Testovací Camunda není dostupná' in run(client / 'ProcessClient.dll', 'new', address=address, expected=1)
    assert 'Spojení s Camundou se nezdařilo' in run(cli, 'definitions', address=address, expected=1)
assert 'Použití' in run(client / 'ProcessClient.dll', 'unknown', expected=2)
print('ÚSPĚCH: nedostupný server a neznámý scénář')

# Mění se pouze pracovní kopie modelu u dočasné kopie klienta.
with tempfile.TemporaryDirectory() as work:
    package = Path(work) / 'client'
    shutil.copytree(client, package)
    program = package / 'ProcessClient.dll'
    model = package / 'models/order-approval.bpmn'
    source = model.read_text()

    model.write_text(source.replace('review_order', 'other_task'))
    unknown = run(program, 'approve', expected=3)
    assert 'Chybí obsluha' in unknown
    state = json.loads(run(cli, 'state', instance(unknown)))
    assert state['status'] == 'Waiting' and state['candidateActions'][0]['activityId'] == 'other_task'
    assert state['variables'] is None
    print('ÚSPĚCH: neznámá úloha zůstává aktivní a její ID lze zjistit přes CLI')

    model.write_text(source.replace('targetRef="approval_decision"', 'targetRef="review_order"'))
    loop = run(program, 'reject', expected=1)
    assert 'limit 32 akcí' in loop and loop.count('→ provedeno') == 32
    print('ÚSPĚCH: cyklus má pevnou mez')

    model.write_text("""<definitions xmlns="http://www.omg.org/spec/BPMN/20100524/MODEL"
        xmlns:c="http://camunda.org/schema/1.0/bpmn" targetNamespace="test">
        <process id="order_approval" isExecutable="true" c:historyTimeToLive="1">
          <startEvent id="start"/><sequenceFlow id="f" sourceRef="start" targetRef="wait"/>
          <intermediateCatchEvent id="wait"><timerEventDefinition><timeDuration>P1D</timeDuration>
          </timerEventDefinition></intermediateCatchEvent>
        </process></definitions>""")
    waiting = run(program, 'approve', expected=3)
    assert 'Čekání bez dostupné akce' in waiting and '→ provedeno' not in waiting
    print('ÚSPĚCH: klient při čekání na časovač ukončí práci bez zásahu do procesu')
