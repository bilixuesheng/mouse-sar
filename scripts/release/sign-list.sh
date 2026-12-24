#!/bin/bash
# Signs SHA256SUMS.txt with the release key (RSA, SHA-256) into SHA256SUMS.txt.sig, in Base64, and checks that the apps will
# take it: they know the public half, protocol/release-key.pem.
# usage: KEYSTORE_BASE64=... KEYSTORE_PASSWORD=... KEY_ALIAS=... KEY_PASSWORD=... sign-list.sh dist/SHA256SUMS.txt
set -euo pipefail
list=$1
public=${PUBLIC_KEY:-$(dirname "$0")/../../protocol/release-key.pem}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
base64 -d <<< "$KEYSTORE_BASE64" > "$work/release.jks"
export ONCE; ONCE=$(openssl rand -hex 24)
keytool -importkeystore -noprompt -srckeystore "$work/release.jks" -srcstorepass:env KEYSTORE_PASSWORD \
  -srcalias "$KEY_ALIAS" -srckeypass:env KEY_PASSWORD \
  -destkeystore "$work/key.p12" -deststoretype PKCS12 -deststorepass:env ONCE -destkeypass:env ONCE
openssl pkcs12 -in "$work/key.p12" -nocerts -nodes -passin env:ONCE -out "$work/key.pem"
openssl dgst -sha256 -sign "$work/key.pem" -out "$work/sig" "$list"
openssl dgst -sha256 -verify "$public" -signature "$work/sig" "$list"
base64 -w0 "$work/sig" > "$list.sig"
