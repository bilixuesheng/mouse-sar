"""Mouse SAR release helpers, used by .github/workflows/release.yml."""
import hashlib
import re


def version_from_tag(tag):
    """'v1.2.3' -> ('1.2.3', 10203). The Android versionCode must grow with every release."""
    match = re.fullmatch(r"v(\d+)\.(\d+)\.(\d+)", tag)
    if not match:
        raise ValueError(f"release tag must look like v1.2.3, got {tag!r}")
    major, minor, patch = (int(x) for x in match.groups())
    if minor > 99 or patch > 99:
        raise ValueError(f"minor and patch must be below 100, got {tag!r}")
    return f"{major}.{minor}.{patch}", major * 10000 + minor * 100 + patch


def write_checksums(dist):
    """Write dist/SHA256SUMS.txt ('<sha256>  <file name>' per asset, sha256sum format)."""
    sums = dist / "SHA256SUMS.txt"
    lines = [
        f"{hashlib.sha256(f.read_bytes()).hexdigest()}  {f.name}\n"
        for f in sorted(dist.iterdir())
        if f.is_file() and f != sums
    ]
    sums.write_text("".join(lines), encoding="utf-8", newline="\n")
    return sums


if __name__ == "__main__":
    import pathlib
    import sys

    command, arg = sys.argv[1:3]
    if command == "version":  # prints GITHUB_OUTPUT lines
        name, code = version_from_tag(arg)
        print(f"name={name}\ncode={code}")
    elif command == "checksums":
        print(write_checksums(pathlib.Path(arg)).read_text(encoding="utf-8"), end="")
    else:
        sys.exit("usage: release.py version <tag> | checksums <dir>")
