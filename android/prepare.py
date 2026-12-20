"""Populate the verified SDK/tool cache for a local development build on Linux x86_64."""
import hashlib,os,pathlib,subprocess,sys,zipfile
from concurrent.futures import ThreadPoolExecutor

ROOT=pathlib.Path(__file__).resolve().parent
cache=ROOT/'.cache'
cache.mkdir(exist_ok=True)
os.chdir(cache)
google="https://dl.google.com/android/repository/"
maven="https://repo.maven.apache.org/maven2/"
files=[
    ('platform.zip',google+'platform-35_r02.zip','0988cacad01b38a18a47bac14a0695f246bc76c1b06c0eeb8eb0dc825ab0c8e0'),
    ('tools.zip',google+'build-tools_r35_linux.zip','bd3a4966912eb8b30ed0d00b0cda6b6543b949d5ffe00bea54c04c81e1561d88'),
    ('kotlin.zip','https://github.com/JetBrains/kotlin/releases/download/v2.2.21/kotlin-compiler-2.2.21.zip','a623871f1cd9c938946948b70ef9170879f0758043885bbd30c32f024e511714'),
    ('zxing.jar',maven+'com/google/zxing/core/3.5.3/core-3.5.3.jar','8d8064c1636fdaef7189dd9055c7d59950a8940a12f2293956446ec3c109fd82'),
    ('r8.jar','https://dl.google.com/dl/android/maven2/com/android/tools/r8/8.13.17/r8-8.13.17.jar','d31fd0dc751d48740009cdd9a485126acb1d0d14c59b9f05579479940f4adf74'),
    ('annotations.jar',maven+'org/jetbrains/annotations/24.1.0/annotations-24.1.0.jar','27a770dc7ce50500918bb8c3c0660c98290630ec796b5e3cf6b90f403b3033c6'),
    ('json.jar',maven+'org/json/json/20250517/json-20250517.jar','3ea61b2a06e31edf1c91134fe9106b0ebb16628be169f3db75bc7a2b06b45796'),
]
tests_only = sys.argv[1:] == ['--tests-only']
abi=sys.argv[1] if len(sys.argv)>1 and not tests_only else 'arm64-v8a'
if abi not in ('arm64-v8a','x86_64'):raise ValueError('ABI')
archive='SFA-1.14.10-'+abi+'.apk'
files.append((archive,'https://github.com/SagerNet/sing-box/releases/download/v1.14.10/'+archive,
              'd417996b3f57d32e9424c6668f947208661e52c2eab08974f063458e3e49710d' if abi=='arm64-v8a'
              else '6a8a67072bf39a2e5e2648a5344723de937d1f92fb110afb1cc951d78f9f7091'))
def verify(path,h):
    if hashlib.sha256(pathlib.Path(path).read_bytes()).hexdigest()!=h:raise RuntimeError('SHA256 mismatch: '+str(path))
def ensure(item):
    path,url,h=item
    if not os.path.exists(path):
        subprocess.run(['curl','-fsSL','--retry','2',url,'-o',path+'.part'],check=True)
        verify(path+'.part',h)
        os.replace(path+'.part',path)
    verify(path,h)
    if path.endswith('.zip'):
        subprocess.run(['unzip','-qo',path],check=True)
if tests_only:
    files = [item for item in files if item[0] in ('kotlin.zip', 'zxing.jar', 'json.jar')]
with ThreadPoolExecutor(4) as pool:list(pool.map(ensure,files))
if tests_only:
    sys.exit(0)
verify(ROOT/'libs/box.jar','50605d124e5c3e670da55da7bbed1fab45e451bae672a64a28f164a62a37a547')
with zipfile.ZipFile(archive) as source:
    pathlib.Path('libbox.so').write_bytes(source.read('lib/'+abi+'/libbox.so'))
