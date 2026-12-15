#!/usr/bin/env python3
"""Fast, offline checks of a Git-tracked Unity project (not a Unity build)."""
from pathlib import Path, PurePosixPath
import json
import re
import subprocess
import sys

REQUIRED = (
    'ProjectSettings/ProjectVersion.txt', 'ProjectSettings/ProjectSettings.asset',
    'ProjectSettings/UnityConnectSettings.asset', 'Packages/manifest.json',
    'Packages/packages-lock.json', '.gitignore', '.gitattributes', 'PUBLICATION.md',
    'ThirdPartyNotices/Unity-URP-Template.md',
)
FORBIDDEN_ROOTS = {
    'library', 'temp', 'obj', 'logs', 'usersettings', 'build', 'builds',
    'bin', 'out', 'memorycaptures', 'recordings', 'pipelineTest'.lower(),
    '.codex', '.ssh', '.aws', '.vs', '.vscode', '.idea',
}
SECRET_SUFFIXES = {'.ulf', '.alf', '.lic', '.keystore', '.jks', '.p12', '.pfx', '.pem', '.key', '.mobileprovision'}
LFS_HEADER = b'version https://git-lfs.github.com/spec/v1\n'
GUID = re.compile(r'^guid:\s*([0-9a-fA-F]{32})\s*$', re.MULTILINE)
SECRET = re.compile(r'-----BEGIN (?:RSA |EC |OPENSSH |DSA )?PRIVATE KEY-----|\b(?:ghp_|github_pat_|gho_|ghs_)[a-zA-Z0-9_]{20,}\b|\bAKIA[A-Z0-9]{16}\b')
TEXT_EXTS = {'.cs', '.py', '.md', '.txt', '.json', '.xml', '.yml', '.yaml', '.shader', '.hlsl', '.asset', '.unity', '.prefab', '.meta', '.inputactions'}


def tracked_paths(root):
    result = subprocess.run(['git', 'ls-files', '-z'], cwd=root, check=True, stdout=subprocess.PIPE)
    return sorted(p.decode('utf-8', 'surrogateescape') for p in result.stdout.split(b'\0') if p)


def validate(root, paths):
    root = Path(root)
    paths = set(paths)
    issues = []
    lfs_pointers = 0
    guids = {}
    directories = {str(parent) for name in paths for parent in PurePosixPath(name).parents}
    for name in REQUIRED:
        if name not in paths or not (root / name).is_file():
            issues.append(f'missing required tracked file: {name}')

    for name in sorted(paths):
        p = PurePosixPath(name)
        parts = tuple(s.lower() for s in p.parts)
        f = root / name
        if p.is_absolute() or '..' in p.parts or not p.parts:
            issues.append(f'invalid path: {name}')
            continue
        if (parts[0] in FORBIDDEN_ROOTS or parts[0] == 'pipelinetest.meta'
                or parts[:2] in {('assets', 'pipelinetest'), ('assets', 'pipelinetest.meta')}
                or 'secrets' in parts or p.suffix.lower() in SECRET_SUFFIXES
                or (p.name.startswith('.env') and p.name != '.env.example')
                or p.name in {'.npmrc', '.upmconfig.toml', 'credentials.json'}):
            issues.append(f'forbidden tracked path: {name}')
        if f.is_symlink() or not f.is_file():
            issues.append(f'tracked path is not a normal file: {name}')
            continue
        with f.open('rb') as stream:
            prefix = stream.read(256)
        is_lfs = prefix.startswith(LFS_HEADER)
        if is_lfs:
            lfs_pointers += 1
        elif f.stat().st_size >= 100 * 1024 * 1024:
            # A hydrated LFS working-tree file is not necessarily a violation.
            attr = subprocess.run(['git', 'check-attr', 'filter', '--', name], cwd=root,
                                  text=True, capture_output=True)
            if attr.returncode != 0 or not attr.stdout.rstrip().endswith(': lfs'):
                issues.append(f'large file without LFS filter: {name}')
        if name.startswith('Assets/'):
            if name.endswith('.meta'):
                target = name[:-5]
                if target not in paths and target not in directories:
                    issues.append(f'orphan asset metadata: {name}')
                if not is_lfs:
                    match = GUID.search(f.read_text(encoding='utf-8-sig', errors='replace'))
                    if not match:
                        issues.append(f'invalid or absent meta GUID: {name}')
                    else:
                        guid = match.group(1).lower()
                        if guid in guids:
                            issues.append(f'duplicate metadata GUID: {guids[guid]} and {name}')
                        guids[guid] = name
            else:
                if name + '.meta' not in paths:
                    issues.append(f'missing tracked asset metadata: {name}.meta')
                for parent in p.parents:
                    if parent == PurePosixPath('Assets'):
                        break
                    if str(parent) + '.meta' not in paths:
                        issues.append(f'missing tracked folder metadata: {parent}.meta')
        if not is_lfs and p.suffix.lower() in TEXT_EXTS and f.stat().st_size <= 2 * 1024 * 1024:
            # Avoid printing matched values. Narrow heuristic; manual review is still required.
            content = f.read_text(encoding='utf-8-sig', errors='replace')
            if SECRET.search(content):
                issues.append(f'possible credential pattern: {name}')

    def read(name):
        return (root / name).read_text(encoding='utf-8-sig')

    try:
        version = read('ProjectSettings/ProjectVersion.txt')
        if not re.search(r'^m_EditorVersion: 6000\.7\.0f1\s*$', version, re.MULTILINE):
            issues.append('unexpected Unity version; review pinned development baseline')
    except (OSError, UnicodeError):
        issues.append('cannot read editor version')
    try:
        manifest = json.loads(read('Packages/manifest.json'))
        lock = json.loads(read('Packages/packages-lock.json'))
        for package, expected in [('com.unity.render-pipelines.universal', '17.7.0'), ('com.unity.pipeline', '1.1.0')]:
            if manifest.get('dependencies', {}).get(package) != expected:
                issues.append(f'unexpected manifest version: {package}')
            if lock.get('dependencies', {}).get(package, {}).get('version') != expected:
                issues.append(f'unexpected lock version: {package}')
    except (OSError, UnicodeError, ValueError, AttributeError, TypeError):
        issues.append('manifest or package lock is not valid expected JSON')
    try:
        settings = read('ProjectSettings/ProjectSettings.asset')
        for key in ('cloudProjectId', 'organizationId'):
            # Match on the same line only; blank values must not consume following keys.
            m = re.search(rf'^[ \t]*{key}:[ \t]*([^\r\n]*)$', settings, re.MULTILINE)
            if not m or m.group(1).strip().strip('"\''):
                issues.append(f'Unity Cloud field not verified empty: {key}')
        connect = read('ProjectSettings/UnityConnectSettings.asset')
        if not re.search(r'^  m_Enabled:[ \t]*0\s*$', connect, re.MULTILINE):
            issues.append('Unity Connect is not verified disabled')
    except (OSError, UnicodeError):
        issues.append('cannot verify Unity Cloud settings')
    return sorted(set(issues)), lfs_pointers


def main():
    root = Path(__file__).resolve().parents[1]
    paths = tracked_paths(root)
    issues, pointers = validate(root, paths)
    print(f'Checked {len(paths)} tracked files; {pointers} LFS pointers (content not fetched).')
    if issues:
        for issue in issues:
            print(f'FAIL: {issue}')
        return 1
    print('PASS: tracked-project static checks. Unity build, asset rendering and performance not tested.')
    return 0


if __name__ == '__main__':
    sys.exit(main())
