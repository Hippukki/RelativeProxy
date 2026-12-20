"""Integration test. All sockets are local. Neither a real proxy nor administrator rights are needed.
Build tests/Tests.csproj first. Run with Python 3 and a matching native sing-box 1.14.10 binary.
Use --client-only to run just the .NET probes without sing-box on Linux.
Only the child test processes receive the disposable certificate via SSL_CERT_FILE.
"""
import base64, json, os, socket, socketserver, ssl, struct, subprocess, sys
import tempfile, threading, time
from pathlib import Path

here = Path(__file__).resolve().parent
engine = str(Path(sys.argv[1]).resolve()) if len(sys.argv)>1 else str(here.parent/'engine'/'sing-box.exe')
dotnet = ['dotnet',str(here/'bin/Release/net10.0/Tests.dll')]
auth = b'Basic '+base64.b64encode(b'demo:t:est@ #123')
count = 0

def check(value,why):
    global count
    if not value: raise AssertionError(why)
    count+=1

def readn(sock,n):
    out=b''
    while len(out)<n:
        part=sock.recv(n-len(out))
        if not part: raise EOFError
        out+=part
    return out

def headers(sock):
    out=b''
    while b'\r\n\r\n' not in out:
        if len(out)>8192: raise ValueError('too long')
        out+=readn(sock,1)
    return out

class NestedTLS:
    """Serve the inner TLS connection without detaching the HTTPS proxy socket."""
    def __init__(self,outer,context):
        self.outer=outer
        self.incoming,self.outgoing=ssl.MemoryBIO(),ssl.MemoryBIO()
        self.tls=context.wrap_bio(self.incoming,self.outgoing,server_side=True)
        self.exchange(self.tls.do_handshake)

    def flush(self):
        if self.outgoing.pending:self.outer.sendall(self.outgoing.read())

    def exchange(self,operation):
        while True:
            try:
                result=operation()
                self.flush()
                return result
            except ssl.SSLWantReadError:
                self.flush()
                data=self.outer.recv(16384)
                if not data:raise EOFError
                self.incoming.write(data)

    def recv(self,n):
        return self.exchange(lambda:self.tls.read(n))

    def sendall(self,data):
        while data:
            written=self.exchange(lambda:self.tls.write(data))
            data=data[written:]

    def close(self):
        self.flush()
        self.outer.close()

class Gateway(socketserver.ThreadingTCPServer):
    daemon_threads=True
    allow_reuse_address=True

class Proxy(socketserver.BaseRequestHandler):
    def handle(self):
        conn=self.request
        conn.settimeout(8)
        try:
            if self.server.secure: conn=tls.wrap_socket(conn,server_side=True)
            data=headers(conn)
            dest=data.split(b' ')[1]
            authorized=b'proxy-authorization: '+auth.lower()+b'\r\n' in data.lower()
            self.server.calls.append((dest,authorized))
            if not authorized or self.server.deny:
                conn.sendall(b'HTTP/1.1 407 Proxy Authentication Required\r\nProxy-Authenticate: Basic realm="test"\r\nContent-Length: 0\r\n\r\n')
                return
            conn.sendall(b'HTTP/1.1 200 Connection established\r\n\r\n')
            if dest==b'1.1.1.1:443':
                # The DNS endpoint is emulated inside the CONNECT connection.
                inner=NestedTLS(conn,doh)
                head=headers(inner)
                assert head.startswith(b'POST /dns-query ')
                size=int(head.lower().split(b'content-length: ')[1].split(b'\r')[0])
                q=readn(inner,size)
                end=q.index(b'\0',12)+5
                response=q[:2]+b'\x81\x80\0\1\0\1\0\0\0\0'+q[12:end]+bytes.fromhex('c00c000100010000003c0004c0000209')
                inner.sendall(b'HTTP/1.1 200 OK\r\nContent-Type: application/dns-message\r\nConnection: close\r\nContent-Length: '+str(len(response)).encode()+b'\r\n\r\n'+response)
                inner.close()
            elif dest==b'example.test:443':
                if readn(conn,4)==b'ping': conn.sendall(b'pong')
        except (ssl.SSLError,ConnectionError,EOFError,TimeoutError): pass
        except Exception as e: self.server.errors.append(repr(e))
        finally: conn.close()

def ssl_server():
    ctx=ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    ctx.load_cert_chain(str(cert),str(key))
    ctx.set_alpn_protocols(['http/1.1'])
    return ctx

