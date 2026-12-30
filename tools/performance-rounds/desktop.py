"""Physical click on the isolated 1440×1000 Xvfb desktop, without the app driver."""
from ctypes import CDLL, c_char_p, c_int, c_uint, c_ulong, c_void_p
from pathlib import Path
import socket
import os
import subprocess


class Button:
    """Observe the real connection control and use the first available frame.

    The test account uses the stock light theme, English and 100% scaling.
    An unfamiliar layout must fail the check rather than click blindly.
    """

    def __enter__(self):
        if socket.gethostname()!='perf-lab' or not Path('/run/first-action-lab').is_file():
            raise RuntimeError('Input is limited to the isolated display')
        self.x = CDLL('libX11.so.6')
        self.events = CDLL('libXtst.so.6')
        self.x.XOpenDisplay.argtypes = [c_char_p]
        self.x.XOpenDisplay.restype = c_void_p
        self.x.XDefaultRootWindow.argtypes = [c_void_p]
        self.x.XDefaultRootWindow.restype = c_ulong
        self.x.XGetImage.argtypes = [c_void_p,c_ulong,c_int,c_int,c_uint,c_uint,c_ulong,c_int]
        self.x.XGetImage.restype = c_void_p
        self.x.XGetPixel.argtypes = [c_void_p,c_int,c_int]
        self.x.XGetPixel.restype = c_ulong
        self.x.XDestroyImage.argtypes = [c_void_p]
        self.x.XSync.argtypes = [c_void_p,c_int]
        self.x.XCloseDisplay.argtypes = [c_void_p]
        self.events.XTestFakeMotionEvent.argtypes = [c_void_p,c_int,c_int,c_int,c_ulong]
        self.events.XTestFakeButtonEvent.argtypes = [c_void_p,c_uint,c_int,c_ulong]
        self.d = self.x.XOpenDisplay(b':95')
        if not self.d:
            raise RuntimeError('isolated X display absent')
        self.root = self.x.XDefaultRootWindow(self.d)
        self.move(10,10)
        if self.available() or self.connected():
            self.x.XCloseDisplay(self.d)
            raise RuntimeError('previous window still visible')
        return self

    def pixel(self,x,y):
        image = self.x.XGetImage(self.d,self.root,x,y,1,1,-1,2)
        if not image:
            raise RuntimeError('could not read button')
        try:
            return self.x.XGetPixel(image,0,0) & 0xffffff
        finally:
            self.x.XDestroyImage(image)

    def available(self):
        # Button extremities, inactive status ring, filled server row.
        return (self.pixel(550,340)==0x0276b4 and self.pixel(885,341)==0x0276b4
                and self.pixel(720,164)==0xc2c9d5 and self.pixel(570,416)==0xcccccc)

    def connected(self):
        return (self.pixel(720,164)==0x15803d and self.pixel(550,340)==0xffffff
                and self.pixel(885,341)==0xffffff)

    def move(self,x,y):
        if not self.events.XTestFakeMotionEvent(self.d,0,x,y,0):
            raise RuntimeError('could not move test pointer')
        self.x.XSync(self.d,0)

    def click(self):
        self.move(720,345)
        for pressed in (1,0):
            if not self.events.XTestFakeButtonEvent(self.d,1,pressed,0):
                raise RuntimeError('button event failed')
        self.move(10,10)

    def __exit__(self,*_):
        self.x.XCloseDisplay(self.d)

    def diagnostic(self,stage):
        if os.environ.get('PERF_DEBUG'):
            path = Path.home()/f'button-{os.getpid()}-{stage}.png'
            subprocess.run(['ffmpeg','-v','error','-nostdin','-f','x11grab','-draw_mouse','0',
                            '-video_size','1440x1000','-i',':95','-frames:v','1','-threads','1',path],
                           timeout=4)
