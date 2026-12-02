"""Loopback-only SSH and SFTP peer for the Windows workspace integration test."""
import base64
import hashlib
import os
import posixpath
import socket
import subprocess
import sys
import tempfile
import threading
import time
from pathlib import Path

import paramiko

class Server(paramiko.ServerInterface):
    def __init__(self, key, secret):
        self.key, self.secret = key, secret

    def get_allowed_auths(self, username):
        return "publickey,password"

    def check_auth_password(self, user, secret):
        return paramiko.AUTH_SUCCESSFUL if (user, secret) == ("demo", self.secret) else paramiko.AUTH_FAILED

    def check_auth_publickey(self, user, key):
        return paramiko.AUTH_SUCCESSFUL if user == "demo" and key == self.key else paramiko.AUTH_FAILED

    def check_channel_request(self, kind, number):
        return paramiko.OPEN_SUCCEEDED if kind == "session" else paramiko.OPEN_FAILED_ADMINISTRATIVELY_PROHIBITED

    def check_channel_pty_request(self, *args):
        return True

    def check_channel_window_change_request(self, *args):
        return True

    def check_channel_shell_request(self, channel):
        def shell():
            channel.sendall(b"GlobalDesk test server\r\n$ ")
            while not channel.closed:
                data = channel.recv(4096)
                if not data:
                    break
                channel.sendall(b"fixture: " + data)
        threading.Thread(target=shell, daemon=True).start()
        return True

class Files(paramiko.SFTPServerInterface):
    def __init__(self, server, *, root):
        super().__init__(server)
        self.root = root.resolve()

    def canonicalize(self, remote):
        return posixpath.normpath("/" + remote.lstrip("/"))

    def leaf(self, remote):
        p = (self.root / remote.strip("/")).resolve()
        if p != self.root and self.root not in p.parents:
            raise ValueError("outside test directory")
        return p

    def list_folder(self, remote):
        files = []
        for p in self.leaf(remote).iterdir():
            attrs = paramiko.SFTPAttributes.from_stat(p.stat())
            attrs.filename = p.name
            files.append(attrs)
        return files

    def stat(self, remote):
        try:
            return paramiko.SFTPAttributes.from_stat(self.leaf(remote).stat())
        except FileNotFoundError:
            return paramiko.SFTP_NO_SUCH_FILE
    lstat = stat

    def open(self, remote, flags, attrs):
        try:
            if flags & os.O_WRONLY or flags & os.O_RDWR:
                mode = "xb" if flags & os.O_EXCL else "wb"
                fp = self.leaf(remote).open(mode)
                handle = paramiko.SFTPHandle(flags)
                handle.writefile = fp
            else:
                handle = paramiko.SFTPHandle(flags)
                handle.readfile = self.leaf(remote).open("rb")
            return handle
        except OSError as exc:
            return paramiko.SFTPServer.convert_errno(exc.errno)

    def rename(self, old, new):
        self.leaf(old).rename(self.leaf(new))
        return paramiko.SFTP_OK

    def remove(self, remote):
        self.leaf(remote).unlink()
        return paramiko.SFTP_OK

def main():
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as temp, socket.socket() as listener:
        store = Path(temp)
        root = store / "files"
        root.mkdir()
        (root / "welcome.txt").write_text("GlobalDesk fixture", encoding="utf-8")
        (root / "logs").mkdir()
        host = paramiko.RSAKey.generate(2048)
        user = paramiko.RSAKey.generate(2048)
        user.write_private_key_file(str(store / "demo-key"))
        fingerprint = base64.b64encode(hashlib.sha256(host.asbytes()).digest()).decode().rstrip("=")
        secret = os.urandom(16).hex()
        listener.bind(("127.0.0.1", 0))
        listener.listen()
        live = []
        def client(sock):
            transport = paramiko.Transport(sock)
            live.append(transport)
            try:
                transport.add_server_key(host)
                transport.set_subsystem_handler("sftp", paramiko.SFTPServer, Files, root=root)
                transport.start_server(server=Server(user, secret))
                channels = []
                while transport.is_active():
                    chan = transport.accept(0.5)
                    if chan:
                        channels.append(chan)
            finally:
                transport.close()
        def accept():
            try:
                while True:
                    sock, _ = listener.accept()
                    threading.Thread(target=client, args=(sock,), daemon=True).start()
            except OSError:
                pass
        threading.Thread(target=accept, daemon=True).start()
        env = dict(os.environ, GD_FIXTURE_PORT=str(listener.getsockname()[1]),
                   GD_FIXTURE_DIR=str(store), GD_FIXTURE_SECRET=secret, GD_FIXTURE_FINGERPRINT=fingerprint)
        proc = subprocess.run([sys.argv[1]], env=env, timeout=115)
        listener.close()
        for t in live:
            t.close()
        return proc.returncode
if __name__ == "__main__":
    sys.exit(main())
