"""Cold boot a disposable guest twice. No snapshots, guest network, or host control."""
import os
from pathlib import Path
import re
import signal
import subprocess

assert os.geteuid() != 0
kvm = os.access("/dev/kvm", os.R_OK | os.W_OK)
accel, cpu = ("kvm", "host") if kvm else ("tcg,thread=multi", "max")
disk = Path("guest.qcow2")
assert disk.is_file() and not disk.is_symlink()
identity = disk.stat().st_ino
command = [
    "qemu-system-x86_64", "-machine", "pc", "-accel", accel, "-cpu", cpu,
    "-smp", "2", "-m", "4096", "-nic", "none", "-display", "none", "-monitor", "none",
    "-serial", "stdio", "-no-reboot", "-kernel", "linux", "-initrd", "initrd",
    "-append", "console=ttyS0,115200 rdinit=/init quiet panic=1",
    "-drive", "if=ide,index=0,file=guest.qcow2,format=qcow2,cache=directsync",
    "-drive", "if=ide,index=2,media=cdrom,file=input.iso,format=raw,readonly=on",
]


def run(phase, previous=None):
    assert disk.stat().st_ino == identity
    print("Guest", phase, accel, "2 vCPU, 4096 MiB, no network", flush=True)
    with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace") as vm:
        try:
            signal.alarm(120)
            boot = None
            for line in vm.stdout:
                msg = line.strip()
                print("Guest serial |", msg, flush=True)
                match = re.fullmatch(r"PROBE (boot|cut|recovered) ([0-9a-f-]{36})", msg)
                if not match:
                    continue
                tag, marker = match.groups()
                if tag == "boot":
                    assert not boot
                    boot = marker
                    continue
                assert tag == phase and boot and vm.poll() is None
                if phase == "cut":
                    vm.kill()
                    assert vm.wait(timeout=10) == -signal.SIGKILL
                    print("Confirmed ungraceful stop of this guest only", flush=True)
                else:
                    assert boot != previous[0] and marker == previous[1]
                    assert vm.wait(timeout=30) == 0
                return boot, marker
            raise RuntimeError("Missing signal " + phase)
        finally:
            signal.alarm(0)
            if vm.poll() is None:
                vm.kill()
                vm.wait(timeout=10)


def timeout(signum, frame):
    raise TimeoutError("Guest serial timeout")


signal.signal(signal.SIGALRM, timeout)
start = run("cut")
run("recovered", start)
print("PASS Linux infrastructure only: same disk, new boot, matching marker and fixture digests")
