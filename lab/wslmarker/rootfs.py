"""Builds the smallest Linux that WSL can start: one static program and a user list. Nothing is downloaded."""
import io
import sys
import tarfile

program, target = sys.argv[1:3]
with tarfile.open(target, "w") as tar:
    for name in ("bin", "etc", "root", "tmp", "dev", "proc", "sys", "mnt", "run", "var", "sbin", "usr", "home"):
        entry = tarfile.TarInfo(name)
        entry.type, entry.mode = tarfile.DIRTYPE, 0o755
        tar.addfile(entry)
    with open(program, "rb") as file:
        data = file.read()
    for name in ("marker", "bin/sh"):
        entry = tarfile.TarInfo(name)
        entry.size, entry.mode = len(data), 0o755
        tar.addfile(entry, io.BytesIO(data))
    for name, text in (("etc/passwd", "root:x:0:0:root:/root:/bin/sh\n"), ("etc/group", "root:x:0:\n"),
                       ("etc/wsl.conf", "[boot]\nsystemd=false\n[automount]\nenabled=false\n[interop]\nenabled=false\n")):
        entry = tarfile.TarInfo(name)
        entry.size, entry.mode = len(text), 0o644
        tar.addfile(entry, io.BytesIO(text.encode()))
