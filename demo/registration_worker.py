"""Dokončí jednu simulovanou externí úlohu vybrané testovací registrace."""
import argparse
import json
from pathlib import Path
import subprocess
import tempfile
import uuid

TOPICS = ('check_user', 'create_account', 'db_save', 'send_email')
EXISTING_USER = 'existing@example.invalid'
ROOT = Path(__file__).resolve().parents[1]


def cli(*args):
    result = subprocess.run(
        ['dotnet', 'run', '--no-build', '--', *args],
        cwd=ROOT, check=True, text=True, stdout=subprocess.PIPE,
    )
    return json.loads(result.stdout)


def complete(instance_id, topic):
    instance = cli('instance', instance_id)
    if not (instance.get('businessKey') or '').startswith('DEMO-'):
        raise ValueError('Business key instance musí začínat na DEMO-.')
    definitions = cli('definitions')
    if not any(d['id'] == instance['definitionId'] and d['key'] == 'prace_1' for d in definitions):
        raise ValueError('Vyberte testovací instanci procesu prace_1.')
    worker = 'demo-registration-' + uuid.uuid4().hex
    tasks = cli('fetch', topic, worker, instance_id, '1')
    if len(tasks) != 1 or tasks[0]['processInstanceId'] != instance_id:
        raise ValueError('Vybraná instance nemá pro toto téma žádnou dostupnou úlohu.')
    task = tasks[0]
    outputs = {}
    if topic == 'check_user':
        email = (task['variables'].get('userEmail', {}).get('value') or '').strip().casefold()
        outputs['userExists'] = {'type': 'Boolean', 'value': email == EXISTING_USER}
    with tempfile.TemporaryDirectory(prefix='registration-demo-') as folder:
        variables = Path(folder) / 'outputs.json'
        variables.write_text(json.dumps(outputs), encoding='utf-8')
        cli('external-complete', task['id'], worker, str(variables))
    print(f'{topic}: simulace pro instanci {instance_id} dokončena')
    return outputs


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('instance_id')
    parser.add_argument('topic', choices=TOPICS)
    args = parser.parse_args()
    try:
        complete(args.instance_id, args.topic)
    except (ValueError, subprocess.CalledProcessError) as error:
        parser.exit(1, f'{error}\n')
