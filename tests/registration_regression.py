"""Ověření validace registrace a synchronizace paralelních větví na testovací Camundě."""
import json as json_module
import os
from pathlib import Path
import uuid
import urllib.request
import urllib.parse

base = os.environ['AUDIT_REGISTRATION_URL'].rstrip('/') + '/'
key = 'qa_registration_' + uuid.uuid4().hex
root = Path(__file__).resolve().parents[1]
xml = (root / 'models/prace_1.bpmn').read_text().replace('prace_1', key)

def call(method, path, *, json=None, params=None, data=None, files=None):
    url = base + path
    if params:
        url += '?' + urllib.parse.urlencode(params)
    headers = {}
    body = None
    if json is not None:
        body = json_module.dumps(json).encode()
        headers['Content-Type'] = 'application/json'
    if files:
        boundary = 'qa-' + uuid.uuid4().hex
        parts = []
        for name, value in (data or {}).items():
            parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"\r\n\r\n{value}\r\n'.encode())
        for name, (filename, content) in files.items():
            parts.append(f'--{boundary}\r\nContent-Disposition: form-data; name="{name}"; filename="{filename}"\r\nContent-Type: application/xml\r\n\r\n'.encode() + content + b'\r\n')
        body = b''.join(parts) + f'--{boundary}--\r\n'.encode()
        headers['Content-Type'] = 'multipart/form-data; boundary=' + boundary
    request = urllib.request.Request(url, data=body, headers=headers, method=method)
    with urllib.request.urlopen(request, timeout=15) as response:
        content = response.read()
        return json_module.loads(content) if content else None

def values(**items):
    return {k: {'value': v, 'type': 'Boolean' if isinstance(v, bool) else 'Date' if k == 'birthDate' else 'String'} for k, v in items.items()}

def start():
    return call('POST', 'process-definition/key/' + key + '/start', json={})['id']

def task_form(instance, valid):
    task = call('GET', 'task', params={'processInstanceId': instance})[0]
    call('POST', 'task/' + task['id'] + '/submit-form', json={'variables': values(userFName='Test' if valid else '99', userRName='Audit', userEmail='qa@example.invalid' if valid else 'bad', userPassword='Synthetic123', birthDate='2001-02-03T00:00:00.000+0000')})

def external(instance, topic, **outputs):
    tasks = call('GET', 'external-task', params={'processInstanceId': instance, 'topicName': topic})
    assert len(tasks) == 1, tasks
    task = tasks[0]['id']
    call('POST', 'external-task/' + task + '/lock', json={'workerId': key, 'lockDuration': 30000})
    call('POST', 'external-task/' + task + '/complete', json={'workerId': key, 'variables': values(**outputs)})

deployment = call('POST', 'deployment/create', data={'deployment-name': key}, files={'file': ('registration.bpmn', xml.encode())})['id']
try:
    for valid in (False, True):
        instance = start()
        task_form(instance, valid)
        external(instance, 'check_user', userExists=False)
        external(instance, 'create_account')
        variables = call('GET', 'process-instance/' + instance + '/variables')
        assert variables['isValidRegistration']['value'] is valid
        if not valid:
            errors = variables['validationErrors']['value']
            assert 'Jméno smí obsahovat' in errors and 'Zadejte platnou e-mailovou adresu.' in errors
            assert call('GET', 'task', params={'processInstanceId': instance})[0]['taskDefinitionKey'] == 'reg'
            print('ÚSPĚCH: Neplatná registrace se vrátí do formuláře s chybami.')
            continue
        call('POST', 'message', json={'messageName': 'approve_user', 'processInstanceId': instance})
        tasks = call('GET', 'external-task', params={'processInstanceId': instance})
        assert {t['topicName'] for t in tasks} == {'db_save', 'send_email'}
        external(instance, 'db_save')
        assert not call('GET', 'task', params={'processInstanceId': instance})
        external(instance, 'send_email')
        result = call('GET', 'task', params={'processInstanceId': instance})[0]
        assert result['taskDefinitionKey'] == 'show_results'
        call('POST', 'task/' + result['id'] + '/complete', json={})
        assert call('GET', 'history/process-instance/' + instance)['state'] == 'COMPLETED'
        print('ÚSPĚCH: Proces sám ověří platnou registraci.')
        print('ÚSPĚCH: Výsledek se zobrazí až po dokončení obou větví.')
finally:
    for instance in call('GET', 'process-instance', params={'processDefinitionKey': key}):
        call('DELETE', 'process-instance/' + instance['id'])
    call('DELETE', 'deployment/' + deployment, params={'cascade': 'false'})
