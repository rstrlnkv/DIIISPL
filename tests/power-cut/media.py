"""Read the pinned MSI files as data and prepare read-only probe media."""
import csv
import hashlib
from pathlib import Path
import subprocess


def table(package, name):
    lines = subprocess.check_output(["msiinfo", "export", package, name], text=True).splitlines()
    return list(csv.DictReader(lines[3:], fieldnames=lines[0].split("\t"), delimiter="\t"))


cd = Path("cd")
for package, version, code in [
    ("old.msi", "0.4.0", "{0A5CC8C1-90AB-42BE-BF4F-989B2D094ABD}"),
    ("new.msi", "0.4.1", "{64EF6E66-DED9-4030-A644-ED376C289FFB}"),
]:
    props = {row["Property"]: row["Value"] for row in table(cd / package, "Property")}
    assert props["ProductVersion"] == version and props["ProductCode"].upper() == code
    assert props["UpgradeCode"].upper() == "{0E2BE8B0-FF5F-4590-9D0A-F7D9E6C6BDC1}"
    print(package, version, code, props["UpgradeCode"])

seq = {r["Action"]: int(r["Sequence"]) for r in table(cd / "new.msi", "InstallExecuteSequence")}
steps = ["InstallInitialize", "RemoveExistingProducts", "ProcessComponents", "InstallFiles", "InstallFinalize"]
assert all(seq[a] < seq[b] for a, b in zip(steps, steps[1:]))
print("Target transaction order", [(s, seq[s]) for s in steps])

for filename, order, identity, width in [("Fixture", 7, "SYNTHETIC", 1920), ("Second", 12, "SYNTHETIC_2", 2560)]:
    (cd / (filename + ".layout")).write_text(
        f"[profile]\nname = {filename}\norder = {order}\nauto = 0\n\n"
        f"[display]\nid = {identity}\nname = Test display\nenabled = 1\nwidth = {width}\n"
        "height = 1080\nhz = 60\nprimary = 1\nhdr = 1\n", encoding="utf-8-sig", newline="\r\n")
(cd / "settings.ini").write_text("channel=dev\nlanguage=en\nautoswitch=0\ntrayhint=1\n",
                                 encoding="utf-8-sig", newline="\r\n")
for manifest, pattern in [("packages.sha", "*.msi"), ("data.sha", "*.*")]:
    files = sorted(p for p in cd.glob(pattern) if manifest == "packages.sha" or p.suffix in {".ini", ".layout"})
    (cd / manifest).write_text("".join(f"{hashlib.sha256(p.read_bytes()).hexdigest()}  {p.name}\n" for p in files))
    print((cd / manifest).read_text(), end="")
