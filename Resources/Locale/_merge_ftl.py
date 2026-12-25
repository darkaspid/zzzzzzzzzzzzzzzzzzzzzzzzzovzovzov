import os, sys

LOCALE = os.path.dirname(os.path.abspath(__file__))

def parse_keys(path):
    keys = set()
    if not os.path.exists(path):
        return keys
    for line in open(path, encoding='utf-8', errors='replace'):
        s = line.strip()
        if s and not s.startswith(('#', '-')) and '=' in s:
            keys.add(s.split('=', 1)[0].strip())
    return keys

def fragment_keys(frag):
    keys = []
    for line in frag.splitlines():
        s = line.strip()
        if s and not s.startswith(('#', '-')) and '=' in s:
            keys.append(s.split('=', 1)[0].strip())
    return keys

def merge(fragment_path, rel):
    frag = open(fragment_path, encoding='utf-8').read().strip()
    target = os.path.join(LOCALE, 'ru-RU', rel)
    os.makedirs(os.path.dirname(target), exist_ok=True)
    existing = parse_keys(target)
    new_keys = fragment_keys(frag)
    dups = [k for k in new_keys if k in existing]
    if dups:
        print(f"DUP KEYS in {rel}: {dups}")
        frag_lines = frag.splitlines()
        out = []
        skip_key = None
        for line in frag_lines:
            s = line.strip()
            if s and not s.startswith(('#', '-')) and '=' in s:
                skip_key = s.split('=', 1)[0].strip() if s.split('=', 1)[0].strip() in dups else None
                if skip_key:
                    continue
            if skip_key is None:
                out.append(line)
        frag = "\n".join(out).strip()
    if not frag:
        print(f"NOTHING TO ADD {rel}")
        return
    if not os.path.exists(target):
        with open(target, 'w', encoding='utf-8', newline='\n') as f:
            f.write(frag + "\n")
    else:
        with open(target, 'a', encoding='utf-8', newline='\n') as f:
            f.write("\n" + frag + "\n")
    print(f"OK {rel}: +{len(fragment_keys(frag))} keys")

if __name__ == '__main__':
    merge(sys.argv[1], sys.argv[2])
