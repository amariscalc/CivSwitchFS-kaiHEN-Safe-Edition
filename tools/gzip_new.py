import gzip
import hashlib
import pathlib
import shutil

root = pathlib.Path(r"C:\Users\rampu\Documents\deepseek-harness\default-workspace")
jobs = [
    (root / "build-cfs" / "esp32-bridge.ino.merged.bin", root / "flasher-app" / "firmware-s3.bin.gz"),
    (root / "build-cfs-wroom" / "esp32-bridge.ino.merged.bin", root / "flasher-app" / "firmware-esp32.bin.gz"),
]
for src, dst in jobs:
    with open(src, "rb") as f, gzip.open(dst, "wb", compresslevel=9) as g:
        shutil.copyfileobj(f, g)
    digest = hashlib.sha256(src.read_bytes()).hexdigest().upper()
    print(dst.name, dst.stat().st_size, "raw", src.stat().st_size, "sha256", digest)
