# Python 3.12 / capture_errors.py / Erreur de capture dont le message (français, traduisible) s'affiche tel quel à l'utilisateur.


class CaptureError(ValueError):
    """Erreur dont le message s'affiche à l'utilisateur ; toute autre exception donne le message générique et reste dans frontend.log."""
