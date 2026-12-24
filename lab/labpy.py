# The same as labprog, as a Python script: which program does sing-box see for it?
import socket
import sys
import threading


def ask(host, port):
    try:
        with socket.create_connection((host, port), 15) as conn:
            conn.sendall(b"GET /cli HTTP/1.0\r\n\r\n")
            print(host, port, conn.recv(4096).decode(errors="replace").partition("WAY=")[2].partition(";")[0])
    except OSError as error:
        print(host, port, "error", error)


first, last = sys.argv[2].split("-")
jobs = [threading.Thread(target=ask, args=(sys.argv[1], port)) for port in range(int(first), int(last) + 1)]
[job.start() for job in jobs]
[job.join() for job in jobs]
