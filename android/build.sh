#!/usr/bin/env bash
set -euo pipefail
umask 077
cd "$(dirname "$0")"
root=$PWD
abi="${1:-arm64-v8a}"
python3 prepare.py "$abi"
cd .cache
export PATH="$PWD/android-15:$PATH"
sdk="$PWD/android-35/android.jar"
mkdir -p gen out dex "$root/build"
aapt2 compile --dir "$root/res" -o out/compiled.zip
aapt2 link -I "$sdk" --manifest "$root/AndroidManifest.xml" -o out/base.apk --java gen out/compiled.zip
javac --release 8 -d out gen/app/relativeproxy/R.java
kotlinc/bin/kotlinc "$root"/src/*/*.kt -cp "$sdk:$root/libs/box.jar:zxing.jar:out" -jvm-target 1.8 -d main.jar
jar uf main.jar -C out app/relativeproxy/R.class -C out 'app/relativeproxy/R$drawable.class' -C out 'app/relativeproxy/R$style.class'
java -cp r8.jar com.android.tools.r8.D8 --min-api 29 --lib "$sdk" --output dex main.jar kotlinc/lib/kotlin-stdlib.jar annotations.jar zxing.jar "$root/libs/box.jar"
python3 - "$abi" <<'PY'
import sys,zipfile,glob,shutil
shutil.copyfile('out/base.apk','out/unsigned.apk')
with zipfile.ZipFile('out/unsigned.apk','a',compression=8,compresslevel=5) as z:
    for f in glob.glob('dex/classes*.dex'):z.write(f,f.split('/')[-1])
    z.write('libbox.so','lib/'+sys.argv[1]+'/libbox.so')
PY
zipalign -P 16 -f 4 out/unsigned.apk out/aligned.apk
if [ -z "${RP_KEYSTORE:-}" ]; then
    RP_KEYSTORE="$PWD/local-test.p12"
    RP_PASSFILE="$PWD/local-pass"
    if [ ! -f "$RP_KEYSTORE" ]; then
        openssl rand -hex 24 > "$RP_PASSFILE"
        keytool -genkeypair -alias relative-test -keystore "$RP_KEYSTORE" -storepass:file "$RP_PASSFILE" -keyalg RSA -keysize 3072 -dname "CN=Relative Proxy Local Test" -validity 3650
    fi
fi
apk="$root/build/RelativeProxyAndroid-0.1.1-$abi.apk"
apksigner sign --ks "$RP_KEYSTORE" --ks-pass "file:${RP_PASSFILE:?Use an absolute path to the password file}" --out "$apk" out/aligned.apk
apksigner verify --verbose --print-certs "$apk"
sha256sum "$apk"
