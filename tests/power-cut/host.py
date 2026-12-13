"""Power controller for one disposable, networkless Windows evaluation guest."""
import json
import os
from pathlib import Path
import re
import selectors
import signal
import socket
import subprocess
import sys
import time

assert os.geteuid() and os.environ.get("RUNNER_ENVIRONMENT") == "github-hosted"
assert os.environ.get("GITHUB_REF") == "refs/heads/ai/diiispl-power-cut"
assert os.environ.get("GITHUB_REPOSITORY") == "rstrlnkv/DIIISPL"
assert Path.cwd() == Path(os.environ["RUNNER_TEMP"]) / "lab"
phase, = sys.argv[1:]
assert phase in ("first", "after")
first = phase == "first"
disk = Path("power.raw")
state = Path("power.json")
kvm = os.access("/dev/kvm", os.R_OK | os.W_OK)
accel, cpu = ("kvm", "host") if kvm else ("tcg,thread=multi", "max")
if first:
    # New sparse file only. Never open a device, existing disk, or host filesystem.
    with disk.open("xb") as f:
        f.truncate(64 * 1024**3)
    assert not state.exists()
else:
    saved = json.loads(state.read_text())
    assert [disk.stat().st_dev, disk.stat().st_ino, disk.stat().st_size] == saved["identity"]
assert disk.is_file() and not disk.is_symlink()
print("VM", phase, accel, "Q35 SATA, 2 vCPU, RAM 6 GiB, no NIC, no shares, disk inode", disk.stat().st_ino, flush=True)
control = phase + ".sock"
command = [
    "qemu-system-x86_64", "-machine", "q35", "-accel", accel, "-cpu", cpu, "-smp", "2", "-m", "6144",
    "-uuid", "e341a228-e716-49cc-a9a1-2824b2961d16", "-nic", "none", "-display", "none",
    "-monitor", "none", "-serial", "stdio", "-qmp", "unix:" + control + ",server=on,wait=off",
    "-rtc", "base=utc", "-drive", "file=power.raw,if=none,id=os,format=raw,cache=none",
    "-device", "ide-hd,drive=os,bus=ide.0,serial=PowerLab01",
]
if first:
    command += ["-boot", "order=c,once=d"]
    for index, name in enumerate(["install", "seed"], 1):
        command += ["-drive", f"file={name}.iso,if=none,id={name},format=raw,readonly=on,media=cdrom",
                    "-device", f"ide-cd,drive={name},bus=ide.{index}"]
else:
    command += ["-boot", "order=c"]  # no installation media on recovery


def monitor(op, args=None):
    with socket.socket(socket.AF_UNIX) as sock:
        sock.settimeout(8)
        sock.connect(control)
        stream = sock.makefile("rb")
        json.loads(stream.readline())
        for data in [{"execute": "qmp_capabilities"}, {"execute": op, "arguments": args or {}}]:
            sock.sendall(json.dumps(data).encode() + b"\n")
            while True:
                answer = json.loads(stream.readline())
                if "event" not in answer:
                    break
        return answer.get("return")


def status():
    # No desktop images, passwords or unattended answers leave the temporary guest lab.
    try:
        monitor("screendump", {"filename": str(Path.cwd() / "stage.ppm")})
        output = subprocess.run(["tesseract", "stage.ppm", "stdout"], stdout=subprocess.PIPE,
                                stderr=subprocess.DEVNULL, text=True, timeout=12).stdout.lower()
        markers = ("setup", "language", "password", "license", "installing", "preparing", "restart",
                   "windows server", "disk", "network", "administrator", "customize", "recovery",
                   "server manager", "command", "error", "cannot", "failed", "unattend", "partition",
                   "logon", "other user", "shutdown event", "choose", "device", "account", "keyboard",
                   "just a moment", "loading", "updates", "getting", "repair", "press any key")
        print("VM progress", int(time.monotonic() - started), "s, allocated MiB", disk.stat().st_blocks // 2048,
              [key for key in markers if key in output], re.findall(r"0x[0-9a-f]{8}|\b\d{1,3}%", output), flush=True)
    except Exception as exc:
        print("VM progress read", type(exc).__name__, flush=True)


target = "73152b0c47ff8651a9d56067d3c3911a02559e7bb6de6113b2e1c8aefbd1feb7"
started = time.monotonic()
limit = started + (1150 if kvm else 7200) * (1 if first else 0.55)
next_check = started + 45
seen = []
buffer = b""
with subprocess.Popen(command, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE) as vm:
    try:
        selector = selectors.DefaultSelector()
        selector.register(vm.stdout, selectors.EVENT_READ)
        while time.monotonic() < limit:
            if time.monotonic() > next_check:
                status()
                next_check = time.monotonic() + 60
            if not selector.select(3):
                if vm.poll() is not None:
                    raise RuntimeError("VM exited prematurely")
                continue
            block = os.read(vm.stdout.fileno(), 8192)
            if not block:
                raise RuntimeError("Serial channel closed prematurely")
            buffer += block
            while b"\n" in buffer:
                raw, buffer = buffer.split(b"\n", 1)
                msg = raw.decode("ascii", "ignore").strip()
                if "LAB " not in msg:
                    continue
                msg = msg[msg.index("LAB "):]
                if first and msg == "LAB CUT removed=1 new=0.4.1-dev.1 lastAbsent=1 sha=" + target:
                    # Only the exact QEMU process created above. No OS shutdown or snapshot.
                    vm.kill()
                    assert vm.wait(timeout=20) == -signal.SIGKILL
                    print(msg, flush=True)
                    print("POWER LOSS verified QEMU SIGKILL while MSI progress callback was blocked", flush=True)
                    assert "LAB ARMED" in seen and "LAB START First" in seen
                    assert any(x.startswith("LAB BEFORE EXE=0.4.0-dev.1 ") for x in seen)
                    st = disk.stat()
                    state.write_text(json.dumps({"identity": [st.st_dev, st.st_ino, st.st_size], "seen": seen}))
                    sys.exit(0)
                print(msg[:1400], flush=True)
                seen.append(msg)
                if msg.startswith("LAB FAIL") or msg.startswith("LAB EXIT"):
                    raise RuntimeError("Guest did not meet the integrity criteria")
                if not first and msg == "LAB PASS cold boot":
                    assert "LAB START After" in seen and "LAB IDENTITY verified=True initialData=True" in seen
                    assert any(re.match(r"LAB SHUTDOWN events=(41|6008)", x) for x in seen)
                    before = next(x.split(" profiles=", 1)[1] for x in saved["seen"] if x.startswith("LAB BEFORE profiles="))
                    for stage in ("INITIAL", "SETTLED", "AFTER_LAUNCH"):
                        assert "LAB " + stage + " profiles=" + before in seen
                    print("PASS independent data hash comparison across cold boot", flush=True)
                    sys.exit(0)
        status()
        raise TimeoutError("Guest signal timeout")
    finally:
        if vm.poll() is None:
            try:
                monitor("system_powerdown")
                vm.wait(timeout=40)
            except Exception:
                if vm.poll() is None:
                    vm.terminate()
                    vm.wait(timeout=20)
