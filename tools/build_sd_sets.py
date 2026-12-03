import hashlib
import pathlib
import shutil
import urllib.request
import zipfile

root = pathlib.Path(r"C:\Users\rampu\Documents\deepseek-harness\default-workspace")
pkg = root / ".tmp" / "CivSwitchFS-kaiHEN-Safe-Edition"


def manifest(folder: pathlib.Path) -> None:
    lines = []
    for f in sorted(folder.rglob("*")):
        if f.is_file() and f.name != "manifest.txt":
            rel = f.relative_to(folder).as_posix().replace("/", "\\")
            h = hashlib.sha256(f.read_bytes()).hexdigest().upper()
            lines.append(f"{h}|{f.stat().st_size}|{rel}")
    (folder / "manifest.txt").write_text("\n".join(lines) + "\n", encoding="ascii")


# CivSwitchFS: existing sd plus bootstrap.bin from the release root.
civ = pkg / "sd"
boot = root / ".tmp" / "kaihen-20261201" / "extract" / "bootstrap.bin"
if boot.is_file():
    dest = civ / "kaihen" / "bin" / "bootstrap.bin"
    dest.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(boot, dest)
manifest(civ)
print("civswitch files", len(list(civ.rglob('*'))))

# SeedSow: ouncebrew kaiHEN 20261201.1 (S1 + S2 hbmenu), sdcard/ + bootstrap.bin.
seed = pkg / "sd-seedsow"
zip_path = root / ".tmp" / "kaiHEN-20261201.1.zip"
if not zip_path.is_file():
    urllib.request.urlretrieve(
        "https://github.com/ouncebrew/kaihen/releases/download/20261201.1/kaiHEN-20261201.1.zip",
        zip_path,
    )
print("seed zip", zip_path.stat().st_size, hashlib.sha256(zip_path.read_bytes()).hexdigest().upper())
if seed.exists():
    shutil.rmtree(seed)
seed.mkdir(parents=True)
with zipfile.ZipFile(zip_path) as z:
    for info in z.infolist():
        name = info.filename.replace("\\", "/")
        if name.startswith("sdcard/"):
            rel = name[len("sdcard/"):]
        elif name == "bootstrap.bin":
            rel = "kaihen/bin/bootstrap.bin"
        else:
            continue
        if not rel or rel.endswith("/"):
            continue
        out = seed / rel
        out.parent.mkdir(parents=True, exist_ok=True)
        with z.open(info) as src, open(out, "wb") as dst:
            shutil.copyfileobj(src, dst)
manifest(seed)
print("seedsow files", len(list(seed.rglob('*'))))
