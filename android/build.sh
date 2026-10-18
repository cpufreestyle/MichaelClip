#!/bin/bash
# Offline build: javac + aapt2 + d8 + apksigner. No Gradle, no network.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
SDK="${ANDROID_SDK:-$HOME/Library/Android/sdk}"
BT="$SDK/build-tools/36.0.0"
PLAT="$SDK/platforms/android-36/android.jar"
JDK="/opt/homebrew/Cellar/openjdk/27"

# d8 and the other build tools shell out to java, so point JAVA_HOME at the
# Homebrew JDK (the system stub has no runtime installed).
export JAVA_HOME="$JDK"
export PATH="$JDK/bin:$PATH"

OUT="$ROOT/build"
GEN="$OUT/gen"
OBJ="$OUT/obj"
APK_UNSIGNED="$OUT/michaelclip-unsigned.apk"
APK="$OUT/michaelclip.apk"

rm -rf "$OUT"
mkdir -p "$GEN" "$OBJ"

echo "==> aapt2: compile resources"
"$BT/aapt2" compile --dir "$ROOT/res" -o "$OUT/res.zip"

echo "==> aapt2: link"
"$BT/aapt2" link -o "$APK_UNSIGNED" -I "$PLAT" --manifest "$ROOT/AndroidManifest.xml" --java "$GEN" --min-sdk-version 26 --target-sdk-version 36 "$OUT/res.zip"

echo "==> javac"
# The workspace path contains spaces, so pass sources via -sourcepath
# instead of an @argfile (javac splits argfile entries on whitespace).
# Use a bash array so paths with spaces survive as single arguments.
SRCS=()
while IFS= read -r f; do SRCS+=("$f"); done < <(find "$ROOT/src" "$GEN" -name "*.java")
"$JDK/bin/javac" -encoding UTF-8 --release 17 -classpath "$PLAT" -d "$OBJ" "${SRCS[@]}"

echo "==> d8: dex"
CLASSES=()
while IFS= read -r f; do CLASSES+=("$f"); done < <(find "$OBJ" -name "*.class")
"$BT/d8" --release --min-api 26 --lib "$PLAT" --output "$OUT" "${CLASSES[@]}"

echo "==> add dex to apk"
cd "$OUT"
zip -q -j "$APK_UNSIGNED" classes.dex

echo "==> zipalign"
"$BT/zipalign" -f -p 4 "$APK_UNSIGNED" "$APK"

echo "==> apksigner"
"$BT/apksigner" sign --ks "$ROOT/debug.keystore" --ks-pass pass:android --key-pass pass:android --out "$OUT/michaelclip-signed.apk" "$APK"
mv "$OUT/michaelclip-signed.apk" "$APK"

echo ""
echo "Built: $APK"
"$BT/aapt2" dump badging "$APK" 2>/dev/null | grep -E "^(package|application-label|launchable-activity|sdkVersion|targetSdkVersion)" || true

