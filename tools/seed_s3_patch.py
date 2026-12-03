import gzip
import hashlib
import pathlib
import re
import shutil

root = pathlib.Path(r"C:\Users\rampu\Documents\deepseek-harness\default-workspace")
src = root / "build-seed-s3-4m" / "seedsow-bridge.ino.merged.bin"
dst = root / "flasher-app" / "firmware-seed-s3.bin.gz"
with open(src, "rb") as f, gzip.open(dst, "wb", compresslevel=9) as g:
    shutil.copyfileobj(f, g)
digest = hashlib.sha256(src.read_bytes()).hexdigest().upper()
app = root / "flasher-app" / "app.cs"
text = app.read_text(encoding="utf-8")
text = re.sub(r'private const string SeedS3Sha256 = "[0-9A-F]{64}";',
              'private const string SeedS3Sha256 = "%s";' % digest, text)
text = re.sub(r'"firmware-seed-s3-[0-9A-F]{8}\.bin"',
              '"firmware-seed-s3-%s.bin"' % digest[:8], text)
app.write_text(text, encoding="utf-8", newline="\r\n")
print(digest, digest[:8])
