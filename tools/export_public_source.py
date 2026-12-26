"""Export the reviewed public source set from a committed Git tree."""
import argparse
import subprocess
from pathlib import Path, PurePosixPath
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
ROOT_FILES = frozenset({
    '.cim2-modifier-workspace', '.gitattributes', '.gitignore', 'AGENTS.md',
    'CIM2_Modifier.py', 'CIM2_Modifier.spec', 'CHANGELOG.md', 'CONTRIBUTING.md',
    'LICENSE', 'SECURITY.md',
    '.github/ISSUE_TEMPLATE/bug_report.md', '.github/pull_request_template.md',
    'NOTICE', 'README.md', 'RELEASE_NOTES.md', 'THIRD_PARTY_NOTICES.md', 'VERSION',
    'build_portable.ps1', 'Cimod.py', 'publish_release.ps1',
    'requirements-build.txt', 'run_modifier.ps1',
})
PUBLIC_DOCS = frozenset({
    'docs/README.md', 'docs/DEVELOPMENT.md', 'docs/RELEASING.md',
    'docs/architecture.md', 'docs/map-recovery-ui.md',
    'docs/multiplayer-sync-repair.md', 'docs/simulation-optimization.md',
    'docs/releases/0.3.3-acceptance.md', 'docs/releases/0.3.4-acceptance.md',
    'docs/releases/0.3.5-acceptance.md', 'docs/usage.md', 'docs/troubleshooting.md',
    'docs/assets/logo.png',
    *(f'docs/assets/screenshots/{name}.png' for name in ('daily', 'preferences', 'repairs', 'transit')),
})
PUBLIC_TOOLS = frozenset({
    'build_arrival_runtime.py', 'build_bus_runtime.py', 'build_bus_signatures.py',
    'build_bus_icon.py', 'build_provenance.py', 'build_autosave_runtime.py', 'build_autosave_signatures.py',
    'build_hidpi_runtime.py', 'build_hidpi_signatures.py', 'build_managed_scan.py',
    'build_map_recovery.py', 'build_multiplayer_runtime.py', 'build_object_display.py', 'build_pov.py',
    'build_runtime64_payload.py', 'build_simulation_optimization.py',
    'build_stage_runtime.py', 'build_stage_signatures.py', 'build_vehicle_recovery.py',
    'build_walk_timing.py', 'export_public_source.py', 'measure_ui.py',
    'product_ui_probe.py', 'restore_cim2_icons.py', 'import_classic293.py',
    'run_validation.py', 'verify_runtime64_package.py',
})
PRIVATE_SOURCE_TOOLS = frozenset({
    '_inspect_timetable.py', 'analyze_saved_daily_plans.py',
    'audit_installed_v7.py', 'build_peak_distribution_workbook.py',
    'inspect_stop_times.py',
})
SOURCE_SUFFIXES = frozenset({'.py', '.cs', '.cpp', '.h', '.hpp', '.def'})
SOURCE_DIRS = frozenset({'application', 'classic293', 'inspection', 'native', 'runtime', 'ui'})
SOURCE_ASSETS = frozenset({
    'src/native/steam64/LICENSE.upstream', 'src/native/steam64/README.md',
    'src/native/steam64/contract.json', 'src/native/steam64/sdk-manifest.json',
    'src/native/steam64/tests/payload-probe-expected.json',
    'src/runtime/fonts/IBMPlexSans-OFL.txt',
    'src/runtime/fonts/IBMPlexSans-Regular.ttf', 'src/runtime/assets/period-add.svg',
})
BRAND_FILES = frozenset({
    'modifier.ico', 'modifier-symbol.svg', 'modifier-symbol-16.svg',
    'modifier-symbol-20.svg', 'modifier-symbol-24.svg', 'checkmark.svg',
    'dropdown-chevron.svg',
    *(f'modifier-{size}.png' for size in (16, 20, 24, 32, 48, 64, 128, 256)),
})


def is_public(name):
    path = PurePosixPath(name)
    parts = path.parts
    if name in ROOT_FILES or name in PUBLIC_DOCS or name in SOURCE_ASSETS:
        return True
    if parts[:-1] == ('.github', 'workflows'):
        return path.name in {'ci.yml', 'ci.yaml', 'validation.yml'}
    if parts[:-1] == ('tools',):
        return path.name in PUBLIC_TOOLS
    if parts[:-1] == ('tools', 'simulation_pacing'):
        return path.name in {'README.md', 'SimulationPacing.cs', 'PacingChecks.cs'}
    if parts[:-1] == ('tools', 'routing_replay'):
        return path.name in {'test_choice_tradeoffs.py', 'test_label_hash_distribution.py',
                              'test_line_view_pool.py', 'test_poll_linear_ready.py'}
    if parts[:-1] == ('src', 'ui', 'assets', 'branding'):
        return path.name in BRAND_FILES
    if parts[0] == 'src' and path.suffix in SOURCE_SUFFIXES:
        if len(parts) == 2 and path.name in PRIVATE_SOURCE_TOOLS:
            return False
        return (len(parts) == 2 or parts[1] in SOURCE_DIRS) and not any(
            part.startswith('.') for part in parts
        )
    return False


def public_tree(revision):
    commit = subprocess.check_output(
        ['git', 'rev-parse', '--verify', '--end-of-options', revision + '^{commit}'],
        cwd=ROOT, text=True,
    ).strip()
    listing = subprocess.check_output(['git', 'ls-tree', '-rz', commit], cwd=ROOT)
    rows = []
    for row in listing.split(b'\0'):
        if not row:
            continue
        metadata, raw_name = row.split(b'\t', 1)
        mode, object_type, oid = metadata.decode('ascii').split()
        name = raw_name.decode('utf-8')
        if is_public(name):
            if object_type != 'blob' or mode not in {'100644', '100755'}:
                raise ValueError(f'Expected an ordinary source file: {name}')
            rows.append((name, oid))
    return rows


def export(rows, output):
    # Batching by Git object ID avoids shell/path escaping and reads only
    # allowlisted files, even if the working copy contains local material.
    objects = subprocess.check_output(
        ['git', 'cat-file', '--batch'],
        input=''.join(oid + '\n' for _, oid in rows).encode('ascii'), cwd=ROOT,
    )
    offset = 0
    with ZipFile(output, 'x', compression=ZIP_DEFLATED) as archive:
        for name, oid in rows:
            header_end = objects.index(b'\n', offset)
            actual, object_type, size = objects[offset:header_end].decode('ascii').split()
            if actual != oid or object_type != 'blob':
                raise ValueError(f'Git source object mismatch: {name}')
            start = header_end + 1
            end = start + int(size)
            if objects[end:end + 1] != b'\n':
                raise ValueError(f'Truncated Git source object: {name}')
            archive.writestr(name, objects[start:end])
            offset = end + 1


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path, nargs='?')
    parser.add_argument('--revision', default='HEAD')
    parser.add_argument('--list', action='store_true', help='List the selected committed paths')
    args = parser.parse_args()
    if args.list == (args.output is not None):
        parser.error('supply an output ZIP or --list')
    rows = public_tree(args.revision)
    if args.list:
        for name, _ in rows:
            print(name)
    else:
        export(rows, args.output)
        print(f'Exported {len(rows)} public files: {args.output}')


if __name__ == '__main__':
    main()
