#!/usr/bin/env bash
# Signs release packages for the in-app auto-updater (.github/workflows/release-installer.yml).
#
# Keys come from the repository secrets (Settings -> Secrets and variables -> Actions):
#   UPDATE_SIGNING_KEY  private key: PEM (PKCS#8 "PRIVATE KEY", "RSA PRIVATE KEY" or "EC PRIVATE KEY")
#                       or base64 of the DER bytes. Must not be password protected.
#   UPDATE_PUBLIC_KEY   matching public key: PEM ("PUBLIC KEY" or "RSA PUBLIC KEY") or base64 of the DER bytes.
# Supported algorithms: RSA (2048 bits or more, PKCS#1 v1.5) and ECDSA (P-256, P-384, P-521), always with SHA-256.
#
# Generating a key pair (ECDSA P-256, small and fast):
#   openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out update-signing.pem
#   openssl pkey -in update-signing.pem -pubout -out update-public.pem
#
# Commands:
#   update-signing.sh check            validate both keys and make sure they belong together
#   update-signing.sh public-key       print the public key as one line of base64 DER (SubjectPublicKeyInfo);
#                                      this is what the editor embeds (-p:UpdatePublicKey=...)
#   update-signing.sh sign FILE...     write FILE.sig (raw signature of the SHA-256 of FILE) next to every FILE
#                                      and verify it with the public key
set -euo pipefail

die() {
  echo "::error title=update signing::$*" >&2
  exit 1
}

command -v openssl >/dev/null 2>&1 || die "openssl was not found."

temp=${RUNNER_TEMP:-${TMPDIR:-/tmp}}
# Git Bash on Windows runners: RUNNER_TEMP is a Windows path (D:\a\_temp).
command -v cygpath >/dev/null 2>&1 && temp=$(cygpath -u "$temp")
work=$(mktemp -d "$temp/update-signing.XXXXXX")
chmod 700 "$work"
trap 'rm -rf "$work"' EXIT

# Writes a key given as PEM or as base64 DER to "$2" in PEM form.
# $1 = key text, $2 = output file, $3 = "private" | "public".
read_key() {
  local text=$1 out=$2 kind=$3 raw="$work/raw"
  [ -n "${text//[[:space:]]/}" ] || return 1

  # Secrets pasted as one line sometimes carry literal "\n" and Windows line endings.
  text=${text//\\n/$'\n'}
  text=${text//$'\r'/}

  if [[ $text == *"-----BEGIN"* ]]; then
    printf '%s\n' "$text" > "$raw"
    if [ "$kind" = public ]; then
      if [[ $text == *"BEGIN RSA PUBLIC KEY"* ]]; then
        openssl rsa -RSAPublicKey_in -in "$raw" -pubout -out "$out" 2>/dev/null
      else
        openssl pkey -pubin -in "$raw" -out "$out" 2>/dev/null
      fi
    else
      openssl pkey -in "$raw" -passin pass: -out "$out" 2>/dev/null
    fi
  else
    printf '%s' "$text" | tr -d '[:space:]' | openssl base64 -d -A > "$raw" 2>/dev/null || return 1
    [ -s "$raw" ] || return 1
    if [ "$kind" = public ]; then
      openssl pkey -pubin -inform DER -in "$raw" -out "$out" 2>/dev/null
    else
      openssl pkey -inform DER -in "$raw" -passin pass: -out "$out" 2>/dev/null
    fi
  fi
}

# Prints the public key of a PEM key file ($1, $2 = "private" | "public") as base64 DER, one line.
public_der_b64() {
  local args=(-in "$1" -pubout -outform DER)
  [ "$2" = public ] && args=(-pubin "${args[@]}")
  openssl pkey "${args[@]}" 2>/dev/null | openssl base64 -A
}

# Fails unless the public key in PEM file $1 is RSA >= 2048 bits or ECDSA on a NIST curve.
check_algorithm() {
  local info
  info=$(openssl pkey -pubin -in "$1" -noout -text 2>/dev/null) || die "Could not read the public key."
  if grep -q '^Modulus' <<< "$info"; then
    local bits
    bits=$(grep -o '([0-9]* bit)' <<< "$info" | head -1 | tr -dc '0-9')
    [ "${bits:-0}" -ge 2048 ] || die "The RSA key has ${bits:-?} bits; use 2048 bits or more."
  elif grep -q 'NIST CURVE: P-\(256\|384\|521\)\|ASN1 OID: \(prime256v1\|secp384r1\|secp521r1\)' <<< "$info"; then
    :
  else
    die "Unsupported key type (first line: $(head -1 <<< "$info")). Use RSA (2048+ bits) or ECDSA P-256/P-384/P-521."
  fi
}

load_public() {
  read_key "${UPDATE_PUBLIC_KEY:-}" "$work/public.pem" public \
    || die "UPDATE_PUBLIC_KEY is missing or is not a PEM / base64 DER public key."
  check_algorithm "$work/public.pem"
}

load_private() {
  read_key "${UPDATE_SIGNING_KEY:-}" "$work/private.pem" private \
    || die "UPDATE_SIGNING_KEY is missing, password protected or is not a PEM / base64 DER private key."
  chmod 600 "$work/private.pem"
}

# Both keys present, supported and belonging to each other.
load_pair() {
  load_public
  load_private
  [ "$(public_der_b64 "$work/private.pem" private)" = "$(public_der_b64 "$work/public.pem" public)" ] \
    || die "UPDATE_SIGNING_KEY does not belong to UPDATE_PUBLIC_KEY."
}

sign_files() {
  [ "$#" -gt 0 ] || die "No files to sign."
  load_pair
  local file
  for file in "$@"; do
    [ -f "$file" ] || die "$file does not exist."
    case "$file" in *.sig) continue ;; esac
    openssl dgst -sha256 -sign "$work/private.pem" -out "$file.sig" "$file" \
      || die "Could not sign $file."
    openssl dgst -sha256 -verify "$work/public.pem" -signature "$file.sig" "$file" >/dev/null \
      || die "The signature of $file does not verify."
    echo "Signed $(basename "$file") -> $(basename "$file").sig"
  done
}

case "${1:-}" in
  check)
    load_pair
    echo "Update signing keys are valid."
    ;;
  public-key)
    load_public
    public_der_b64 "$work/public.pem" public
    echo
    ;;
  sign)
    shift
    sign_files "$@"
    ;;
  *)
    echo "Usage: $0 check | public-key | sign FILE..." >&2
    exit 2
    ;;
esac
