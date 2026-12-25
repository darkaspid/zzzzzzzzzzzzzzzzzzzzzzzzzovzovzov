import os, sys

LOCALE = os.path.dirname(os.path.abspath(__file__))

def ru_keys(rel):
    path = os.path.join(LOCALE, 'ru-RU', rel)
    keys = set()
    if not os.path.exists(path):
        return keys
    for line in open(path, encoding='utf-8', errors='replace'):
        s = line.strip()
        if s and not s.startswith(('#', '-')) and '=' in s:
            keys.add(s.split('=', 1)[0].strip())
    return keys

def dump(rel):
    en_path = os.path.join(LOCALE, 'en-US', rel)
    have = ru_keys(rel)
    lines = open(en_path, encoding='utf-8', errors='replace').read().splitlines()
    i = 0
    out = []
    while i < len(lines):
        line = lines[i]
        s = line.strip()
        is_key = s and not s.startswith(('#', '-')) and '=' in s and not line.startswith((' ', '\t'))
        if is_key:
            key = s.split('=', 1)[0].strip()
            block = [line]
            j = i + 1
            while j < len(lines) and (lines[j].startswith((' ', '\t')) or (lines[j].strip() and not lines[j].lstrip().startswith('#') and '=' not in lines[j].lstrip() and lines[j].strip() == '')):
                # continuation: indented lines belong to message
                if lines[j].startswith((' ', '\t')):
                    block.append(lines[j]); j += 1; continue
                break
            if key not in have:
                out.extend(block)
            i = j
        else:
            i += 1
    print('\n'.join(out))

if __name__ == '__main__':
    dump(sys.argv[1])
