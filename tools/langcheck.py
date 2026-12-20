"""Checks lang/<code>.json against every Ukrainian string in the sources (via i18n.py keys) and merges additions.
Usage: python langcheck.py [additions.json]   — additions: {"<ukrainian>": {"en": "...", "de": "...", ...}}"""
import json, re, glob, os, sys, subprocess
os.chdir(os.path.join(os.path.dirname(__file__), '..'))
files = ['MainWindow.xaml', 'Installer/SetupWindow.xaml'] + [f for f in glob.glob('*.cs') + glob.glob('Installer/*.cs') if not f.endswith('Loc.cs')]
subprocess.run([sys.executable, '-I', 'tools/i18n.py', 'keys', 'lang/_keys.json', *files], check=True, stdout=subprocess.DEVNULL)
keys = json.load(open('lang/_keys.json', encoding='utf-8'))
add = json.load(open(sys.argv[1], encoding='utf-8')) if len(sys.argv) > 1 else {}
ph = lambda s: sorted(re.findall(r'\{\d+[^}]*\}', s))
bad = 0
for path in sorted(glob.glob('lang/*.json')):
    code = os.path.basename(path)[:-5]
    if code.startswith('_'): continue
    d = json.load(open(path, encoding='utf-8'))
    for uk, tr in add.items():
        if code in tr: d[uk] = tr[code]
    d = {k: d[k] for k in keys if k in d}  # drop strings no longer used, keep source order
    missing = [k for k in keys if k not in d]
    wrong = [k for k in d if ph(k) != ph(d[k])]
    if missing or wrong: bad += 1; print(code, 'MISSING', missing[:5], 'PLACEHOLDERS', wrong[:5])
    json.dump(d, open(path, 'w', encoding='utf-8'), ensure_ascii=False, indent=0)
    print(code, len(d), '/', len(keys))
sys.exit(1 if bad else 0)
