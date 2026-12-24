"""orphan.py tag bytes dev mark: sends much data over a slow line, closes at once and ends."""
import socket, sys
tag, size, dev, mark = sys.argv[1], int(sys.argv[2]), sys.argv[3], int(sys.argv[4])
s = socket.socket()
try:
    s.setsockopt(socket.SOL_SOCKET, 32, 4 << 20)    # SO_SNDBUFFORCE, root only
except OSError:
    s.setsockopt(socket.SOL_SOCKET, socket.SO_SNDBUF, 4 << 20)
if dev != "-":
    s.setsockopt(socket.SOL_SOCKET, socket.SO_BINDTODEVICE, dev.encode())
if mark:
    s.setsockopt(socket.SOL_SOCKET, socket.SO_MARK, mark)
s.settimeout(30)
s.connect(("198.51.100.77", 7010))
s.sendall(tag.encode().ljust(16, b".") + b"x" * (size - 16))
s.close()
