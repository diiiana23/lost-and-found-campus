#!/usr/bin/env python3
"""Teste HTTP locale, cu baza temporara. Nu acceseaza VM-ul sau Blob Storage.
Rulare din repository: python3 scripts/test-announcements.py
"""
import http.cookiejar
import json
import os
from pathlib import Path
import socket
import sqlite3
import subprocess
import tempfile
import time
import urllib.error
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / 'src/LostAndFound.Web'
PASSWORD = 'Local-test-only-123!'

class Client:
    def __init__(self, base):
        self.base = base
        self.opener = urllib.request.build_opener(
            urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))

    def request(self, path, method='GET', body=None, csrf=True):
        headers = {}
        if method != 'GET' and csrf:
            _, token = self.request('/api/auth/csrf')
            headers['X-CSRF-TOKEN'] = token['token']
        data = None
        if body is not None:
            data = json.dumps(body).encode()
            headers['Content-Type'] = 'application/json'
        request = urllib.request.Request(self.base + path, data=data,
                                         headers=headers, method=method)
        try:
            response = self.opener.open(request, timeout=5)
        except urllib.error.HTTPError as error:
            response = error
        raw = response.read()
        try:
            result = json.loads(raw)
        except (ValueError, UnicodeDecodeError):
            result = raw.decode(errors='replace')
        return response.code, result

    def expect(self, code, path, **kwargs):
        actual, body = self.request(path, **kwargs)
        assert actual == code, (path, code, actual, body)
        return body


