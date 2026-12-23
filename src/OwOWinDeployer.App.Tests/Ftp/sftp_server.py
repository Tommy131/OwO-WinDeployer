"""A real SFTP server for the integration tests: python sftp_server.py <root> <user key.pem> [link=target ...]

Logs in "tester" with the password "secret" or the given key. Paths behave as on OpenSSH: realpath resolves
links, listings do not, and a rename never replaces a file. Links are kept in memory because creating real ones
on Windows needs extra rights. Prints "PORT <n>" when ready and "AUTH ..." for every password it is offered.
"""
import os
import posixpath
import socket
import stat
import sys
import threading

import paramiko
from paramiko import SFTP_FAILURE, SFTP_NO_SUCH_FILE, SFTP_OK, SFTPAttributes, SFTPHandle, SFTPServer

ROOT = os.path.abspath(sys.argv[1])
USER_KEY = paramiko.RSAKey.from_private_key_file(sys.argv[2])
LINKS = dict(x.split("=", 1) for x in sys.argv[3:])
LOCK = threading.Lock()


def say(text):
    with LOCK:
        print(text, flush=True)


class Login(paramiko.ServerInterface):
    def get_allowed_auths(self, username):
        return "publickey,password"

    def check_auth_password(self, username, password):
        say("AUTH " + password)
        return paramiko.AUTH_SUCCESSFUL if (username, password) == ("tester", "secret") else paramiko.AUTH_FAILED

    def check_auth_publickey(self, username, key):
        return paramiko.AUTH_SUCCESSFUL if username == "tester" and key.asbytes() == USER_KEY.asbytes() else paramiko.AUTH_FAILED

    def check_channel_request(self, kind, chanid):
        return paramiko.OPEN_SUCCEEDED


def real(path, last=True):
    """Resolve links in the folders of a path, and in its last part if asked to."""
    path = posixpath.normpath("/" + path.lstrip("/"))
    for _ in range(20):
        for link, target in LINKS.items():
            if (path == link and last) or path.startswith(link + "/"):
                path = posixpath.normpath(target + path[len(link):])
                break
        else:
            return path
    raise OSError("too many links")


def local(path):
    return os.path.join(ROOT, path.lstrip("/"))


def reply(work):
    def run(*args):
        try:
            result = work(*args)
            return SFTP_OK if result is None else result
        except FileNotFoundError:
            return SFTP_NO_SUCH_FILE
        except OSError:
            return SFTP_FAILURE
    return run


class Handle(SFTPHandle):
    @reply
    def stat(self):
        return SFTPAttributes.from_stat(os.fstat(self.readfile.fileno()))


class Files(paramiko.SFTPServerInterface):
    @reply
    def canonicalize(self, path):
        return real(path)

    @reply
    def list_folder(self, path):
        path = real(path)
        entries = []
        for name in os.listdir(local(path)):
            entry = SFTPAttributes.from_stat(os.stat(os.path.join(local(path), name)))
            entry.filename = name
            entries.append(entry)
        entries += [self.link(x) for x in LINKS if posixpath.dirname(x) == path]
        return entries

    @staticmethod
    def link(path):
        entry = SFTPAttributes()
        entry.filename = posixpath.basename(path)
        entry.st_mode = stat.S_IFLNK | 0o777
        entry.st_size = len(LINKS[path])
        entry.st_uid = entry.st_gid = entry.st_atime = entry.st_mtime = 0
        return entry

    @reply
    def stat(self, path):
        return SFTPAttributes.from_stat(os.stat(local(real(path))))

    @reply
    def lstat(self, path):
        path = real(path, last=False)
        return self.link(path) if path in LINKS else SFTPAttributes.from_stat(os.stat(local(path)))

    @reply
    def open(self, path, flags, attr):
        handle = Handle(flags)
        fd = os.open(local(real(path)), flags | os.O_BINARY)
        handle.readfile = handle.writefile = os.fdopen(fd, "r+b" if flags & (os.O_WRONLY | os.O_RDWR) else "rb")
        return handle

    @reply
    def remove(self, path):
        path = real(path, last=False)
        if path in LINKS:
            del LINKS[path]
        else:
            os.remove(local(path))

    @reply
    def rename(self, old, new):
        old, new = real(old, last=False), real(new, last=False)
        if new in LINKS or os.path.exists(local(new)):
            return SFTP_FAILURE
        if old in LINKS:
            LINKS[new] = LINKS.pop(old)
        else:
            os.rename(local(old), local(new))

    @reply
    def mkdir(self, path, attr):
        os.mkdir(local(real(path)))

    @reply
    def rmdir(self, path):
        os.rmdir(local(real(path, last=False)))


def serve(connection):
    transport = paramiko.Transport(connection)
    transport.add_server_key(HOST_KEY)
    transport.set_subsystem_handler("sftp", SFTPServer, Files)
    try:
        transport.start_server(server=Login())
    except (paramiko.SSHException, EOFError, OSError):
        pass  # the client refused the host key


def stop_with_parent():
    sys.stdin.read()
    os._exit(0)


HOST_KEY = paramiko.ECDSAKey.generate()
listener = socket.create_server(("127.0.0.1", 0))
threading.Thread(target=stop_with_parent, daemon=True).start()
say(f"PORT {listener.getsockname()[1]}")
while True:
    serve(listener.accept()[0])
