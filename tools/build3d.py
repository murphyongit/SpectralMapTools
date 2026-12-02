import json, re, sys, os
src = open('pub/index.html').read() if not os.path.exists('data3d.json') else None
if src is not None:
    D = json.loads(re.search(r'const DATA = (\{.*?\});\n', src).group(1)); D.pop('paths', None)
    json.dump(D, open('data3d.json', 'w'))
D = json.load(open('data3d.json'))
pf = sys.argv[1] if len(sys.argv) > 1 else None
if pf and os.path.exists(pf): D['paths'] = json.load(open(pf))
t = open('template3d.html').read()
assert '/*DATA*/null' in t
open('pub/index.html', 'w').write(t.replace('/*DATA*/null', json.dumps(D, separators=(',', ':'))))
print('built', os.path.getsize('pub/index.html') // 1024, 'KB', 'paths' in D)