def main():
    subprocess.run(['dotnet', 'build', str(PROJECT), '--no-restore'], check=True)
    with tempfile.TemporaryDirectory(prefix='lostfound-test-') as folder:
        db_path = str(Path(folder) / 'test.db')
        with sqlite3.connect(db_path) as db:
            for name in ('01-schema.sql', '02-seed.sql', '03-auth.sql'):
                db.executescript((ROOT / 'sql/sqlite' / name).read_text())
        with socket.socket() as sock:
            sock.bind(('127.0.0.1', 0))
            port = sock.getsockname()[1]
        base = f'http://127.0.0.1:{port}'
        env = dict(os.environ, ASPNETCORE_ENVIRONMENT='Development',
                   Database__Path=db_path, DataProtection__Path=str(Path(folder) / 'keys'))
        with open(Path(folder) / 'server.log', 'w+') as log:
            process = subprocess.Popen([
                'dotnet', str(PROJECT / 'bin/Debug/net10.0/LostAndFound.Web.dll'),
                '--urls', base, '--contentRoot', str(PROJECT)],
                env=env, stdout=log, stderr=subprocess.STDOUT)
            try:
                guest = Client(base)
                for _ in range(100):
                    if process.poll() is not None:
                        log.seek(0)
                        raise RuntimeError(log.read())
                    try:
                        if guest.request('/api/auth/csrf')[0] == 200:
                            break
                    except OSError:
                        pass
                    time.sleep(.1)
                else:
                    raise RuntimeError('Aplicatia nu a pornit.')
                guest.expect(401, '/api/announcements')
                clients = {}
                for name in ('owner', 'student', 'stranger', 'moderator'):
                    client = Client(base)
                    client.expect(201, '/api/auth/register', method='POST', body={
                        'displayName': name, 'email': name + '@example.test', 'password': PASSWORD})
                    if name == 'moderator':
                        with sqlite3.connect(db_path) as db:
                            db.execute("UPDATE Users SET Role='Moderator' WHERE Email=?", (name + '@example.test',))
                    client.expect(200, '/api/auth/login', method='POST', body={
                        'email': name + '@example.test', 'password': PASSWORD})
                    clients[name] = client
                owner, student, stranger, moderator = (clients[n] for n in ('owner', 'student', 'stranger', 'moderator'))
                payload = dict(title='Chei de test', description='Descriere de test', type='Found',
                               eventDate='2026-12-01', categoryId=1, locationId=1)
                student.expect(200, '/api/followed-locations', method='PUT', body={'locationIds': [1]})
                owner.expect(200, '/api/followed-locations', method='PUT', body={'locationIds': [1]})
                ann = owner.expect(201, '/api/announcements', method='POST', body=payload)['id']
                other = student.expect(201, '/api/announcements', method='POST', body=payload)['id']
                path = '/api/announcements/' + ann
                # Data publicarii este fixture determinista; data evenimentului difera intentionat.
                with sqlite3.connect(db_path) as db:
                    db.execute('UPDATE Announcements SET CreatedAtUtc=? WHERE AnnouncementId=?',
                               ('2026-12-21T23:59:59.999Z', ann))
                    db.execute('UPDATE Announcements SET CreatedAtUtc=? WHERE AnnouncementId=?',
                               ('2026-12-22T00:00:00.000Z', other))
                own = owner.expect(200, '/api/announcements?mine=true')['items']
                assert [a['id'] for a in own] == [ann]
                query = '/api/announcements?type=Found&categoryId=1&locationId=1&publishedFrom=2026-12-21&publishedTo=2026-12-21'
                items = student.expect(200, query)['items']
                assert [a['id'] for a in items] == [ann]
                student.expect(400, '/api/announcements?publishedFrom=2026-12-22&publishedTo=2026-12-21')
                student.expect(400, '/api/announcements?publishedFrom=2026-02-30')
                assert len(student.expect(200, '/api/announcements?publishedTo=9999-12-31')['items']) == 2
                # Cereri directe: modificarea altui autor si moderarea nu sunt permise.
                code, _ = student.request(path, method='PUT', body=payload)
                assert code in (403, 404, 409), code
                student.expect(403, path + '/hide', method='PUT', body={'reason': 'Nu sunt moderator'})
                owner.expect(400, path, method='PUT', body=payload, csrf=False)
                claim = student.expect(201, path + '/claims', method='POST', body={'details': 'Detalii private'})['id']
                assert stranger.expect(200, path + '/claims')['items'] == []
                assert owner.expect(200, path + '/claims')['items'][0]['details'] == 'Detalii private'
                assert moderator.expect(200, path + '/claims')['items'][0]['id'] == claim
                owner.expect(200, '/api/claims/' + claim + '/decision', method='PUT', body={'status': 'Accepted'})
                item = owner.expect(200, '/api/announcements?mine=true')['items'][0]
                assert item['hasAcceptedClaim'] and item['status'] == 'Active' and not item['canClaim']
                code, _ = stranger.request(path + '/claims', method='POST', body={'details': 'Alta cerere'})
                assert code in (400, 409), code
                moderator.expect(200, path + '/hide', method='PUT', body={'reason': 'Motiv vizibil autorului'})
                hidden = owner.expect(200, '/api/announcements?mine=true&status=Hidden')['items']
                assert hidden[0]['id'] == ann and hidden[0]['hiddenReason'] == 'Motiv vizibil autorului'
                assert student.expect(200, '/api/announcements?status=Hidden')['items'] == []
                assert stranger.expect(200, '/api/announcements?mine=true&status=Hidden')['items'] == []
                assert moderator.expect(200, '/api/announcements?status=Hidden')['items'][0]['id'] == ann
                # Un utilizator strain nu poate obtine fotografia unui anunt ascuns.
                with sqlite3.connect(db_path) as db:
                    db.execute('UPDATE Announcements SET PhotoBlobName=? WHERE AnnouncementId=?', ('fixture.jpg', ann))
                stranger.expect(404, path + '/photo')
                assert 'Anunturile mele' in owner.expect(200, '/anunturi.html?mine=true')
                # Worker-ul local trebuie sa livreze toate evenimentele, fara a notifica autorul pentru propriul anunt.
                for _ in range(100):
                    own_notifications = owner.expect(200, '/api/notifications')['items']
                    student_notifications = student.expect(200, '/api/notifications')['items']
                    if len(own_notifications) == 3 and len(student_notifications) == 2:
                        break
                    time.sleep(.1)
                else:
                    raise AssertionError(('Notificari lipsa sau duplicate', own_notifications, student_notifications))
                assert stranger.expect(200, '/api/notifications')['items'] == []
                read_id = student_notifications[0]['id']
                student.expect(200, '/api/notifications/' + read_id + '/read', method='PUT')
                assert any(n['id'] == read_id and n['isRead'] for n in student.expect(200, '/api/notifications')['items'])
                print('OK: notificari asincrone locale, destinatari si marcare citita.')
                print('OK: lista proprie, filtre UTC, revendicare acceptata, anunturi ascunse, autorizare si CSRF.')
            finally:
                process.terminate()
                try:
                    process.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()

if __name__ == '__main__':
    main()
