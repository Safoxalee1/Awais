#!/usr/bin/env bash
#
# Builds dist/Awais.apk from the sources in app/ without Gradle or the Android SDK.
#
# Requirements (Ubuntu/Debian):
#   sudo apt install aapt apksigner zipalign dalvik-exchange default-jdk-headless zip curl
#
# The only download is the Android API 34 framework jar (compile-time only; it is
# never packaged into the APK). It is fetched once, checked against a pinned
# SHA-256 and cached in ~/.cache/awais-android/.
set -euo pipefail

cd "$(dirname "$0")"

# ---- settings ---------------------------------------------------------------
APK_NAME="Awais.apk"
VERSION_CODE=1
VERSION_NAME="1.0"
MIN_SDK=26
TARGET_SDK=34

ANDROID_JAR_URL="${ANDROID_JAR_URL:-https://repo.maven.apache.org/maven2/org/robolectric/android-all/14-robolectric-10818077/android-all-14-robolectric-10818077.jar}"
ANDROID_JAR_SHA256="6be2218c6a53fe3c57bc22ebdc723edcb7270a8a6f187545708aa5c0ed813977"
ANDROID_JAR="${ANDROID_JAR:-$HOME/.cache/awais-android/android-34.jar}"

DX="${DX:-$(command -v dx || echo /usr/lib/android-sdk/build-tools/debian/dx)}"

# Debug-grade signing key, created on first build and kept out of git.
# Keep keystore/ if you want later builds to install as updates over this one.
KEYSTORE="keystore/debug.jks"
KEY_ALIAS="awais-debug"
KEY_PASS="android"

# ---- checks -----------------------------------------------------------------
for tool in aapt2 javac keytool zip zipalign apksigner curl sha256sum; do
  command -v "$tool" >/dev/null || { echo "Missing tool: $tool (see requirements at the top of this script)" >&2; exit 1; }
done
[ -x "$DX" ] || { echo "Missing tool: dx (apt install dalvik-exchange)" >&2; exit 1; }

# ---- framework jar ----------------------------------------------------------
if [ ! -f "$ANDROID_JAR" ] || ! echo "$ANDROID_JAR_SHA256  $ANDROID_JAR" | sha256sum -c --status; then
  echo "Downloading Android API $TARGET_SDK framework jar (one-time, ~130 MB)..."
  mkdir -p "$(dirname "$ANDROID_JAR")"
  curl -fsSL --retry 3 --retry-delay 10 -o "$ANDROID_JAR.part" "$ANDROID_JAR_URL"
  echo "$ANDROID_JAR_SHA256  $ANDROID_JAR.part" | sha256sum -c --status \
    || { rm -f "$ANDROID_JAR.part"; echo "Checksum mismatch for downloaded framework jar" >&2; exit 1; }
  mv "$ANDROID_JAR.part" "$ANDROID_JAR"
fi

# ---- build ------------------------------------------------------------------
rm -rf build
mkdir -p build/gen build/classes dist

echo "[1/6] Compiling resources"
aapt2 compile --dir app/res -o build/res.zip

echo "[2/6] Linking resources and manifest"
aapt2 link \
  -I "$ANDROID_JAR" \
  --manifest app/AndroidManifest.xml \
  --min-sdk-version "$MIN_SDK" \
  --target-sdk-version "$TARGET_SDK" \
  --version-code "$VERSION_CODE" \
  --version-name "$VERSION_NAME" \
  --java build/gen \
  -o build/base.apk \
  build/res.zip

echo "[3/6] Compiling Java"
# shellcheck disable=SC2046
javac -Xlint:-options --release 8 -classpath "$ANDROID_JAR" \
  -d build/classes $(find app/java build/gen -name '*.java')

echo "[4/6] Converting to Dalvik bytecode"
"$DX" --dex --min-sdk-version="$MIN_SDK" --output=build/classes.dex build/classes
zip -q -j build/base.apk build/classes.dex

echo "[5/6] Aligning"
zipalign -f -p 4 build/base.apk build/aligned.apk

echo "[6/6] Signing"
if [ ! -f "$KEYSTORE" ]; then
  mkdir -p "$(dirname "$KEYSTORE")"
  keytool -genkeypair -keystore "$KEYSTORE" -storepass "$KEY_PASS" -keypass "$KEY_PASS" \
    -alias "$KEY_ALIAS" -keyalg RSA -keysize 2048 -validity 10000 \
    -dname "CN=Awais Debug, O=Awais, C=US" 2>/dev/null
  echo "Created new debug signing key at $KEYSTORE"
fi
apksigner sign --ks "$KEYSTORE" --ks-key-alias "$KEY_ALIAS" \
  --ks-pass "pass:$KEY_PASS" --key-pass "pass:$KEY_PASS" \
  --out "dist/$APK_NAME" build/aligned.apk
rm -f "dist/$APK_NAME.idsig"

apksigner verify --verbose "dist/$APK_NAME" 2>&1 | grep -E "^(Verifies|Verified using)"
echo
echo "Built dist/$APK_NAME ($(du -h "dist/$APK_NAME" | cut -f1))"
