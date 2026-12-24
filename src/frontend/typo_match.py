# Python 3.12. Tolérance aux fautes de frappe : distance d'édition avec transposition de deux lettres voisines.
import functools, re


def allowed(word):
    # Aucune faute sous 4 caractères, une de 4 à 7, deux à partir de 8.
    return 0 if len(word) < 4 else 1 if len(word) < 8 else 2


def _mask(word):
    bits = 0
    for char in word:
        bits |= 1 << (ord(char) & 63)
    return bits


@functools.lru_cache(maxsize=4096)
def _words(name):
    # name est déjà passé par fold().
    return tuple((word, _mask(word)) for word in re.findall(r'[^\W_]+', name))


def distances(typed, word):
    # Dernière ligne de la matrice : distance entre « typed » et chaque début de « word ».
    before, previous = None, list(range(len(word) + 1))
    for i, char in enumerate(typed, 1):
        current = [i]
        for j, other in enumerate(word, 1):
            cost = min(previous[j] + 1, current[j - 1] + 1, previous[j - 1] + (char != other))
            if i > 1 and j > 1 and char == word[j - 2] and typed[i - 2] == other:
                cost = min(cost, before[j - 2] + 1)
            current.append(cost)
        before, previous = previous, current
    return previous


def _word_cost(typed, mask, limit, words):
    best = None
    for word, bits in words:
        if word.startswith(typed):
            return 0
        if not limit or len(word) < len(typed) - limit or bin(mask & ~bits).count('1') > limit:
            continue
        row = distances(typed, word[: len(typed) + limit])
        cost = None
        if len(word) <= len(typed) + limit and row[-1] <= limit:
            cost = row[-1]  # mot entier
        else:
            # Début du mot pendant la saisie ; les mots courts ne gagnent rien à être raccourcis.
            start = len(typed) - (1 if len(typed) >= 6 else 0)
            prefix = min(row[start:], default=limit + 1)
            if prefix <= limit:
                cost = prefix + 0.5
        if cost is not None and (best is None or cost < best):
            best = cost
    return best


def typo_cost(typed_words, name):
    # Coût total si chaque mot saisi trouve un mot du nom dans sa tolérance, sinon None.
    words = _words(name)
    total = 0
    for typed in typed_words:
        cost = _word_cost(typed, _mask(typed), allowed(typed), words)
        if cost is None:
            return None
        total += cost
    return total or None
