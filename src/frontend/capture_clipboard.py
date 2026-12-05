# Python 3.12 / capture_clipboard.py / Copie d'une image dans le presse-papiers, vérifiée, avec nouvelles tentatives non bloquantes.
import sys
import time
from PySide6.QtCore import QTimer, qWarning

ATTEMPTS = 5
RETRY_MS = 70


class Win32Clipboard:
    """Vérification et écriture directes via Win32 (CF_DIB), utilisées quand Qt ne confirme pas la copie. Jamais créé hors Windows."""
    CF_DIB, CF_DIBV5, GMEM_MOVEABLE = 8, 17, 0x0002

    def __init__(self):
        import ctypes
        from ctypes import wintypes
        self.ct = ctypes
        u, k = ctypes.WinDLL('user32'), ctypes.WinDLL('kernel32')
        u.GetClipboardSequenceNumber.restype = wintypes.DWORD
        u.IsClipboardFormatAvailable.argtypes, u.IsClipboardFormatAvailable.restype = [wintypes.UINT], wintypes.BOOL
        u.OpenClipboard.argtypes, u.OpenClipboard.restype = [wintypes.HWND], wintypes.BOOL
        u.SetClipboardData.argtypes, u.SetClipboardData.restype = [wintypes.UINT, wintypes.HANDLE], wintypes.HANDLE
        u.GetActiveWindow.restype = wintypes.HWND
        u.EmptyClipboard.restype = wintypes.BOOL
        u.CloseClipboard.restype = wintypes.BOOL
        k.GlobalAlloc.argtypes, k.GlobalAlloc.restype = [wintypes.UINT, ctypes.c_size_t], wintypes.HANDLE
        k.GlobalLock.argtypes, k.GlobalLock.restype = [wintypes.HANDLE], ctypes.c_void_p
        k.GlobalUnlock.argtypes, k.GlobalUnlock.restype = [wintypes.HANDLE], wintypes.BOOL
        k.GlobalFree.argtypes, k.GlobalFree.restype = [wintypes.HANDLE], wintypes.HANDLE
        self.u, self.k = u, k

    def sequence(self):
        return int(self.u.GetClipboardSequenceNumber())

    def has_image(self):
        return bool(self.u.IsClipboardFormatAvailable(self.CF_DIB) or self.u.IsClipboardFormatAvailable(self.CF_DIBV5))

    def write_dib(self, image):
        """CF_DIB 32 bits (BITMAPINFOHEADER + lignes de bas en haut) ; vrai si le presse-papiers a pris l'image."""
        import struct
        from PySide6.QtGui import QImage
        img = image.convertToFormat(QImage.Format_RGB32)
        w, h, stride = img.width(), img.height(), img.bytesPerLine()
        rows = bytes(img.constBits())
        body = b''.join(rows[y * stride:y * stride + w * 4] for y in range(h - 1, -1, -1))
        data = struct.pack('<IiiHHIIiiII', 40, w, h, 1, 32, 0, len(body), 0, 0, 0, 0) + body
        for _ in range(ATTEMPTS):
            if self.u.OpenClipboard(self.u.GetActiveWindow()):
                break
            time.sleep(0.02)
        else:
            return False
        handle = None
        try:
            self.u.EmptyClipboard()
            handle = self.k.GlobalAlloc(self.GMEM_MOVEABLE, len(data))
            ptr = self.k.GlobalLock(handle) if handle else None
            if not ptr:
                return False
            self.ct.memmove(ptr, data, len(data))
            self.k.GlobalUnlock(handle)
            if self.u.SetClipboardData(self.CF_DIB, handle):
                handle = None  # propriété du système
                return True
            return False
        finally:
            if handle:
                self.k.GlobalFree(handle)
            self.u.CloseClipboard()


def default_api():
    if sys.platform != 'win32':
        return None
    try:
        return Win32Clipboard()
    except Exception as error:
        qWarning(f'capture: API presse-papiers Win32 indisponible : {error!r}')
        return None


def try_copy(clipboard, image, api=None):
    """Une tentative : Qt pose l'image ; vrai si le numéro de séquence a changé et qu'un format image est présent (api), sinon si
    l'image relue a la même taille. Avec `api`, une écriture CF_DIB directe sert de repli."""
    try:
        before = api.sequence() if api else 0
        clipboard.setImage(image)
        if api:
            if api.sequence() != before and api.has_image():
                return True
            return bool(api.write_dib(image))
        back = clipboard.image()
        return (not back.isNull()) and back.width() == image.width() and back.height() == image.height()
    except Exception as error:
        qWarning(f'capture: presse-papiers : {error!r}')
        return False


def copy_with_retry(clipboard, image, done, attempts=ATTEMPTS, delay_ms=RETRY_MS, attempt=1, api=None):
    """Appelle done(True) dès que la copie est vérifiée ; sinon réessaie par coups de minuteur uniques (jamais d'attente active)
    puis done(False) après `attempts` essais."""
    if try_copy(clipboard, image, api):
        done(True)
    elif attempt >= attempts:
        done(False)
    else:
        QTimer.singleShot(delay_ms, lambda: copy_with_retry(clipboard, image, done, attempts, delay_ms, attempt + 1, api))
