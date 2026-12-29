"""Private child of prepare.py. Own the restore until the controller closes stdin."""

import ctypes
from ctypes import wintypes as win
import os
import signal
import stat
import subprocess
import sys
import threading


class BasicLimits(ctypes.Structure):
    _fields_ = [
        ("PerProcessUserTimeLimit", ctypes.c_longlong),
        ("PerJobUserTimeLimit", ctypes.c_longlong),
        ("LimitFlags", win.DWORD),
        ("MinimumWorkingSetSize", ctypes.c_size_t),
        ("MaximumWorkingSetSize", ctypes.c_size_t),
        ("ActiveProcessLimit", win.DWORD),
        ("Affinity", ctypes.c_size_t),
        ("PriorityClass", win.DWORD),
        ("SchedulingClass", win.DWORD),
    ]


class ExtendedLimits(ctypes.Structure):
    _fields_ = [
        ("BasicLimitInformation", BasicLimits),
        ("IoInfo", ctypes.c_ulonglong * 6),
        ("MemoryLimitsAndPeaks", ctypes.c_size_t * 4),
    ]


def bind_process_tree():
    # Assign the launcher before spawning anything. The non-inheritable
    # handle lives until process exit, even when the controller disconnects.
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    create = kernel.CreateJobObjectW
    create.argtypes, create.restype = [win.LPVOID, win.LPCWSTR], win.HANDLE
    configure = kernel.SetInformationJobObject
    configure.argtypes = [win.HANDLE, win.INT, win.LPVOID, win.DWORD]
    assign = kernel.AssignProcessToJobObject
    assign.argtypes = [win.HANDLE, win.HANDLE]
    kernel.GetCurrentProcess.restype = win.HANDLE
    job = create(None, None)
    if not job:
        raise ctypes.WinError(ctypes.get_last_error())
    limits = ExtendedLimits()
    limits.BasicLimitInformation.LimitFlags = 0x2000  # JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    job_object_extended_limit_information = 9
    if not configure(job, job_object_extended_limit_information, ctypes.byref(limits), ctypes.sizeof(limits)):
        raise ctypes.WinError(ctypes.get_last_error())
    if not assign(job, kernel.GetCurrentProcess()):
        raise ctypes.WinError(ctypes.get_last_error())


def stop_job():
    # No externally supplied process identifiers. This helper created its
    # own session before starting any child. Only stop that session's own
    # group, including descendants which ignore TERM. On Windows the last
    # job handle is closed automatically when this helper exits.
    try:
        if os.name != "nt":
            pid = os.getpid()
            if type(pid) is int and pid > 1 and pid == os.getpgrp() == os.getsid(0):
                os.killpg(pid, signal.SIGKILL)
    finally:
        os._exit(130)


def watch_controller():
    try:
        os.read(0, 1)
    finally:
        stop_job()


def group_is_empty():
    # The SDK may finish before one of its children. Check that the only
    # member left is this launcher. No PID from a listing is signalled.
    if sys.platform == "darwin":
        # The worker sandbox disallows /bin/ps. Query only our group via
        # libproc. Two slots suffice to distinguish a lone helper.
        list_group = ctypes.CDLL("/usr/lib/libproc.dylib").proc_listpgrppids
        list_group.argtypes = [ctypes.c_int, ctypes.c_void_p, ctypes.c_int]
        list_group.restype = ctypes.c_int
        members = (ctypes.c_int * 2)()
        count = list_group(os.getpgrp(), members, ctypes.sizeof(members))
        return count == 1 and members[0] == os.getpid()

    # Run ps outside our group.
    rows = subprocess.check_output(
        ["/bin/ps", "-A", "-o", "pid=,pgid="], start_new_session=True,
        stdin=subprocess.DEVNULL, text=True, timeout=10,
    )
    members = [int(pid) for pid, group in (line.split() for line in rows.splitlines())
               if int(group) == os.getpgrp()]
    return members == [os.getpid()]


def main():
    if os.name == "nt":
        bind_process_tree()
    else:
        if not stat.S_ISFIFO(os.fstat(0).st_mode):
            raise SystemExit("Expected the preparation controller's pipe")
        # Fail before starting the watcher or any SDK process if this cannot
        # be a *new* session. Never adopt an existing process group.
        os.setsid()
    threading.Thread(target=watch_controller, daemon=True).start()
    try:
        return subprocess.call(sys.argv[1:], stdin=subprocess.DEVNULL)
    finally:
        if os.name != "nt":
            empty = False
            try:
                empty = group_is_empty()
            finally:
                if not empty:
                    # A leaked descendant or an unverifiable group is a
                    # failed preparation, even when the SDK returned zero.
                    stop_job()


if __name__ == "__main__":
    raise SystemExit(main())
