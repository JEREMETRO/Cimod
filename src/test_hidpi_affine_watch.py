"""Exercise production affine-mask invalidation using original widget geometry IL."""

from pathlib import Path
import subprocess

from test_hidpi_scale_dirty import CSC, ROOT, add_original_update_geometry, runtime_method


def run_affine_watch(template_path, runtime, work):
    font = (runtime / "HiDpiFont.cs").read_text(encoding="utf-8-sig")
    methods = [runtime_method(font, name) for name in (
        "int FontRasterSize", "int FontLabelPixelsMenu",
        "bool FontLabelGlyphsReady", "void FontPrepareLabelGlyphs",
    )]
    template = template_path.read_text(encoding="utf-8-sig")
    work.mkdir(parents=True, exist_ok=True)
    harness = work / "affine-watch.generated.cs"
    harness.write_text(template.replace("    // RUNTIME METHODS", "\n\n".join(methods)), encoding="utf-8")
    executable = work / "affine-watch.exe"
    subprocess.run(
        [str(CSC), "/nologo", "/out:" + str(executable), str(harness),
         str(runtime / "HiDpiDraw.cs"), str(ROOT / "src/runtime/HiDpiFontLabelIdentity.cs")],
        check=True, timeout=30,
    )
    native_executable = work / "affine-watch-native.exe"
    add_original_update_geometry(executable, native_executable)
    subprocess.run([str(native_executable)], check=True, timeout=30)


if __name__ == "__main__":
    run_affine_watch(ROOT / "src/hidpi_affine_watch_harness.cs", ROOT / "src/runtime",
                     ROOT / "jobs/test_workspace/hidpi-scale-dirty")
