import base64
import os
import pathlib
import shutil
import subprocess
import tempfile
import unittest

import release


class VersionFromTagTest(unittest.TestCase):
    def test_release_tag_gives_version_name_and_increasing_version_code(self):
        self.assertEqual(release.version_from_tag("v1.2.3"), ("1.2.3", 10203))

    def test_tags_that_cannot_give_an_ordered_version_code_are_rejected(self):
        for tag in ["1.2.3", "v1.2", "v1.2.3-beta", "v1.100.0", "v1.0.100"]:
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                release.version_from_tag(tag)


@unittest.skipUnless(shutil.which("keytool") and shutil.which("openssl"), "needs keytool and openssl")
class SignListTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.dir = pathlib.Path(tmp.name)
        self.list = self.dir / "SHA256SUMS.txt"
        self.list.write_text("00  MouseSar-1.0.0-android.apk\n", encoding="utf-8")

    def key(self, name):
        """A key store with a key of this name, and the public half of that."""
        store, public = self.dir / f"{name}.jks", self.dir / f"{name}.pem"
        subprocess.run(["keytool", "-genkeypair", "-keystore", store, "-alias", name, "-keyalg", "RSA", "-storepass", "store pass",
                        "-keypass", "store pass", "-dname", "CN=test"], check=True, capture_output=True)
        cert = subprocess.run(["keytool", "-exportcert", "-rfc", "-keystore", store, "-alias", name, "-storepass", "store pass"],
                              check=True, capture_output=True).stdout
        public.write_bytes(subprocess.run(["openssl", "x509", "-pubkey", "-noout"], input=cert, check=True, capture_output=True).stdout)
        return store, public

    def sign(self, store, alias, public):
        return subprocess.run([pathlib.Path(__file__).parent / "sign-list.sh", self.list], capture_output=True, env={
            **os.environ, "KEYSTORE_BASE64": base64.b64encode(store.read_bytes()).decode(), "KEYSTORE_PASSWORD": "store pass",
            "KEY_ALIAS": alias, "KEY_PASSWORD": "store pass", "PUBLIC_KEY": str(public)})

    def test_signs_the_list_with_the_key_of_the_key_store(self):
        store, public = self.key("mine")

        done = self.sign(store, "mine", public)

        self.assertEqual(done.returncode, 0, done.stderr)
        signature = self.dir / "raw"
        signature.write_bytes(base64.b64decode((self.dir / "SHA256SUMS.txt.sig").read_text(), validate=True))
        subprocess.run(["openssl", "dgst", "-sha256", "-verify", public, "-signature", signature, self.list], check=True)

    def test_a_key_that_the_apps_do_not_know_stops_the_release(self):
        store, _ = self.key("mine")
        _, other = self.key("other")

        self.assertNotEqual(self.sign(store, "mine", other).returncode, 0)
        self.assertFalse((self.dir / "SHA256SUMS.txt.sig").exists())


class WriteChecksumsTest(unittest.TestCase):
    def test_lists_every_asset_by_file_name_in_sha256sum_format(self):
        with tempfile.TemporaryDirectory() as tmp:
            dist = pathlib.Path(tmp)
            (dist / "MouseSar-1.0.0.apk").write_bytes(b"abc")
            (dist / "MouseSar-1.0.0-setup.exe").write_bytes(b"")

            sums = release.write_checksums(dist)

            self.assertEqual(sums, dist / "SHA256SUMS.txt")
            self.assertEqual(
                sums.read_text(encoding="utf-8"),
                "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855  MouseSar-1.0.0-setup.exe\n"
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad  MouseSar-1.0.0.apk\n",
            )


if __name__ == "__main__":
    unittest.main()
