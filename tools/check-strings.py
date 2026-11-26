"""Checks the UI translations: every L.T/L.F key and every {l:T '...'} in XAML must have an
(pt, it, en) entry in src/MMTerminal/Core/Strings/*.cs, with the same {n} placeholders.
Also lists string literals that still look like untranslated Portuguese UI text.

    python tools/check-strings.py
"""
import os
import re
import sys

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'src', 'MMTerminal')
CS_STR = r'"((?:[^"\\]|\\.)*)"'
USE_CS = re.compile(r'\bL\.[TF]\(\s*' + CS_STR)
USE_XAML = re.compile(r"\{l:T\s+'((?:[^'\\]|\\.)*)'\s*\}")
ENTRY = re.compile(r'\(\s*' + CS_STR + r'\s*,\s*' + CS_STR + r'\s*,\s*' + CS_STR + r'\s*\)', re.S)
PLACEHOLDER = re.compile(r'\{(\d+)[^}]*\}')
# Portuguese-looking text: accented letters or common words.
PT_HINT = re.compile(r'[ãõçáéíóúâêôà]|\b(?:não|sessão|sessões|senha|pasta|arquivo|abrir|fechar|excluir|conectar|'
                     r'nova|novo|salvar|cancelar|erro|falha|usuário|servidor|todas|todos|para|com)\b', re.I)


def walk(exts):
    for root, dirs, files in os.walk(ROOT):
        dirs[:] = [d for d in dirs if d not in ('bin', 'obj')]
        for f in files:
            if f.endswith(exts):
                yield os.path.join(root, f)


def unescape_cs(s):
    return s.replace('\\"', '"').replace('\\n', '\n').replace('\\\\', '\\')


def main():
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    entries = {}
    dupes = []
    strings_dir = os.path.join(ROOT, 'Core', 'Strings')
    for path in walk(('.cs',)):
        if not path.startswith(strings_dir):
            continue
        text = open(path, encoding='utf-8-sig').read()
        for m in ENTRY.finditer(text):
            pt, it, en = (unescape_cs(g) for g in m.groups())
            if pt in entries and entries[pt] != (it, en):
                dupes.append(pt)
            entries[pt] = (it, en)

    used = {}
    for path in walk(('.cs',)):
        if path.startswith(strings_dir):
            continue
        for m in USE_CS.finditer(open(path, encoding='utf-8-sig').read()):
            used.setdefault(unescape_cs(m.group(1)), path)
    for path in walk(('.xaml',)):
        for m in USE_XAML.finditer(open(path, encoding='utf-8-sig').read()):
            key = m.group(1).replace("\\'", "'").replace('&#x0a;', '\n').replace('&#10;', '\n').replace('&amp;', '&').replace('&quot;', '"').replace('&lt;', '<').replace('&gt;', '>')
            used.setdefault(key, path)

    problems = 0
    for key, path in sorted(used.items(), key=lambda kv: kv[1]):
        if key not in entries:
            print(f'MISSING  {os.path.relpath(path, ROOT)}: {key!r}')
            problems += 1
            continue
        it, en = entries[key]
        want = sorted(PLACEHOLDER.findall(key))
        for lang, tr in (('it', it), ('en', en)):
            if not tr.strip():
                print(f'EMPTY {lang} {key!r}')
                problems += 1
            elif sorted(PLACEHOLDER.findall(tr)) != want:
                print(f'PLACEHOLDERS {lang} {key!r} -> {tr!r}')
                problems += 1
    for d in sorted(set(dupes)):
        print(f'CONFLICTING DUPLICATE {d!r}')
        problems += 1

    # Leftovers: Portuguese literals not passed through L.
    if '--leftovers' in sys.argv:
        for path in walk(('.cs',)):
            if path.startswith(strings_dir):
                continue
            for n, line in enumerate(open(path, encoding='utf-8-sig'), 1):
                s = line.strip()
                if s.startswith('//') or s.startswith('///') or 'Log.' in line or 'L.T(' in line or 'L.F(' in line:
                    continue
                for m in re.finditer(r'\$?' + CS_STR, line):
                    if PT_HINT.search(m.group(1)):
                        print(f'LEFTOVER {os.path.relpath(path, ROOT)}:{n}: {m.group(0)}')
        for path in walk(('.xaml',)):
            for n, line in enumerate(open(path, encoding='utf-8-sig'), 1):
                for m in re.finditer(r'(?:Text|Content|ToolTip|Header|Title|Tag)="([^"{]*)"', line):
                    if PT_HINT.search(m.group(1)):
                        print(f'LEFTOVER {os.path.relpath(path, ROOT)}:{n}: {m.group(0)}')

    print(f'{len(used)} keys used, {len(entries)} entries, {problems} problems')
    return 1 if problems else 0


if __name__ == '__main__':
    sys.exit(main())
