#!/usr/bin/env bash
#
# Builds the phone's launcher, signs it with your key, and checks what came out. The same APK is
# the first copy you hand out and the artifact of an update (DISTRIBUTING.md §7).
#
#   ANDROID_KEYSTORE=~/keys/launcher.keystore ANDROID_KEY_ALIAS=launcher \
#   ANDROID_KEYSTORE_PASSWORD=... scripts/package-android.sh
#
# ANDROID_KEY_PASSWORD is only needed when the key's password is not the keystore's.
# The APK lands in Output/.
#
set -euo pipefail

REPO_ROOT="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$REPO_ROOT/src/GameLauncher.Android"
OUTPUT_DIR="$REPO_ROOT/Output"

die() { printf '%s\n' "error: $*" >&2; exit 1; }
note() { printf '%s\n' "$*" >&2; }
native() { if command -v cygpath >/dev/null; then cygpath -m "$1"; else printf '%s' "$1"; fi; }

# Android accepts an update only from the key that signed the first copy. An APK that quietly fell
# back to the SDK's debug key would install today and be impossible to update tomorrow.
[ -n "${ANDROID_KEYSTORE:-}" ] || die "set ANDROID_KEYSTORE to your keystore (DISTRIBUTING.md §4)"
[ -f "$ANDROID_KEYSTORE" ] || die "no keystore at $ANDROID_KEYSTORE"
[ -n "${ANDROID_KEY_ALIAS:-}" ] || die "set ANDROID_KEY_ALIAS"
[ -n "${ANDROID_KEYSTORE_PASSWORD:-}" ] || die "set ANDROID_KEYSTORE_PASSWORD"
export ANDROID_KEYSTORE_PASSWORD
export ANDROID_KEY_PASSWORD="${ANDROID_KEY_PASSWORD:-$ANDROID_KEYSTORE_PASSWORD}"

VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$REPO_ROOT/Directory.Build.props" | head -n 1)"
[ -n "$VERSION" ] || die "no <Version> in Directory.Build.props"

if grep -Eq '"apiBaseUrl": *"http://' "$REPO_ROOT/launcher.config.json"; then
  note "note: apiBaseUrl is plain http. Android plays no video over it, and the password travels in clear."
fi

# Passwords go by environment variable name, so they appear in no command line and no build log.
rm -rf -- "$PROJECT/bin/Release" "$PROJECT/obj/Release"
dotnet publish "$PROJECT" -c Release --nologo \
  -p:AndroidKeyStore=true \
  -p:AndroidSigningKeyStore="$(native "$ANDROID_KEYSTORE")" \
  -p:AndroidSigningKeyAlias="$ANDROID_KEY_ALIAS" \
  -p:AndroidSigningStorePass=env:ANDROID_KEYSTORE_PASSWORD \
  -p:AndroidSigningKeyPass=env:ANDROID_KEY_PASSWORD >&2

APK="$(find "$PROJECT/bin/Release" -path '*publish*' -name '*-Signed.apk' | head -n 1)"
[ -n "$APK" ] || die "the build produced no signed APK"

SDK="${ANDROID_HOME:-${LOCALAPPDATA:+$(cygpath -u "$LOCALAPPDATA")/Android/Sdk}}"
SIGNER="$(find "$SDK/build-tools" -name apksigner.jar 2>/dev/null | sort -V | tail -n 1)"
[ -n "$SIGNER" ] || die "no apksigner under $SDK/build-tools"
JAVA="${JAVA_HOME:+$JAVA_HOME/bin/java}"
[ -n "$JAVA" ] || JAVA="$(command -v java || printf '%s' "/c/Program Files/Android/Android Studio/jbr/bin/java")"

CERTIFICATE="$("$JAVA" -jar "$(native "$SIGNER")" verify --print-certs "$(native "$APK")")" ||
  die "the signature does not verify"
case "$CERTIFICATE" in
  *"CN=Android Debug"*) die "signed with the debug key, which no update can follow" ;;
esac

mkdir -p -- "$OUTPUT_DIR"
RESULT="$OUTPUT_DIR/CustomGameLauncher-$VERSION-android-arm64.apk"
cp -- "$APK" "$RESULT"

printf '%s\n' "$RESULT"
printf '%s\n' "$CERTIFICATE" | grep -m 1 'SHA-256' |
  sed 's/.*digest: /  signed by /'
