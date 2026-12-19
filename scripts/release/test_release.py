import pathlib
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
