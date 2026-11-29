"""Tests for update_signing.py (run by the test job: python3 -m unittest discover -s .github/scripts)."""

from __future__ import annotations

import base64
import contextlib
import io
import json
import os
import subprocess
import tempfile
import unittest
from unittest import mock

import update_signing as us


def openssl(*args: str, data: bytes | None = None) -> bytes:
    return subprocess.run(["openssl", *args], input=data, capture_output=True, check=True).stdout


def b64url(value: int) -> str:
    raw = value.to_bytes((value.bit_length() + 7) // 8, "big")
    return base64.urlsafe_b64encode(raw).rstrip(b"=").decode()


def b64(value: int) -> str:
    return base64.b64encode(value.to_bytes((value.bit_length() + 7) // 8, "big")).decode()


def rsa_numbers(pem: bytes) -> dict[str, int]:
    """Numbers of an RSA private key, read from its PKCS#1 DER (independent of openssl's -text wording)."""
    der = openssl("rsa", "-traditional", "-outform", "DER", data=pem)
    values = [int.from_bytes(v, "big") for _, v in us.der_items(us.der_read(der)[1])]
    return dict(zip(("version", "n", "e", "d", "p", "q", "dp", "dq", "qi"), values))


def ec_numbers(pem: bytes) -> tuple[int, bytes]:
    """(private scalar, uncompressed public point) of an EC private key, read from its SEC1 DER."""
    der = openssl("ec", "-outform", "DER", data=pem)
    items = us.der_items(us.der_read(der)[1])
    d = int.from_bytes(items[1][1], "big")
    public = next(v for tag, v in items if tag == 0xA1)
    return d, us.der_read(public)[1][1:]


class UpdateSigningTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.ec = openssl("genpkey", "-algorithm", "EC", "-pkeyopt", "ec_paramgen_curve:P-256")
        cls.ec_public = openssl("pkey", "-pubout", data=cls.ec)
        cls.rsa = openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048")
        cls.rsa_public = openssl("pkey", "-pubout", data=cls.rsa)

    def setUp(self) -> None:
        self.folder = tempfile.mkdtemp()
        self.addCleanup(lambda: __import__("shutil").rmtree(self.folder, ignore_errors=True))

    def run_main(self, private: str | None, public: str | None, *args: str) -> tuple[int, str, str]:
        env = {k: v for k, v in os.environ.items() if k not in (us.PRIVATE_SECRET, us.PUBLIC_SECRET)}
        if private is not None:
            env[us.PRIVATE_SECRET] = private
        if public is not None:
            env[us.PUBLIC_SECRET] = public
        out, err = io.StringIO(), io.StringIO()
        with mock.patch.dict(os.environ, env, clear=True), contextlib.redirect_stdout(out), \
                contextlib.redirect_stderr(err):
            code = us.main(list(args))
        return code, out.getvalue(), err.getvalue()

    def assert_valid(self, private: str, public: str) -> None:
        code, out, err = self.run_main(private, public, "check")
        self.assertEqual(0, code, err)
        self.assertIn("valid", out)

    def assert_error(self, private: str | None, public: str | None, message: str) -> str:
        code, _, err = self.run_main(private, public, "check")
        self.assertEqual(1, code)
        self.assertIn(message, err)
        return err

    # ----- accepted formats -----

    def test_pem_keys(self) -> None:
        self.assert_valid(self.ec.decode(), self.ec_public.decode())
        self.assert_valid(self.rsa.decode(), self.rsa_public.decode())

    def test_traditional_pem_keys(self) -> None:
        ec_traditional = openssl("ec", data=self.ec).decode()
        rsa_traditional = openssl("rsa", "-traditional", data=self.rsa).decode()
        rsa_pkcs1_public = openssl("rsa", "-RSAPublicKey_out", data=self.rsa).decode()
        self.assertIn("EC PRIVATE KEY", ec_traditional)
        self.assert_valid(ec_traditional, self.ec_public.decode())
        self.assert_valid(rsa_traditional, rsa_pkcs1_public)

    def test_pem_with_literal_line_breaks_indentation_and_crlf(self) -> None:
        literal = self.ec.decode().replace("\n", "\\n")
        indented = "\n".join("    " + line for line in self.ec_public.decode().splitlines())
        self.assert_valid(literal, indented.replace("\n", "\r\n"))

    def test_pem_on_one_line(self) -> None:
        one_line = self.ec_public.decode().replace("\n", " ")
        self.assert_valid(self.ec.decode(), one_line)

    def test_base64_and_hex_der(self) -> None:
        private_der = openssl("pkey", "-outform", "DER", data=self.ec)
        public_der = openssl("pkey", "-pubin", "-outform", "DER", data=self.ec_public)
        self.assert_valid(base64.b64encode(private_der).decode(), base64.b64encode(public_der).decode())
        self.assert_valid(private_der.hex(), public_der.hex())

    def test_rsa_pkcs1_public_der(self) -> None:
        public_der = openssl("rsa", "-RSAPublicKey_out", "-outform", "DER", data=self.rsa)
        self.assert_valid(self.rsa.decode(), base64.b64encode(public_der).decode())

    def test_base64_of_pem_files(self) -> None:
        self.assert_valid(base64.b64encode(self.ec).decode(), base64.b64encode(self.ec_public).decode())

    def test_dotnet_xml_keys(self) -> None:
        n = rsa_numbers(self.rsa)
        public = f"<RSAKeyValue><Modulus>{b64(n['n'])}</Modulus><Exponent>{b64(n['e'])}</Exponent></RSAKeyValue>"
        private = public.replace("</RSAKeyValue>", "".join(
            f"<{tag}>{b64(n[key])}</{tag}>" for tag, key in
            (("P", "p"), ("Q", "q"), ("DP", "dp"), ("DQ", "dq"), ("InverseQ", "qi"), ("D", "d"))
        ) + "</RSAKeyValue>")
        self.assert_valid(private, public)

    def test_jwk_keys(self) -> None:
        d, point = ec_numbers(self.ec)
        x, y = point[1:33], point[33:]
        public = {"kty": "EC", "crv": "P-256", "x": base64.urlsafe_b64encode(x).rstrip(b"=").decode(),
                  "y": base64.urlsafe_b64encode(y).rstrip(b"=").decode()}
        private = dict(public, d=base64.urlsafe_b64encode(d.to_bytes(32, "big")).rstrip(b"=").decode())
        self.assert_valid(json.dumps(private), json.dumps({"keys": [public]}))

        n = rsa_numbers(self.rsa)
        rsa_public = {"kty": "RSA", "n": b64url(n["n"]), "e": b64url(n["e"])}
        rsa_private = dict(rsa_public, d=b64url(n["d"]), p=b64url(n["p"]), q=b64url(n["q"]))
        self.assert_valid(json.dumps(rsa_private), json.dumps(rsa_public))

    def test_openssh_keys(self) -> None:
        n = rsa_numbers(self.rsa)

        def string(value: bytes) -> bytes:
            return len(value).to_bytes(4, "big") + value

        def mpint(value: int) -> bytes:
            return string(value.to_bytes((value.bit_length() + 8) // 8, "big"))

        public_blob = string(b"ssh-rsa") + mpint(n["e"]) + mpint(n["n"])
        private_section = (b"\x01\x02\x03\x04" * 2 + string(b"ssh-rsa") + mpint(n["n"]) + mpint(n["e"])
                           + mpint(n["d"]) + mpint(n["qi"]) + mpint(n["p"]) + mpint(n["q"]) + string(b"comment"))
        private_blob = (b"openssh-key-v1\x00" + string(b"none") + string(b"none") + string(b"")
                        + (1).to_bytes(4, "big") + string(public_blob) + string(private_section))
        body = base64.b64encode(private_blob).decode()
        private = "-----BEGIN OPENSSH PRIVATE KEY-----\n" + "\n".join(
            body[i:i + 70] for i in range(0, len(body), 70)) + "\n-----END OPENSSH PRIVATE KEY-----\n"
        public = "ssh-rsa " + base64.b64encode(public_blob).decode() + " user@host"
        self.assert_valid(private, public)

        d, point = ec_numbers(self.ec)
        ec_public_blob = string(b"ecdsa-sha2-nistp256") + string(b"nistp256") + string(point)
        self.assert_valid(self.ec.decode(), "ecdsa-sha2-nistp256 " + base64.b64encode(ec_public_blob).decode())

    def test_public_key_command_prints_spki_der(self) -> None:
        expected = openssl("pkey", "-pubin", "-outform", "DER", data=self.rsa_public)
        rsa_pkcs1_public = openssl("rsa", "-RSAPublicKey_out", data=self.rsa).decode()

        code, out, err = self.run_main(None, rsa_pkcs1_public, "public-key")
        self.assertEqual(0, code, err)
        self.assertEqual(expected, base64.b64decode(out.strip()))

        code, out, _ = self.run_main(None, rsa_pkcs1_public, "public-key", "--hex")
        self.assertEqual(0, code)
        self.assertEqual(expected, bytes.fromhex(out.strip()))

    def test_sign_writes_verifiable_signatures(self) -> None:
        files = []
        for name, size in (("LE.SaveEditor-Setup-0.1.1.exe", 70_000), ("a.tar.gz", 10)):
            path = os.path.join(self.folder, name)
            with open(path, "wb") as file:
                file.write(os.urandom(size))
            files.append(path)
        public_path = os.path.join(self.folder, "public.pem")
        with open(public_path, "wb") as file:
            file.write(self.ec_public)

        code, out, err = self.run_main(self.ec.decode(), self.ec_public.decode(), "sign", *files, files[0] + ".sig")
        self.assertEqual(0, code, err)
        for path in files:
            self.assertIn(os.path.basename(path) + ".sig", out)
            openssl("dgst", "-sha256", "-verify", public_path, "-signature", path + ".sig", path)
        self.assertFalse(os.path.exists(files[0] + ".sig.sig"))

    # ----- rejected keys and clear messages -----

    def test_missing_secrets(self) -> None:
        self.assert_error(self.ec.decode(), None, "UPDATE_PUBLIC_KEY is empty in this run")
        self.assert_error(self.ec.decode(), "   ", "UPDATE_PUBLIC_KEY is empty in this run")
        self.assert_error(None, self.ec_public.decode(), "UPDATE_SIGNING_KEY is empty in this run")

    def test_missing_secrets_are_reported_together(self) -> None:
        err = self.assert_error(None, "", "UPDATE_PUBLIC_KEY and UPDATE_SIGNING_KEY are empty in this run")
        self.assertIn("Variables tab", err)
        self.assertNotIn("fork", err)

    def test_missing_secrets_explain_fork_pull_requests(self) -> None:
        with mock.patch.dict(os.environ, {"PR_FROM_FORK": "true"}):
            err = self.assert_error(None, None, "empty in this run")
        self.assertIn("pull request from a fork", err)

    def test_public_key_command_reports_a_missing_key(self) -> None:
        code, _, err = self.run_main(None, None, "public-key")
        self.assertEqual(1, code)
        self.assertIn("UPDATE_PUBLIC_KEY is empty in this run", err)

    def test_swapped_secrets(self) -> None:
        self.assert_error(self.ec_public.decode(), self.ec.decode(), "UPDATE_PUBLIC_KEY holds a private key")
        private_der = openssl("pkey", "-outform", "DER", data=self.ec)
        self.assert_error(self.ec.decode(), base64.b64encode(private_der).decode(),
                          "UPDATE_PUBLIC_KEY holds a private key")
        self.assert_error(self.ec_public.decode(), self.ec_public.decode(), "UPDATE_SIGNING_KEY holds a public key")

    def test_keys_that_do_not_belong_together(self) -> None:
        self.assert_error(self.rsa.decode(), self.ec_public.decode(), "does not belong")

    def test_unsupported_keys(self) -> None:
        short = openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:1024")
        self.assert_error(short.decode(), openssl("pkey", "-pubout", data=short).decode(), "1024 bits")
        ed = openssl("genpkey", "-algorithm", "ED25519")
        self.assert_error(ed.decode(), openssl("pkey", "-pubout", data=ed).decode(), "unsupported key type")

    def test_encrypted_private_key(self) -> None:
        encrypted = openssl("pkey", "-aes256", "-passout", "pass:secret", data=self.ec).decode()
        self.assert_error(encrypted, self.ec_public.decode(), "password protected")

    def test_garbage_is_described_without_leaking_the_private_key(self) -> None:
        err = self.assert_error(self.ec.decode(), "hello world", "UPDATE_PUBLIC_KEY")
        self.assertIn("11 characters", err)
        err = self.assert_error("my-very-secret-value!", self.ec_public.decode(), "UPDATE_SIGNING_KEY")
        self.assertNotIn("my-very-secret", err)

    def test_classify_der(self) -> None:
        der = {
            "spki": openssl("pkey", "-pubin", "-outform", "DER", data=self.ec_public),
            "rsa_pkcs1_public": openssl("rsa", "-RSAPublicKey_out", "-outform", "DER", data=self.rsa),
            "pkcs8": openssl("pkey", "-outform", "DER", data=self.ec),
            "rsa_pkcs1_private": openssl("rsa", "-traditional", "-outform", "DER", data=self.rsa),
            "sec1": openssl("ec", "-outform", "DER", data=self.ec),
            "encrypted": openssl("pkcs8", "-topk8", "-v2", "aes256", "-passout", "pass:x", "-outform", "DER",
                                 data=self.ec),
        }
        expected = {"spki": "public", "rsa_pkcs1_public": "public", "pkcs8": "private",
                    "rsa_pkcs1_private": "private", "sec1": "private", "encrypted": "private"}
        for name, kind in expected.items():
            self.assertEqual(kind, us.classify_der(der[name]), name)
        self.assertEqual("unknown", us.classify_der(b"hello"))
        self.assertEqual("unknown", us.classify_der(der["spki"] + b"\x00"))
        self.assertEqual("unknown", us.classify_der(b"\x30\x00"))

    def test_private_der_in_the_public_secret_is_refused_in_every_encoding(self) -> None:
        for command in (("pkey",), ("rsa", "-traditional"), ("ec",)):
            source = self.rsa if command[0] == "rsa" else self.ec
            der = openssl(*command, "-outform", "DER", data=source)
            private = source.decode()
            for text in (base64.b64encode(der).decode(), der.hex()):
                self.assert_error(private, text, "UPDATE_PUBLIC_KEY holds a private key")

    def test_describe_public_key(self) -> None:
        def spki(pem: bytes) -> bytes:
            return openssl("pkey", "-pubin", "-outform", "DER", data=pem)

        self.assertEqual(("EC", "P-256"), us.describe_public_key(spki(self.ec_public)))
        self.assertEqual(("RSA", 2048), us.describe_public_key(spki(self.rsa_public)))
        p384 = openssl("genpkey", "-algorithm", "EC", "-pkeyopt", "ec_paramgen_curve:P-384")
        self.assertEqual(("EC", "P-384"), us.describe_public_key(spki(openssl("pkey", "-pubout", data=p384))))
        ed = openssl("genpkey", "-algorithm", "ED25519")
        self.assertEqual(("Ed25519", ""), us.describe_public_key(spki(openssl("pkey", "-pubout", data=ed))))
        with self.assertRaises(ValueError):
            us.describe_public_key(b"\x30\x05\x01")

    def test_der_encoding_round_trips(self) -> None:
        for value in (0, 1, 127, 128, 255, 256, 2 ** 2048 - 1):
            tag, raw, _ = us.der_read(us._integer(value))
            self.assertEqual((0x02, value), (tag, int.from_bytes(raw, "big")))
        self.assertEqual(us.CURVES["P-256"][0], us.der_oid(us.der_read(us._oid(us.CURVES["P-256"][0]))[1]))
        self.assertEqual(b"x" * 300, us.der_read(us._tlv(0x04, b"x" * 300))[1])

    def test_unknown_command(self) -> None:
        with contextlib.redirect_stderr(io.StringIO()):
            self.assertEqual(2, us.main([]))
            self.assertEqual(2, us.main(["nope"]))


if __name__ == "__main__":
    unittest.main()
