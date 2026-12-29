#!/usr/bin/env python3
"""
Packs FocusLock's inbuilt Chromium MV3 extension into a signed CRX3 package (`focuslock-chromium.crx`),
computes its deterministic 32-char Chromium Extension ID (`extension_id.txt`), generates `update-crx.xml`,
and packs the inbuilt Firefox extension into `focuslock-firefox.xpi`.
"""
import hashlib
import os
import struct
import subprocess
import sys
import zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
EXT_DIR = os.path.join(ROOT, "extensions")
CHROMIUM_DIR = os.path.join(EXT_DIR, "chromium")
FIREFOX_DIR = os.path.join(EXT_DIR, "firefox")
KEY_PEM = os.path.join(EXT_DIR, "focuslock_crx_key.pem")


def pb_varint(n: int) -> bytes:
    out = bytearray()
    while True:
        b = n & 0x7F
        n >>= 7
        if n:
            out.append(b | 0x80)
        else:
            out.append(b)
            break
    return bytes(out)


def pb_bytes(field_num: int, data: bytes) -> bytes:
    tag = (field_num << 3) | 2
    return pb_varint(tag) + pb_varint(len(data)) + data


def zip_dir(folder: str, out_zip: str):
    with zipfile.ZipFile(out_zip, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        for dp, dns, fns in os.walk(folder):
            dns.sort()
            fns.sort()
            for fn in fns:
                full = os.path.join(dp, fn)
                arc = os.path.relpath(full, folder).replace("\\", "/")
                zf.write(full, arc)


def ensure_rsa_key_and_pub_der():
    try:
        from cryptography.hazmat.primitives.asymmetric import rsa, padding
        from cryptography.hazmat.primitives import serialization, hashes

        if os.path.exists(KEY_PEM):
            with open(KEY_PEM, "rb") as f:
                priv = serialization.load_pem_private_key(f.read(), password=None)
        else:
            priv = rsa.generate_private_key(public_exponent=65537, key_size=2048)
            with open(KEY_PEM, "wb") as f:
                f.write(
                    priv.private_bytes(
                        encoding=serialization.Encoding.PEM,
                        format=serialization.PrivateFormat.PKCS8,
                        encryption_algorithm=serialization.NoEncryption(),
                    )
                )
        pub_der = priv.public_key().public_bytes(
            encoding=serialization.Encoding.DER,
            format=serialization.PublicFormat.SubjectPublicKeyInfo,
        )

        def signer(data: bytes) -> bytes:
            return priv.sign(data, padding.PKCS1v15(), hashes.SHA256())

        return pub_der, signer
    except ImportError:
        if not os.path.exists(KEY_PEM):
            subprocess.check_call(["openssl", "genrsa", "-out", KEY_PEM, "2048"])
        pub_der = subprocess.check_output(["openssl", "rsa", "-in", KEY_PEM, "-pubout", "-outform", "DER"])

        def signer(data: bytes) -> bytes:
            p = subprocess.Popen(
                ["openssl", "dgst", "-sha256", "-sign", KEY_PEM],
                stdin=subprocess.PIPE,
                stdout=subprocess.PIPE,
            )
            sig, _ = p.communicate(data)
            if p.returncode != 0:
                raise RuntimeError("openssl sign failed")
            return sig

        return pub_der, signer


def chromium_ext_id_from_pub_der(pub_der: bytes) -> str:
    digest = hashlib.sha256(pub_der).digest()[:16]
    chars = []
    for b in digest:
        chars.append(chr(ord("a") + (b >> 4)))
        chars.append(chr(ord("a") + (b & 0x0F)))
    return "".join(chars)


def pack_crx3(zip_path: str, out_crx: str, pub_der: bytes, signer) -> str:
    with open(zip_path, "rb") as f:
        zip_bytes = f.read()

    crx_id_raw = hashlib.sha256(pub_der).digest()[:16]
    signed_data = pb_bytes(1, crx_id_raw)
    prefix = b"CRX3 SignedData\x00" + struct.pack("<I", len(signed_data))
    sig = signer(prefix + signed_data + zip_bytes)

    asym_proof = pb_bytes(1, pub_der) + pb_bytes(2, sig)
    header = pb_bytes(2, asym_proof) + pb_bytes(10000, signed_data)

    with open(out_crx, "wb") as f:
        f.write(b"Cr24")
        f.write(struct.pack("<II", 3, len(header)))
        f.write(header)
        f.write(zip_bytes)

    return chromium_ext_id_from_pub_der(pub_der)


def main():
    github_repo = os.environ.get("GITHUB_REPOSITORY", "").strip()
    release_tag = os.environ.get("RELEASE_TAG", "v1.0.0-win").strip()
    version = os.environ.get("APP_VERSION", "1.0.0").strip()

    tmp_zip = os.path.join(EXT_DIR, "_chromium_tmp.zip")
    out_crx = os.path.join(EXT_DIR, "focuslock-chromium.crx")
    out_xpi = os.path.join(EXT_DIR, "focuslock-firefox.xpi")
    out_xml = os.path.join(EXT_DIR, "update-crx.xml")
    out_id = os.path.join(EXT_DIR, "extension_id.txt")
    out_url = os.path.join(EXT_DIR, "update_url.txt")

    zip_dir(CHROMIUM_DIR, tmp_zip)
    pub_der, signer = ensure_rsa_key_and_pub_der()
    ext_id = pack_crx3(tmp_zip, out_crx, pub_der, signer)
    os.remove(tmp_zip)

    zip_dir(FIREFOX_DIR, out_xpi)

    if github_repo:
        crx_codebase = f"https://github.com/{github_repo}/releases/download/{release_tag}/focuslock-chromium.crx"
        xml_url = f"https://github.com/{github_repo}/releases/download/{release_tag}/update-crx.xml"
    else:
        crx_codebase = "file:///C:/ProgramData/FocusLock/Extensions/focuslock-chromium.crx"
        xml_url = "file:///C:/ProgramData/FocusLock/Extensions/update-crx.xml"

    update_xml = f"""<?xml version='1.0' encoding='UTF-8'?>
<gupdate xmlns='http://www.google.com/update2/response' protocol='2.0'>
  <app appid='{ext_id}'>
    <updatecheck codebase='{crx_codebase}' version='{version}' />
  </app>
</gupdate>
"""
    with open(out_xml, "w", encoding="utf-8", newline="\n") as f:
        f.write(update_xml)
    with open(out_id, "w", encoding="utf-8", newline="\n") as f:
        f.write(ext_id + "\n")
    with open(out_url, "w", encoding="utf-8", newline="\n") as f:
        f.write(xml_url + "\n")

    print(f"Packed CRX3 -> {out_crx} (Extension ID: {ext_id})")
    print(f"Packed XPI  -> {out_xpi}")
    print(f"Wrote XML   -> {out_xml}")


if __name__ == "__main__":
    main()
