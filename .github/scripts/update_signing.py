#!/usr/bin/env python3
"""Signs release packages for the in-app auto-updater (.github/workflows/release-installer.yml).

Keys come from the repository secrets (Settings -> Secrets and variables -> Actions -> Repository secrets):
  UPDATE_SIGNING_KEY  private key
  UPDATE_PUBLIC_KEY   the matching public key
Supported algorithms: RSA (2048 bits or more, PKCS#1 v1.5) and ECDSA (P-256, P-384, P-521), always with SHA-256.

Accepted key formats (whatever the key tool produced can be pasted as is):
  - PEM: PUBLIC KEY, RSA PUBLIC KEY, PRIVATE KEY, RSA PRIVATE KEY, EC PRIVATE KEY, OPENSSH PRIVATE KEY (unencrypted);
    indented lines, Windows line breaks and literal "\\n" are fine
  - base64 or hex of the DER bytes, or base64 of a whole PEM file
  - OpenSSH public keys (ssh-rsa / ecdsa-sha2-nistp256|384|521 AAAA...)
  - .NET XML (<RSAKeyValue>, from RSA.ToXmlString) and JWK JSON (kty RSA or EC)
Private keys must not be password protected.

Generating a key pair (ECDSA P-256, small and fast):
  openssl ecparam -name prime256v1 -genkey -noout | openssl pkcs8 -topk8 -nocrypt -out update-signing.pem
  openssl pkey -in update-signing.pem -pubout -out update-public.pem

Commands:
  update_signing.py check               validate both keys and make sure they belong together
  update_signing.py public-key [--hex]  print the public key as one line of base64 (or hex) DER SubjectPublicKeyInfo;
                                        the editor embeds the base64 form (-p:UpdatePublicKey=...)
  update_signing.py sign FILE...        write FILE.sig (signature of the SHA-256 of FILE) next to every FILE and verify it

Only openssl and the Python standard library are used.
"""

from __future__ import annotations

import base64
import binascii
import json
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ElementTree

PUBLIC_SECRET = "UPDATE_PUBLIC_KEY"
PRIVATE_SECRET = "UPDATE_SIGNING_KEY"


class KeyError_(Exception):
    """A key that cannot be used; the message never contains key material of a private key."""


# ===== DER encoding (just enough for RSA / EC keys) =====

