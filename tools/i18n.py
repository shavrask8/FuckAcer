"""Wraps every Ukrainian string literal in C# sources into L.T("…") / L.F("…{0}…", args) and collects the keys.
Usage: python i18n.py convert <files…>   |   python i18n.py keys <out.json> <files…/xaml…>"""
import re, sys, json, xml.etree.ElementTree as ET
CYR = re.compile('[А-Яа-яІіЇїЄєҐґ]')

def scan_string(s, i):
    """s[i] starts a literal ($, @, $@, @$ or "). Returns (end index exclusive, kind, body start, body end)."""
    j = i; interp = verb = False
    while s[j] in '$@':
        interp |= s[j] == '$'; verb |= s[j] == '@'; j += 1
    assert s[j] == '"'
    k = j + 1; depth = 0
    while True:
        c = s[k]
        if interp and depth == 0 and c == '{':
            if s[k+1] == '{': k += 2; continue
            depth = 1; k += 1; continue
        if interp and depth > 0:
            if c in '"' or (c in '$@' and s[k+1:k+3].lstrip('$@').startswith('"')):
                end = scan_string(s, k)[0]; k = end; continue
            if c == "'": k = s.index("'", k + 2) + 1 if s[k+1] != '\\' else s.index("'", k + 3) + 1; continue
            if c == '{': depth += 1
            elif c == '}': depth -= 1
            k += 1; continue
        if interp and c == '}' and s[k+1] == '}': k += 2; continue
        if verb:
            if c == '"':
                if s[k+1] == '"': k += 2; continue
                return k + 1, (interp, verb), j + 1, k
        else:
            if c == '\\': k += 2; continue
            if c == '"': return k + 1, (interp, verb), j + 1, k
        k += 1

def split_holes(body):
    """Interpolated body → (format template, [hole expressions])."""
    out = []; args = []; k = 0
    while k < len(body):
        c = body[k]
        if c == '{' and body[k+1:k+2] == '{': out.append('{{'); k += 2; continue
        if c == '}' and body[k+1:k+2] == '}': out.append('}}'); k += 2; continue
        if c == '{':
            depth = 1; m = k + 1; paren = 0; fmt_at = None
            while True:
                ch = body[m]
                if ch == '"' or (ch in '$@' and body[m+1:m+3].lstrip('$@').startswith('"')):
                    m = scan_string(body, m)[0]; continue
                if ch == "'": m = body.index("'", m + 2) + 1 if body[m+1] != '\\' else body.index("'", m + 3) + 1; continue
                if ch in '([': paren += 1
                elif ch in ')]': paren -= 1
                elif ch == '{': depth += 1
                elif ch == '}':
                    depth -= 1
                    if depth == 0: break
                elif ch in ':,' and paren == 0 and depth == 1 and fmt_at is None: fmt_at = m
                m += 1
            expr = body[k+1:fmt_at if fmt_at is not None else m]
            spec = body[fmt_at:m] if fmt_at is not None else ''
            out.append('{%d%s}' % (len(args), spec)); args.append(convert(expr.strip()))
            k = m + 1; continue
        out.append(c); k += 1
    return ''.join(out), args

def convert(src):
    res = []; i = 0; n = len(src)
    while i < n:
        c = src[i]
        if src.startswith('//', i): e = src.find('\n', i); e = n if e < 0 else e; res.append(src[i:e]); i = e; continue
        if src.startswith('/*', i): e = src.index('*/', i) + 2; res.append(src[i:e]); i = e; continue
        if c == "'":
            e = src.index("'", i + 2) + 1 if src[i+1] != '\\' else src.index("'", i + 3) + 1
            res.append(src[i:e]); i = e; continue
        if c == '"' or (c in '$@' and src[i+1:i+3].lstrip('$@').startswith('"')):
            end, (interp, verb), b0, b1 = scan_string(src, i)
            lit = src[i:end]; body = src[b0:b1]
            prev = src[max(0, i-5):i]
            if CYR.search(body) and not prev.endswith('L.T(') and not prev.endswith('L.F('):
                if interp:
                    tmpl, args = split_holes(body)
                    q = ('@' if verb else '') + '"' + tmpl + '"'
                    res.append(f'L.F({q}, {", ".join(args)})' if args else f'L.T({q})')
                else:
                    res.append(f'L.T({lit})')
            else:
                res.append(lit if not interp else lit)  # untouched
            i = end; continue
        res.append(c); i += 1
    return ''.join(res)

def unescape(body, verb):
    if verb: return body.replace('""', '"')
    return re.sub(r'\\(u[0-9a-fA-F]{4}|.)', lambda m: chr(int(m.group(1)[1:], 16)) if m.group(1)[0] == 'u' else {'n': '\n', 't': '\t', 'r': '\r', '0': '\0'}.get(m.group(1), m.group(1)), body)

def keys_cs(src):
    for m in re.finditer(r'L\.[TF]\((@?)"', src):
        end, (interp, verb), b0, b1 = scan_string(src, m.start(1))
        yield unescape(src[b0:b1], verb)

def keys_xaml(path):
    for el in ET.parse(path).iter():
        for a, v in el.attrib.items():
            if CYR.search(v) and a.split('}')[-1] in ('Text', 'Content', 'Header', 'ToolTip', 'AutomationProperties.Name', 'Title', 'Description'):
                yield v
        if el.text and CYR.search(el.text) and el.tag.split('}')[-1] in ('Run', 'TextBlock', 'ComboBoxItem'): yield el.text.strip()

if __name__ == '__main__':
    if sys.argv[1] == 'convert':
        for f in sys.argv[2:]:
            s = open(f, encoding='utf-8').read(); t = convert(s)
            if t != s: open(f, 'w', encoding='utf-8').write(t); print('converted', f)
    else:
        keys = []
        for f in sys.argv[3:]:
            ks = keys_xaml(f) if f.endswith('.xaml') else keys_cs(open(f, encoding='utf-8').read())
            for k in ks:
                if k not in keys: keys.append(k)
        json.dump(keys, open(sys.argv[2], 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
        print(len(keys), 'keys')
