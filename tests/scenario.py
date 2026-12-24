"""Run from repository root after dotnet publish -o ../demo. Isolated SQLite and loopback doubles."""
import json, os, shutil, subprocess, sys, tempfile, threading, time
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path
from urllib.request import urlopen
from playwright.sync_api import sync_playwright

project = 'Surtia'
folder = Path(sys.argv[1]).resolve()
root = Path(__file__).resolve().parents[1]
url = 'http://127.0.0.1:5291'
keys = []
calls = []

class Adapter(BaseHTTPRequestHandler):
    def do_POST(self):
        if self.headers.get("Transfer-Encoding") == "chunked":
            data = bytearray()
            while (size := int(self.rfile.readline().strip(),16)):
                data.extend(self.rfile.read(size))
                self.rfile.readline()
            self.rfile.readline()
            body = json.loads(data)
        else:
            body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
        if self.path == '/ai':
            assert self.headers['Authorization'] == 'Bearer test-only'
            payload = json.loads(body['messages'][1]['content'])
            calls.append(payload)
            if 'catalog' in payload:
                answer = 'PEL-045'
            elif 'question' in payload:
                answer = json.dumps({'id':payload['procedimientos'][0]['id'],
                    'cita': 'texto inventado que debe ser rechazado por el sistema' if 'inventario' in payload['question']
                    else 'Si el ERP muestra un pedido duplicado, conserva ambos folios y el identificador externo.'})
            else:
                answer = 'El saldo queda por debajo del mínimo previsto.'
            self.send_response(200)
            self.end_headers()
            self.wfile.write(json.dumps({'choices':[{'message':{'content':answer}}]}).encode())
        else:
            assert self.headers['Authorization'] == 'Bearer local-bridge'
            assert body['type'] == 'purchase.requested'
            keys.append(self.headers['Idempotency-Key'])
            self.send_response(503 if len(keys)==1 else 202)
            self.end_headers()

def exercise(page, online):
    page.set_default_timeout(4500)
    def click(label):
        page.get_by_role('button',name=label,exact=True).first.click()
        page.wait_for_load_state()
    def fill(field,value):
        page.locator('[name="'+field+'"]').first.fill(value)
    def visible(value):
        assert value in page.locator('body').inner_text(), page.locator('body').inner_text()
    def login(role):
        page.goto(url)
        page.select_option('select[name=role]',role)
        fill('password','demo-'+role)
        click('Entrar')
        visible(role+' · Salir')
    def post(path, fields):
        token=page.locator('input[name=__RequestVerificationToken]').first.input_value()
        return page.request.post(url+'/Home/'+path,form=dict(fields,__RequestVerificationToken=token),max_redirects=0)
    def snapshot():
        if not online:
            (root/'docs').mkdir(exist_ok=True)
            page.screenshot(path=str(root/'docs/panel.png'),full_page=True)
            page.set_viewport_size({'width':390,'height':844})
            assert page.evaluate('document.documentElement.scrollWidth<=innerWidth')
            page.set_viewport_size({'width':1360,'height':900})
    assert page.request.get(url+'/api/inventory',max_redirects=0).status==302
    login('Operador')
    assert page.request.post(url+'/Home/Logout').status==400
    fill('request','película protectora' if online else 'Reponer PEL-045')
    click('Preparar propuesta')
    visible('120 unidades')
    visible('Comentario de IA' if online else 'Regla local')
    snapshot()
    assert post('Decide/1',{'decision':'yes','note':'prueba'}).status in [302,403]
    post('Propose/1',{})
    post('Receive/1',{})
    page.reload()
    assert page.locator('article h3').count()==1
    visible('Pendiente')
    click('Operador · Salir')
    login('Supervisor')
    fill('note','Consumo validado')
    click('Aprobar')
    visible('Aprobada')
    if online:
        click('Enviar al ERP')
        visible('Sin confirmación')
        click('Enviar al ERP')
        visible('Enviada')
    click('Supervisor · Salir')
    login('Operador')
    click('Confirmar recepción total')
    visible('Recibida')
    post('Receive/1',{})
    post('Move/1',{'delta':'-300','reason':'prueba'})
    assert page.request.get(url+'/api/inventory').json()[0]['stock']==166
    page.goto(url+'/Home/History')
    visible('Supervisor')
    visible('Operador')
    if online:
        assert len(keys)==2 and keys[0] and keys[0]==keys[1] and len(calls)>=2

with sync_playwright() as pw:
    browser=pw.chromium.launch(executable_path=os.getenv('CHROME_BIN'))
    for online in (False,True):
        with tempfile.TemporaryDirectory() as tmp:
            env=dict(os.environ, ASPNETCORE_ENVIRONMENT='Development', DOTNET_ENVIRONMENT='Development',
                ASPNETCORE_URLS=url, AI__Key='',Bridge__Url='',ConnectionStrings__Main='',
                Access__Operador='demo-Operador',Access__Supervisor='demo-Supervisor')
            if online:
                server=HTTPServer(('127.0.0.1',0),Adapter)
                threading.Thread(target=server.serve_forever,daemon=True).start()
                mock='http://127.0.0.1:'+str(server.server_port)
                env.update(AI__Key='test-only', AI__Mock=mock+'/ai',Bridge__Url=mock+'/events',Bridge__Token='local-bridge')
            os.symlink(folder/'wwwroot',Path(tmp)/'wwwroot',target_is_directory=True)
            proc=subprocess.Popen(['dotnet',str(folder/(project+'.dll'))],cwd=tmp,env=env,stdout=subprocess.DEVNULL)
            try:
                for _ in range(120):
                    try:
                        if urlopen(url+'/health').status==200: break
                    except OSError: time.sleep(.2)
                page=browser.new_page(viewport={'width':1360,'height':900})
                exercise(page,online)
                page.close()
                print(project,'mock' if online else 'local','OK',flush=True)
            finally:
                proc.terminate()
                proc.wait(timeout=10)
                if online: server.shutdown()
    browser.close()