def _der_length(length: int) -> bytes:
    if length < 0x80:
        return bytes([length])
    raw = length.to_bytes((length.bit_length() + 7) // 8, "big")
    return bytes([0x80 | len(raw)]) + raw


def _tlv(tag: int, value: bytes) -> bytes:
    return bytes([tag]) + _der_length(len(value)) + value


def _integer(value: int) -> bytes:
    raw = value.to_bytes(max(1, (value.bit_length() + 8) // 8), "big", signed=False)
    # Minimal two's complement: one leading zero only when the high bit is set.
    while len(raw) > 1 and raw[0] == 0 and raw[1] < 0x80:
        raw = raw[1:]
    return _tlv(0x02, raw)


def _sequence(*items: bytes) -> bytes:
    return _tlv(0x30, b"".join(items))


def _oid(dotted: str) -> bytes:
    parts = [int(p) for p in dotted.split(".")]
    body = bytearray([parts[0] * 40 + parts[1]])
    for part in parts[2:]:
        chunk = [part & 0x7F]
        part >>= 7
        while part:
            chunk.append(0x80 | (part & 0x7F))
            part >>= 7
        body.extend(reversed(chunk))
    return _tlv(0x06, bytes(body))


def _bit_string(value: bytes) -> bytes:
    return _tlv(0x03, b"\x00" + value)


RSA_OID = "1.2.840.113549.1.1.1"
EC_OID = "1.2.840.10045.2.1"
CURVES = {  # name -> (OID, field size in bytes)
    "P-256": ("1.2.840.10045.3.1.7", 32),
    "P-384": ("1.3.132.0.34", 48),
    "P-521": ("1.3.132.0.35", 66),
}
SSH_CURVES = {"nistp256": "P-256", "nistp384": "P-384", "nistp521": "P-521"}


def rsa_public_der(n: int, e: int) -> bytes:
    return _sequence(_sequence(_oid(RSA_OID), b"\x05\x00"), _bit_string(_sequence(_integer(n), _integer(e))))


def rsa_private_der(n: int, e: int, d: int, p: int, q: int, dp: int | None = None, dq: int | None = None,
                    qi: int | None = None) -> bytes:
    dp = d % (p - 1) if dp is None else dp
    dq = d % (q - 1) if dq is None else dq
    qi = pow(q, -1, p) if qi is None else qi
    return _sequence(*(_integer(v) for v in (0, n, e, d, p, q, dp, dq, qi)))


def ec_public_der(curve: str, point: bytes) -> bytes:
    return _sequence(_sequence(_oid(EC_OID), _oid(CURVES[curve][0])), _bit_string(point))


def ec_private_der(curve: str, d: int, point: bytes | None) -> bytes:
    size = CURVES[curve][1]
    items = [_integer(1), _tlv(0x04, d.to_bytes(size, "big")), _tlv(0xA0, _oid(CURVES[curve][0]))]
    if point:
        items.append(_tlv(0xA1, _bit_string(point)))
    return _sequence(*items)


# ===== DER decoding (to inspect keys without depending on openssl's -text wording) =====

def der_read(data: bytes, offset: int = 0) -> tuple[int, bytes, int]:
    """Reads one TLV at offset: returns (tag, value, offset after it)."""
    if offset + 2 > len(data):
        raise ValueError("truncated DER")
    tag, length = data[offset], data[offset + 1]
    offset += 2
    if length & 0x80:
        count = length & 0x7F
        if count == 0 or count > 4 or offset + count > len(data):
            raise ValueError("bad DER length")
        length = int.from_bytes(data[offset:offset + count], "big")
        offset += count
    if offset + length > len(data):
        raise ValueError("truncated DER")
    return tag, data[offset:offset + length], offset + length


def der_items(value: bytes) -> list[tuple[int, bytes]]:
    """The TLVs directly inside a constructed value."""
    items, offset = [], 0
    while offset < len(value):
        tag, item, offset = der_read(value, offset)
        items.append((tag, item))
    return items


def der_oid(value: bytes) -> str:
    parts = [value[0] // 40, value[0] % 40]
    number = 0
    for byte in value[1:]:
        number = (number << 7) | (byte & 0x7F)
        if not byte & 0x80:
            parts.append(number)
            number = 0
    return ".".join(map(str, parts))


def describe_public_key(spki: bytes) -> tuple[str, int | str]:
    """("RSA", modulus bits) or ("EC", curve name or OID) or (algorithm OID, "") for a SubjectPublicKeyInfo."""
    _, body, _ = der_read(spki)
    (_, algorithm), (_, key_bits) = der_items(body)[:2]
    parameters = der_items(algorithm)
    oid = der_oid(parameters[0][1])
    if oid == RSA_OID:
        (_, modulus), _ = der_items(der_read(key_bits[1:])[1])[:2]
        return "RSA", int.from_bytes(modulus, "big").bit_length()
    if oid == EC_OID:
        curve = der_oid(parameters[1][1]) if len(parameters) > 1 and parameters[1][0] == 0x06 else "explicit"
        names = {value[0]: name for name, value in CURVES.items()}
        return "EC", names.get(curve, curve)
    names = {"1.3.101.112": "Ed25519", "1.3.101.113": "Ed448", "1.2.840.10040.4.1": "DSA"}
    return names.get(oid, oid), ""


# ===== Reading keys in any common text format =====

PEM_RE = re.compile(r"-----BEGIN ([A-Z0-9 ]+)-----(.*?)-----END \1-----", re.S)


def _b64(text: str) -> bytes:
    cleaned = re.sub(r"\s+", "", text)
    cleaned = cleaned.replace("-", "+").replace("_", "/")  # base64url too
    cleaned += "=" * (-len(cleaned) % 4)
    return base64.b64decode(cleaned, validate=True)


def _b64_int(text: str) -> int:
    return int.from_bytes(_b64(text), "big")


def _normalize_text(text: str) -> str:
    text = text.replace("\\r", "").replace("\\n", "\n").replace("\r", "")
    # Drop indentation and surrounding quotes left from copying a file or a code block.
    lines = [line.strip() for line in text.split("\n")]
    text = "\n".join(lines).strip()
    if len(text) >= 2 and text[0] == text[-1] and text[0] in "\"'":
        text = text[1:-1].strip()
    return text


def _ssh_fields(blob: bytes) -> list[bytes]:
    fields, offset = [], 0
    while offset < len(blob):
        if offset + 4 > len(blob):
            raise ValueError("truncated OpenSSH data")
        (length,) = struct.unpack(">I", blob[offset:offset + 4])
        offset += 4
        fields.append(blob[offset:offset + length])
        offset += length
    return fields


def _ssh_public(blob: bytes) -> tuple[str, bytes]:
    fields = _ssh_fields(blob)
    kind = fields[0].decode()
    if kind == "ssh-rsa":
        return "public", rsa_public_der(int.from_bytes(fields[2], "big"), int.from_bytes(fields[1], "big"))
    if kind.startswith("ecdsa-sha2-"):
        return "public", ec_public_der(SSH_CURVES[fields[1].decode()], fields[2])
    raise KeyError_(f"OpenSSH key type {kind} is not supported (use RSA or ECDSA)")


def _openssh_private(blob: bytes) -> bytes:
    magic = b"openssh-key-v1\x00"
    if not blob.startswith(magic):
        raise ValueError("not an OpenSSH private key")
    offset = len(magic)

    def read() -> bytes:
        nonlocal offset
        (length,) = struct.unpack(">I", blob[offset:offset + 4])
        value = blob[offset + 4:offset + 4 + length]
        offset += 4 + length
        return value

    cipher, _kdf, _options = read(), read(), read()
    if cipher != b"none":
        raise KeyError_("the OpenSSH private key is password protected")
    offset += 4  # number of keys
    read()  # public key blob
    private = read()
    offset = 8  # two check integers
    blob = private

    kind = read().decode()
    if kind == "ssh-rsa":
        n, e, d, qi, p, q = (int.from_bytes(read(), "big") for _ in range(6))
        return rsa_private_der(n, e, d, p, q, qi=qi)
    if kind.startswith("ecdsa-sha2-"):
        curve = SSH_CURVES[read().decode()]
        point = read()
        d = int.from_bytes(read(), "big")
        return ec_private_der(curve, d, point)
    raise KeyError_(f"OpenSSH key type {kind} is not supported (use RSA or ECDSA)")


def _from_xml(text: str) -> tuple[str, bytes]:
    root = ElementTree.fromstring(text)
    values = {child.tag.split("}")[-1]: _b64_int(child.text or "") for child in root}
    n, e = values["Modulus"], values["Exponent"]
    if "D" in values:
        return "private", rsa_private_der(n, e, values["D"], values["P"], values["Q"],
                                          values.get("DP"), values.get("DQ"), values.get("InverseQ"))
    return "public", rsa_public_der(n, e)


def _from_jwk(text: str) -> tuple[str, bytes]:
    jwk = json.loads(text)
    if isinstance(jwk, dict) and "keys" in jwk:
        jwk = jwk["keys"][0]
    kty = jwk.get("kty")
    if kty == "RSA":
        n, e = _b64_int(jwk["n"]), _b64_int(jwk["e"])
        if "d" in jwk:
            return "private", rsa_private_der(n, e, _b64_int(jwk["d"]), _b64_int(jwk["p"]), _b64_int(jwk["q"]))
        return "public", rsa_public_der(n, e)
    if kty == "EC":
        curve = jwk["crv"]
        if curve not in CURVES:
            raise KeyError_(f"JWK curve {curve} is not supported (use P-256, P-384 or P-521)")
        size = CURVES[curve][1]
        point = b"\x04" + _b64(jwk["x"]).rjust(size, b"\x00") + _b64(jwk["y"]).rjust(size, b"\x00")
        if "d" in jwk:
            return "private", ec_private_der(curve, _b64_int(jwk["d"]), point)
        return "public", ec_public_der(curve, point)
    raise KeyError_(f"JWK key type {kty} is not supported (use RSA or EC)")


def decode_key(text: str, depth: int = 0) -> tuple[str, str, bytes]:
    """Returns (kind, openssl input form, data): kind is "public" or "private", form "PEM" or "DER"."""
    text = _normalize_text(text)
    if not text:
        raise KeyError_("is empty")

    match = PEM_RE.search(text)
    if match:
        label = match.group(1)
        body = _b64(match.group(2))
        if label == "OPENSSH PRIVATE KEY":
            return "private", "DER", _openssh_private(body)
        if "ENCRYPTED" in label or "Proc-Type: 4,ENCRYPTED" in match.group(2):
            raise KeyError_("is password protected; export it without a password")
        pem = f"-----BEGIN {label}-----\n" + "\n".join(
            base64.b64encode(body).decode()[i:i + 64] for i in range(0, len(base64.b64encode(body)), 64)
        ) + f"\n-----END {label}-----\n"
        kind = "public" if "PUBLIC" in label else "private"
        return kind, "PEM", pem.encode()
    if "-----BEGIN" in text:
        raise KeyError_("has a -----BEGIN line without a matching -----END line")

    if text.startswith("<"):
        kind, der = _from_xml(text)
        return kind, "DER", der
    if text.startswith("{"):
        kind, der = _from_jwk(text)
        return kind, "DER", der

    ssh = re.match(r"^(ssh-rsa|ecdsa-sha2-nistp\d+)\s+(\S+)", text)
    if ssh:
        kind, der = _ssh_public(_b64(ssh.group(2)))
        return kind, "DER", der

    try:
        raw = bytes.fromhex(text) if re.fullmatch(r"(?:[0-9a-fA-F]{2}\s*)+", text) else _b64(text)
    except (binascii.Error, ValueError) as error:
        raise KeyError_("is not PEM, base64, hex, XML, JWK or an OpenSSH key") from error

    if depth == 0:
        try:  # base64 of a whole PEM / XML / JWK / OpenSSH file
            inner = raw.decode("utf-8")
            if inner.lstrip().startswith(("-----BEGIN", "<", "{", "ssh-rsa", "ecdsa-sha2-")):
                return decode_key(inner, depth + 1)
        except UnicodeDecodeError:
            pass
    return classify_der(raw), "DER", raw


def classify_der(der: bytes) -> str:
    """"public", "private" or "unknown" from the DER structure alone.

    Needed because openssl 3.5 reads a private key even when asked for a public one (pkey -pubin), so it cannot tell
    a private key pasted into UPDATE_PUBLIC_KEY apart.
      SubjectPublicKeyInfo       SEQUENCE { SEQUENCE algorithm, BIT STRING }           -> public
      RSAPublicKey (PKCS#1)      SEQUENCE { INTEGER n, INTEGER e }                     -> public
      PrivateKeyInfo (PKCS#8)    SEQUENCE { INTEGER version, SEQUENCE, OCTET STRING }  -> private
      EncryptedPrivateKeyInfo    SEQUENCE { SEQUENCE algorithm, OCTET STRING }         -> private
      RSAPrivateKey (PKCS#1)     SEQUENCE { INTEGER 0, INTEGER n, ... 9 integers }     -> private
      ECPrivateKey (SEC1)        SEQUENCE { INTEGER 1, OCTET STRING, ... }             -> private
    """
    try:
        tag, body, end = der_read(der)
        if tag != 0x30 or end != len(der):
            return "unknown"
        tags = [item_tag for item_tag, _ in der_items(body)]
    except (ValueError, IndexError):
        return "unknown"

    if tags[:2] == [0x30, 0x03]:
        return "public"
    if tags[:2] == [0x30, 0x04]:
        return "private"
    if tags == [0x02, 0x02]:
        return "public"
    if tags[:1] == [0x02] and len(tags) >= 3:
        return "private"
    return "unknown"


def describe(text: str | None, private: bool) -> str:
    """Shape of a secret for error messages, without revealing private key material."""
    if text is None:
        return "not set"
    clean = text.strip()
    lines = clean.count("\n") + 1 if clean else 0
    shape = f"{len(clean)} characters, {lines} line(s)"
    first = clean.split("\n", 1)[0].strip()
    if first.startswith("-----BEGIN") or not private:
        shape += f", starts with {first[:40]!r}"
    return shape


# ===== openssl =====

class OpenSsl:
    def __init__(self) -> None:
        if not shutil.which("openssl"):
            raise KeyError_("openssl was not found")
        self.folder = tempfile.mkdtemp(prefix="update-signing.", dir=os.environ.get("RUNNER_TEMP") or None)
        os.chmod(self.folder, 0o700)

    def close(self) -> None:
        shutil.rmtree(self.folder, ignore_errors=True)

    def path(self, name: str) -> str:
        return os.path.join(self.folder, name)

    def run(self, *args: str, data: bytes | None = None) -> bytes:
        result = subprocess.run(["openssl", *args], input=data, capture_output=True)
        if result.returncode != 0:
            raise subprocess.CalledProcessError(result.returncode, args[0], result.stdout, result.stderr)
        return result.stdout

    def load(self, text: str | None, private: bool) -> str:
        """Writes the key as PEM and returns its path."""
        name = PRIVATE_SECRET if private else PUBLIC_SECRET
        if text is None or not text.strip():
            raise KeyError_(missing_message([name]))
        try:
            kind, form, data = decode_key(text)
        except KeyError_ as error:
            raise KeyError_(f"{name} {error} ({describe(text, private)})") from None
        except (ValueError, KeyError, IndexError, struct.error, ElementTree.ParseError, json.JSONDecodeError,
                UnicodeDecodeError) as error:
            raise KeyError_(f"{name} could not be read: {type(error).__name__} ({describe(text, private)})") from None

        if kind == "public" and private:
            raise KeyError_(f"{name} holds a public key; it must be the private key ({describe(text, private)})")
        if kind == "private" and not private:
            raise KeyError_(f"{name} holds a private key; put the public key here and the private key into "
                            f"{PRIVATE_SECRET}")

        source = self.path("private.in" if private else "public.in")
        with open(os.open(source, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "wb") as file:
            file.write(data)
        target = self.path("private.pem" if private else "public.pem")
        attempts = (
            [["pkey", "-inform", form, "-in", source, "-passin", "pass:", "-out", target]]
            if private else
            [["pkey", "-pubin", "-inform", form, "-in", source, "-out", target],
             ["rsa", "-RSAPublicKey_in", "-inform", form, "-in", source, "-pubout", "-out", target],
             # A private key pasted by mistake as DER: refuse it clearly below instead of failing obscurely.
             ["pkey", "-inform", form, "-in", source, "-passin", "pass:", "-noout"]]
        )
        errors = []
        for index, attempt in enumerate(attempts):
            try:
                self.run(*attempt)
            except subprocess.CalledProcessError as error:
                errors.append(error.stderr.decode(errors="replace").strip().splitlines()[:1])
                continue
            if not private and index == 2:
                raise KeyError_(f"{name} holds a private key; put the public key here and the private key into "
                                f"{PRIVATE_SECRET}")
            os.remove(source)
            return target

        os.remove(source)
        detail = "" if private else f": {' / '.join(e[0] for e in errors if e)}"
        raise KeyError_(f"{name} is not a usable {'private' if private else 'public'} key "
                        f"({describe(text, private)}){detail}")

    def public_der(self, pem: str, private: bool) -> bytes:
        args = ["pkey", "-in", pem, "-pubout", "-outform", "DER"]
        return self.run(*(args if private else ["pkey", "-pubin", *args[1:]]))

    def check_algorithm(self, public_pem: str) -> None:
        try:
            algorithm, detail = describe_public_key(self.public_der(public_pem, False))
        except (ValueError, IndexError) as error:
            raise KeyError_(f"{PUBLIC_SECRET} could not be inspected: {error}") from None
        if algorithm == "RSA":
            if int(detail) < 2048:
                raise KeyError_(f"the RSA key has {detail} bits; use 2048 bits or more")
        elif algorithm != "EC" or detail not in CURVES:
            kind = f"{algorithm} {detail}".strip()
            raise KeyError_(f"unsupported key type ({kind}); use RSA (2048+ bits) or ECDSA P-256/P-384/P-521")


def missing_message(names: list[str]) -> str:
    """Why secrets are empty in a run, with the usual causes."""
    listed = " and ".join(names)
    verb = "are" if len(names) > 1 else "is"
    message = (f"{listed} {verb} empty in this run. Add {'them' if len(names) > 1 else 'it'} under Settings -> "
               "Secrets and variables -> Actions -> Secrets tab -> Repository secrets, with exactly this name "
               f"({PUBLIC_SECRET} may also be a repository variable on the Variables tab). "
               "Environment and Dependabot secrets are not visible to this workflow")
    if os.environ.get("PR_FROM_FORK", "").lower() == "true":
        message += ". This run is for a pull request from a fork: GitHub never gives secrets to those runs; " \
                   "merge from a branch of this repository or use \"Run workflow\" on the Actions tab"
    return message


def check_present(*names: str) -> None:
    """Reports every empty secret at once instead of one per run."""
    missing = [name for name in names if not (os.environ.get(name) or "").strip()]
    if missing:
        raise KeyError_(missing_message(missing))


def load_pair(ssl: OpenSsl) -> tuple[str, str]:
    check_present(PUBLIC_SECRET, PRIVATE_SECRET)
    public = ssl.load(os.environ.get(PUBLIC_SECRET), private=False)
    ssl.check_algorithm(public)
    private = ssl.load(os.environ.get(PRIVATE_SECRET), private=True)
    if ssl.public_der(private, True) != ssl.public_der(public, False):
        raise KeyError_(f"{PRIVATE_SECRET} does not belong to {PUBLIC_SECRET}")
    return public, private


def sign(ssl: OpenSsl, files: list[str]) -> None:
    files = [f for f in files if not f.endswith(".sig")]
    if not files:
        raise KeyError_("no files to sign")
    for file in files:
        if not os.path.isfile(file):
            raise KeyError_(f"{file} does not exist")
    public, private = load_pair(ssl)
    for file in files:
        ssl.run("dgst", "-sha256", "-sign", private, "-out", file + ".sig", file)
        try:
            ssl.run("dgst", "-sha256", "-verify", public, "-signature", file + ".sig", file)
        except subprocess.CalledProcessError:
            raise KeyError_(f"the signature of {file} does not verify") from None
        print(f"Signed {os.path.basename(file)} -> {os.path.basename(file)}.sig")


def main(argv: list[str]) -> int:
    if not argv or argv[0] not in ("check", "public-key", "sign"):
        print("Usage: update_signing.py check | public-key [--hex] | sign FILE...", file=sys.stderr)
        return 2

    ssl = None
    try:
        ssl = OpenSsl()
        if argv[0] == "check":
            load_pair(ssl)
            print("Update signing keys are valid.")
        elif argv[0] == "public-key":
            public = ssl.load(os.environ.get(PUBLIC_SECRET), private=False)
            ssl.check_algorithm(public)
            der = ssl.public_der(public, False)
            print(der.hex() if "--hex" in argv[1:] else base64.b64encode(der).decode())
        else:
            sign(ssl, argv[1:])
        return 0
    except KeyError_ as error:
        print(f"::error title=update signing::{error}", file=sys.stderr)
        return 1
    finally:
        if ssl:
            ssl.close()


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