def port():
    with socket.socket() as s:
        s.bind(('127.0.0.1',0))
        return s.getsockname()[1]

def probe(scheme,host,proxy):
    return subprocess.run(dotnet+['--probe',scheme,host,str(proxy.server_address[1])],env=child,timeout=18,stdout=subprocess.PIPE)

def tunnel(inport, host):
    s=socket.create_connection(('127.0.0.1',inport),5)
    s.settimeout(8)
    s.sendall(b'CONNECT '+host+b' HTTP/1.1\r\nHost: '+host+b'\r\n\r\n')
    check(b' 200 ' in headers(s),'inbound CONNECT')
    return s

def check_configs(scheme):
    config=json.loads(subprocess.check_output(dotnet+['--emit',scheme]))
    subprocess.run([engine,'check','-c','stdin'],input=json.dumps(config).encode(),timeout=15,check=True)
    check(config['inbounds'][0]['type']=='tun','production format')
    for scenario in ['split','sites','apps','twitch','twitch-explicit','twitch-direct']:
        plan=subprocess.check_output(dotnet+['--emit',scheme,scenario])
        subprocess.run([engine,'check','-c','stdin'],input=plan,timeout=15,check=True)
        check(json.loads(plan)['outbounds'][1]['type']=='direct',scenario+' production format')
    return config

def run(scheme):
    client_only = '--client-only' in sys.argv
    config = None if client_only else check_configs(scheme)
    with Gateway(('127.0.0.1',0),Proxy) as proxy:
        proxy.calls=[];proxy.errors=[];proxy.secure=scheme=='https';proxy.deny=False
        threading.Thread(target=proxy.serve_forever,daemon=True).start()
        try:
            check(probe(scheme,'proxy.test',proxy).returncode==0,'C# CONNECT')
            check(proxy.calls[-1]==(b'1.1.1.1:443',True),'C# target/auth')
            if proxy.secure:
                before=len(proxy.calls)
                bad_tls=probe(scheme,'wrong.test',proxy)
                check(bad_tls.returncode!=0,'reject wrong certificate')
                check(b'ProxyTlsFailed' in bad_tls.stdout and b'wrong.test' not in bad_tls.stdout,'TLS diagnosis')
                check(len(proxy.calls)==before,'no password to untrusted TLS server')
            proxy.deny=True
            denied=probe(scheme,'proxy.test',proxy)
            check(denied.returncode!=0 and b'407' in denied.stdout,'reject 407')
            check(b'ProxyRejected code=407' in denied.stdout and b'demo' not in denied.stdout and b'proxy.test' not in denied.stdout and auth not in denied.stdout, 'sanitized denial')
            proxy.deny=False
            proxy.calls.clear()
            if client_only:
                print(scheme.upper(), 'C# probe passed')
                return
            if '--probes' in sys.argv:
                print(scheme.upper(),'C# probe and production sing-box check passed'); return
            inport=port()
            # Preserve the C# outbound, DNS and routing rules. A loopback-only inbound
            # replaces Wintun and automatic NIC selection for this unprivileged test.
            config['inbounds']=[dict(type='mixed',listen='127.0.0.1',listen_port=inport)]
            config['outbounds'][0].update(server='127.0.0.1',server_port=proxy.server_address[1])
            config['route']['auto_detect_interface']=False
            proc=subprocess.Popen([engine,'run','--disable-color','-c','stdin'],stdin=subprocess.PIPE,env=child)
            try:
                proc.stdin.write(json.dumps(config).encode());proc.stdin.close()
                for _ in range(70):
                    if proc.poll() is not None: raise RuntimeError('engine stopped')
                    try:
                        socket.create_connection(('127.0.0.1',inport),0.2).close()
                        break
                    except OSError: time.sleep(.1)
                with tunnel(inport,b'example.test:443') as s:
                    s.sendall(b'ping')
                    check(readn(s,4)==b'pong','data path')
                check(proxy.calls[-1]==(b'example.test:443',True),'engine CONNECT auth')
                with tunnel(inport,b'192.0.2.9:53') as s:
                    query=bytes.fromhex('1a2b01000001000000000000')+b'\x07example\x04test\x00\x00\x01\x00\x01'
                    s.sendall(struct.pack('>H',len(query))+query)
                    reply=readn(s,struct.unpack('>H',readn(s,2))[0])
                    check(reply[:2]==b'\x1a\x2b' and b'\xc0\x00\x02\x09' in reply,'DNS through authenticated DoH detour')
                check((b'1.1.1.1:443',True) in proxy.calls,'DNS is proxied')
                check(not proxy.errors,'local server errors '+str(proxy.errors))
                proxy.deny=True
                try:
                    with tunnel(inport,b'example.test:443') as s:
                        s.sendall(b'ping')
                        response=s.recv(4)
                except (ConnectionError,EOFError,TimeoutError):response=b''
                check(not response,'no data on 407')
            finally:
                proc.terminate();proc.wait(timeout=10)
        finally: proxy.shutdown()
    print(scheme.upper(),'passed')

