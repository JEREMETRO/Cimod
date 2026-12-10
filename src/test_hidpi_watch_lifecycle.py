"""Run the real watch and label-tracking code against controlled Unity boundaries."""

import os
import re
from pathlib import Path
import subprocess


ROOT = Path(__file__).resolve().parents[1]
SRC = ROOT / "src"
OUTPUT = ROOT / "jobs/test_workspace/hidpi-watch-lifecycle"
CSC = Path(os.environ.get("WINDIR", r"C:\Windows")) / "Microsoft.NET/Framework/v4.0.30319/csc.exe"


def method(source, signature):
    anchor = "    internal static " + signature + "("
    start = source.index(anchor)
    if source.count(anchor) != 1:
        raise ValueError(f"Ambiguous runtime method {signature}")
    return source[start:source.index("\n    }", start) + len("\n    }")]


def dead_branch(font):
    tick = font.index("    public static void FontTick()")
    branch = re.search(r"(?m)^([ \t]+)if \(label==null\)\n\1\{", font[tick:])
    if branch is None:
        raise ValueError("Expected FontTick's dead-label cleanup block")
    start = tick + branch.start()
    end = font.index("\n" + branch.group(1) + "}", start)
    original = font[start:end].splitlines()[2:]
    if original[-1].strip() != "continue;":
        raise ValueError("Expected FontTick's dead-label loop to continue after cleanup")
    # Run the game's dead-label block verbatim except for its outer-loop continue.
    return (
        "    internal static void PruneDestroyedLabel(int i)\n    {\n"
        "        FontLabelUse use=HiDpiFontLabels[i];\n"
        "        UILabel label=use.label;\n"
        "        if (label==null)\n        {\n"
        + "\n".join(original[:-1]) + "\n        }\n    }"
    )


def build(runtime, output):
    output.mkdir(parents=True, exist_ok=True)
    font = (runtime / "HiDpiFont.cs").read_text(encoding="utf-8-sig")
    spacing = (runtime / "HiDpiSpacing.cs").read_text(encoding="utf-8-sig")
    bounds = (runtime / "HiDpiLabelBounds.cs").read_text(encoding="utf-8-sig")
    methods = [
        method(font, "FontLabelUse FontTrackLabel"),
        method(font, "FontLabelUse FontRegisterLabel"),
        method(font, "int FontLabelPixels"),
        method(font, "int FontLabelPixelsMenu"),
        method(font, "int FontRasterSize"),
        method(spacing, "bool FontBindLabel"),
        method(bounds, "void FontForgetNativeLabel"),
        dead_branch(font),
    ]
    # The 0.2.9 source has no early registration helper. The other extracted
    # methods and original draw source still compile for a behavioral red run.
    if "    internal static FontLabelUse FontEnsureLabelTracked(" in font:
        methods.append(method(font, "FontLabelUse FontEnsureLabelTracked"))

    source = (SRC / "hidpi_watch_lifecycle_harness.cs").read_text(encoding="utf-8-sig")
    generated = output / "watch-lifecycle.generated.cs"
    generated.write_text(source.replace("    // RUNTIME METHODS", "\n\n".join(methods)), encoding="utf-8")

    # Reuse the graphics stubs from the draw harness, substituting our UILabel
    # implementation that models Unity's overloaded null equality and reentry.
    draw_harness = (SRC / "hidpi_draw_harness.cs").read_text(encoding="utf-8-sig")
    stubs = draw_harness[draw_harness.index("public class BetterList<T>"):]
    start = stubs.index("public class UILabel:UIWidget")
    end = stubs.index("public static class NativePivotOracle", start)
    stubs = (stubs[:start] + stubs[end:]).replace(
        "    internal static void FontEnsureLabelTracked(UILabel label){}\n", ""
    )
    stubs = stubs.replace(
        "public struct Vector3{",
        "public struct Vector3{public static readonly Vector3 zero=new Vector3(0,0,0),up=new Vector3(0,1,0);",
    )
    stub_file = output / "watch-draw-stubs.generated.cs"
    stub_file.write_text(
        "using System;\nusing System.Collections;\nusing System.Reflection;\nusing UnityEngine;\n" + stubs,
        encoding="utf-8",
    )

    executable = output / "watch-lifecycle-tests.exe"
    identity_source = runtime / "HiDpiFontLabelIdentity.cs"
    subprocess.run(
        [str(CSC), "/nologo", "/optimize+", "/main:HiDpiWatchLifecycleHarness", "/out:" + str(executable),
         str(generated), str(stub_file), str(runtime / "HiDpiDraw.cs"), str(identity_source)],
        check=True,
        timeout=30,
    )
    return executable


if __name__ == "__main__":
    executable = build(SRC / "runtime", OUTPUT)
    subprocess.run([str(executable)], check=True, timeout=30)
