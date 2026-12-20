import gzip
import hashlib
import pathlib
import shutil

# Repo root, resolved relative to this script (tools/gzip_new.py).
root = pathlib.Path(__file__).resolve().parents[1]

# Each arduino-cli compile wrote <board>/esp32-bridge.ino.merged.bin (the
# --output-dir names from BUILD.md step 2). Gzip all three into the resources
# the .exe embeds.
jobs = [
    (root / "build-s3" / "esp32-bridge.ino.merged.bin", root / "flasher-app" / "firmware-s3.bin.gz"),
    (root / "build-s2" / "esp32-bridge.ino.merged.bin", root / "flasher-app" / "firmware-s2.bin.gz"),
    (root / "build-wroom" / "esp32-bridge.ino.merged.bin", root / "flasher-app" / "firmware-esp32.bin.gz"),
]
for src, dst in jobs:
    if not src.is_file():
        print("SKIP (missing):", src)
        continue
    with open(src, "rb") as f, gzip.open(dst, "wb", compresslevel=9) as g:
        shutil.copyfileobj(f, g)
    digest = hashlib.sha256(src.read_bytes()).hexdigest().upper()
    print(dst.name, dst.stat().st_size, "raw", src.stat().st_size, "sha256", digest)
