#!/usr/bin/env python3
"""Prepares a published build for deployment to a static web server.

Usage: python3 pack.py <published folder or its wwwroot> [output folder]

- Compresses the large files. main.js decompresses them, so the server does not have to support compression.
- Replaces the names of home folders in the compiled files, because compilers embed the build path, which can contain a user name.
- Adds the header configuration for Netlify, Cloudflare Pages and Apache, and .nojekyll for GitHub Pages.
- Adds serve.py, the README and the license files."""
import base64, gzip, hashlib, os, re, shutil, subprocess, sys

HEADERS = {'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Embedder-Policy': 'require-corp'}

# Home folders in UTF-8 text. Excluded: /home/web_user, which the app uses in the browser, and the accounts of GitHub and Azure build machines.
HOMES = rb'(/home/|/Users/|[A-Za-z]:[/\\]+Users[/\\]+)(?!(?:web_user|runner|vsts)(?![\w.-]))([^/\\\x00-\x1f"\'<>|:*?{}]{1,64})(?=[/\\])'
# The same in UTF-16, the encoding of .NET string literals. A first byte of 0 or 1 marks the end of a literal, not a character.
WIDE_HOMES = (rb'((?:/\0h\0o\0m\0e\0/\0)|(?:/\0U\0s\0e\0r\0s\0/\0)|(?:[A-Za-z]\0:\0(?:[/\\]\0)+U\0s\0e\0r\0s\0(?:[/\\]\0)+))'
              rb'(?!(?:w\0e\0b\0_\0u\0s\0e\0r\0|r\0u\0n\0n\0e\0r\0|v\0s\0t\0s\0)(?![\w.-]\0))((?:(?![/\\\x00-\x1f"\'<>|:*?{}]\0)[\x02-\xff][\0-\xff]){1,64})(?=[/\\]\0)')

def nameless(data):
    """Replaces each letter of a home folder's name with an x. The length must not change, because the files contain offsets."""
    data = re.sub(HOMES, lambda m: m[1] + b'x' * len(m[2]), data)
    return re.sub(WIDE_HOMES, lambda m: m[1] + b'x\0' * (len(m[2]) // 2), data)

def sha(data): return 'sha256-' + base64.b64encode(hashlib.sha256(data).digest()).decode()

def main(source, target):
    if os.path.isdir(os.path.join(source, 'wwwroot')): source = os.path.join(source, 'wwwroot')
    if target:
        if os.path.isdir(target) and os.listdir(target) and not os.path.isdir(os.path.join(target, '_framework')): sys.exit(f'{target} contains other files. Choose an empty folder.')
        shutil.rmtree(target, ignore_errors=True); shutil.copytree(source, target)
    else: target = source
    framework = os.path.join(target, '_framework')
    changed = {}
    for name in sorted(os.listdir(framework)):
        path = os.path.join(framework, name)
        if not name.endswith(('.wasm', '.dat')): continue
        with open(path, 'rb') as f: before = f.read()
        after = nameless(before)
        if after != before:
            changed[sha(before)] = sha(after)
            with open(path, 'wb') as f: f.write(after)
        if shutil.which('7z'): subprocess.run(['7z', 'a', '-tgzip', '-mx=9', '-bso0', '-bsp0', path + '.packed.gz', path], check=True); os.replace(path + '.packed.gz', path + '.packed')
        else:
            with open(path, 'rb') as plain, open(path + '.packed', 'wb') as out: out.write(gzip.compress(plain.read(), 9, mtime=0))
        os.remove(path)
    # Update the hashes in dotnet.js, which the app uses to verify its files.
    if changed:
        listing = os.path.join(framework, 'dotnet.js')
        with open(listing, encoding='utf-8') as f: script = f.read()
        for old, new in changed.items():
            if old not in script: sys.exit(f'{listing} does not list a modified file')
            script = script.replace(old, new)
        with open(listing, 'w', encoding='utf-8') as f: f.write(script)
    # The runtime compiles WebAssembly modules from shared memory, which Firefox does not accept. Pass a copy instead.
    runtime = os.path.join(framework, 'dotnet.runtime.js')
    with open(runtime, encoding='utf-8') as f: script = f.read()
    with open(runtime, 'w', encoding='utf-8') as f: f.write(re.sub(r'new WebAssembly\.Module\((\w+)\)', r'new WebAssembly.Module(\1.slice())', script))
    index = os.path.join(target, 'index.html')
    with open(index, encoding='utf-8') as f: page = f.read()
    if 'data-packed' not in page:
        with open(index, 'w', encoding='utf-8') as f: f.write(page.replace('<html ', '<html data-packed ', 1))
    # _headers is read by Netlify and Cloudflare Pages, .htaccess by Apache.
    with open(os.path.join(target, '_headers'), 'w') as f: f.write('/*\n' + ''.join(f'  {name}: {value}\n' for name, value in HEADERS.items()))
    with open(os.path.join(target, '.htaccess'), 'w') as f: f.write(''.join(f'Header always set {name} "{value}"\n' for name, value in HEADERS.items()) + 'AddType application/wasm .wasm\nAddType text/javascript .js .mjs\n')
    # Without .nojekyll, GitHub Pages omits folders whose names start with an underscore, such as _framework.
    open(os.path.join(target, '.nojekyll'), 'w').close()
    here = os.path.dirname(os.path.abspath(__file__))
    for name, path in (('serve.py', 'serve.py'), ('README.md', 'README.md'), ('THIRD-PARTY-NOTICES.txt', 'THIRD-PARTY-NOTICES.txt'), ('LICENSE.txt', '../LICENSE')):
        shutil.copy(os.path.join(here, path), os.path.join(target, name))
    size = sum(os.path.getsize(os.path.join(folder, name)) for folder, _, names in os.walk(target) for name in names)
    print(f'{target}: {size / 1e6:.1f} MB')

if __name__ == '__main__':
    if len(sys.argv) not in (2, 3): sys.exit(__doc__)
    main(sys.argv[1].rstrip('/'), sys.argv[2] if len(sys.argv) == 3 else None)
