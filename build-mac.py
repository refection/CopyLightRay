# Arma dist/CopyLightRay-mac.zip desde mac/ (más las licencias y el aviso legal).
# El script fuente está en castellano (mac/CopyLightRay-es.command); la versión en inglés, que es la
# que se abre por defecto (CopyLightRay.command), se genera acá reemplazando los textos con las tablas
# i18n/mac-en.txt (propios de Mac) e i18n/en.txt (los mismos de Windows).
# Usa zipfile y no Compress-Archive porque hay que guardar el permiso de ejecución (755) de los
# .command: el Archive Utility de macOS lo respeta al descomprimir.
#   python -I build-mac.py
import pathlib
import re
import time
import zipfile

root = pathlib.Path(__file__).resolve().parent


def unescape(s):
    return re.sub(r'\\(u[0-9A-Fa-f]{4}|.)', lambda m: chr(int(m.group(1)[1:], 16)) if m.group(1)[0] == 'u' and len(m.group(1)) == 5
                  else {'n': '\n', 't': '\t', 'r': '\r'}.get(m.group(1), m.group(1)), s)


def table(path, escaped):
    pairs = []
    for line in path.read_text(encoding="utf-8").splitlines():
        if not line or line.startswith("#") and "\t" not in line:
            continue
        if "\t" not in line:
            continue
        es, en = line.split("\t", 1)
        if escaped:
            es, en = unescape(es), unescape(en)
            # los editores borran espacios finales: la traducción termina igual que el original
            pad = len(es) - len(es.rstrip(" ")) - (len(en) - len(en.rstrip(" ")))
            en += " " * max(0, pad)
        pairs.append((es, en))
    return pairs


def english(src):
    pairs = table(root / "i18n" / "mac-en.txt", False) + table(root / "i18n" / "en.txt", True)
    pairs = [(es, en) for es, en in pairs if es and "\n" not in es]
    pairs.sort(key=lambda p: len(p[0]), reverse=True)  # primero los más largos
    for es, en in pairs:
        if len(es.strip()) >= 8 or es.startswith('"'):
            src = src.replace(es, en)
        else:
            # textos cortos: solo cuando son un texto completo entre comillas, para no romper código
            src = src.replace('"' + es + '"', '"' + en + '"')
    return src


es_src = (root / "mac" / "CopyLightRay-es.command").read_text(encoding="utf-8").replace("\r\n", "\n")
en_src = english(es_src)
assert 'SCRIPT_LANG="en"' in en_src, "no se generó la versión en inglés"

files = [
    ("CopyLightRay.command", en_src.encode("utf-8"), 0o755),
    ("CopyLightRay-es.command", es_src.encode("utf-8"), 0o755),
    ("LEEME.txt", (root / "mac" / "LEEME.txt").read_bytes(), 0o644),
    ("LICENSE", (root / "LICENSE").read_bytes(), 0o644),
    ("rclone-COPYING.txt", (root / "licencias" / "rclone-COPYING.txt").read_bytes(), 0o644),
    ("LEGAL-NOTICE.txt", (root / "licencias" / "LEGAL-NOTICE.txt").read_bytes(), 0o644),
    ("AVISO-LEGAL.txt", (root / "licencias" / "AVISO-LEGAL.txt").read_bytes(), 0o644),
]
if (root / "mac" / "README.txt").exists():
    files.append(("README.txt", (root / "mac" / "README.txt").read_bytes(), 0o644))

# también queda la versión en inglés generada, para revisarla o probarla
(root / "obj").mkdir(exist_ok=True)
(root / "obj" / "CopyLightRay.command").write_text(en_src, encoding="utf-8", newline="\n")

out = root / "dist" / "CopyLightRay-mac.zip"
out.parent.mkdir(exist_ok=True)
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
    for name, data, mode in files:
        # Saltos de línea de Unix: con CRLF bash falla con "$'\r': command not found".
        info = zipfile.ZipInfo("CopyLightRay-mac/" + name, time.localtime()[:6])
        info.create_system = 3  # Unix, para que se lean los permisos
        info.external_attr = (0o100000 | mode) << 16
        info.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(info, data.replace(b"\r\n", b"\n"))

print(out, out.stat().st_size, "bytes")