class TraceServer(socketserver.BaseRequestHandler):
    def handle(self):
        try:
            self.request.settimeout(4)
            with tls.wrap_socket(self.request,server_side=True) as conn:
                head=headers(conn)
                self.server.seen.append((self.client_address[0],head.lower()))
                mode=self.server.mode
                if mode in ('wait','partial'):
                    if mode=='partial':
                        conn.sendall(b'HTTP/1.1 200 OK\r\nContent-Length: 250\r\n\r\nip=203.0.113.42\nloc=NL\n')
                    conn.recv(1)
                    return
                if mode=='redirect':
                    conn.sendall(b'HTTP/1.1 302 Found\r\nLocation: /other\r\nContent-Length: 0\r\n\r\n')
                    return
                body=b'fl=01\nh=one.one.one.one\nip=203.0.113.42\ncolo=LHR\nloc=NL\ntls=TLSv1.3\n'
                if mode=='large': body+=b'x'*4097
                if mode=='chunked':
                    conn.sendall(b'HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n'+
                        b''.join(('%x\r\n'%len(p)).encode()+p+b'\r\n' for p in (body[:8],body[8:]))+b'0\r\n\r\n')
                    return
                conn.sendall(('HTTP/1.1 200 OK\r\nContent-Length: %d\r\n\r\n'%len(body)).encode()+body)
        except (ssl.SSLError,ConnectionError,EOFError,TimeoutError): pass

def trace_checks():
    with Gateway(('127.0.0.1',0),TraceServer) as server:
        server.seen=[]
        threading.Thread(target=server.serve_forever,daemon=True).start()
        def fetch(mode,host='one.one.one.one'):
            server.mode=mode
            args=dotnet+['--local-trace',str(server.server_address[1]),host]
            if mode in ('wait','partial'): args.append('cancel')
            return subprocess.run(args,env=child,timeout=4 if mode in ('wait','partial') else 12,stdout=subprocess.PIPE)
        try:
            for mode in ('plain','chunked'):
                r=fetch(mode)
                check(r.returncode==0 and r.stdout==b'203.0.113.42,NL','trace response: '+str(r.stdout))
                local,head=server.seen[-1]
                check(local=='127.0.0.2','bind to the requested interface')
                check(head.startswith(b'get /cdn-cgi/trace http/1.1\r\n') and b'host: one.one.one.one' in head,'HTTPS trace host')
                check(b'authorization:' not in head and b'cookie:' not in head,'no credentials')
            before=len(server.seen)
            check(fetch('plain','wrong.test').returncode!=0 and len(server.seen)==before,'trace TLS certificate validation')
            check(fetch('redirect').returncode!=0 and len(server.seen)==before+1,'do not follow redirects')
            check(fetch('large').returncode!=0,'bounded response')
            check(fetch('wait').returncode!=0,'cancel pending response')
            check(fetch('partial').returncode!=0,'cancel mid-body')
        finally: server.shutdown()
    print('HTTPS exit lookup passed')

with tempfile.TemporaryDirectory() as tmp:
    cert=Path(tmp)/'server.pem';key=Path(tmp)/'server.key'
    subprocess.run(['openssl','req','-x509','-newkey','rsa:2048','-nodes','-days','1',
        '-subj','/CN=proxy.test','-addext','subjectAltName=DNS:proxy.test,DNS:one.one.one.one,DNS:cloudflare-dns.com,IP:1.1.1.1',
        '-keyout',str(key),'-out',str(cert)],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,check=True)
    child=dict(os.environ,SSL_CERT_FILE=str(cert))
    tls=ssl_server();doh=ssl_server()
    trace_checks()
    run('http')
    run('https')
print(count,'loopback assertions passed')
