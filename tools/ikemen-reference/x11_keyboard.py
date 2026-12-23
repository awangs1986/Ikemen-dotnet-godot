"""Drive physical keyboard events against an isolated X11 window."""
import ctypes
import ctypes.util
import re
import subprocess
import time


class Keyboard:
    def __init__(self):
        self.x11 = ctypes.CDLL(ctypes.util.find_library("X11"))
        self.xtst = ctypes.CDLL(ctypes.util.find_library("Xtst"))
        self.x11.XOpenDisplay.argtypes = [ctypes.c_char_p]
        self.x11.XOpenDisplay.restype = ctypes.c_void_p
        self.x11.XStringToKeysym.argtypes = [ctypes.c_char_p]
        self.x11.XStringToKeysym.restype = ctypes.c_ulong
        self.x11.XKeysymToKeycode.argtypes = [ctypes.c_void_p, ctypes.c_ulong]
        self.x11.XKeysymToKeycode.restype = ctypes.c_uint
        self.x11.XSetInputFocus.argtypes = [ctypes.c_void_p, ctypes.c_ulong, ctypes.c_int, ctypes.c_ulong]
        self.x11.XSync.argtypes = [ctypes.c_void_p, ctypes.c_int]
        self.x11.XCloseDisplay.argtypes = [ctypes.c_void_p]
        self.xtst.XTestFakeKeyEvent.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_int, ctypes.c_ulong]
        self.display = self.x11.XOpenDisplay(None)
        if not self.display:
            raise RuntimeError("An isolated Xvfb display is required")

    def focus(self, window):
        self.x11.XSetInputFocus(self.display, window, 2, 0)
        self.x11.XSync(self.display, 0)

    def key(self, name, down):
        code = self.x11.XKeysymToKeycode(self.display, self.x11.XStringToKeysym(name.encode()))
        self.xtst.XTestFakeKeyEvent(self.display, code, int(down), 0)
        self.x11.XSync(self.display, 0)

    def close(self):
        self.x11.XCloseDisplay(self.display)


def owned_window(process, title):
    until = time.monotonic() + 18
    window_title = re.escape(title)
    while time.monotonic() < until and process.poll() is None:
        tree = subprocess.check_output(["xwininfo", "-root", "-tree"], text=True)
        for window in re.findall(rf'(0x[0-9a-f]+) "{window_title}[^"]*"', tree):
            raw = subprocess.check_output(["xprop", "-id", window, "_NET_WM_PID"], text=True)
            if raw.rstrip().endswith("= " + str(process.pid)):
                return int(window, 16)
        time.sleep(.05)
    raise RuntimeError(f"Could not find the launched Godot window for PID {process.pid}")
