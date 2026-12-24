"""Verify the shipped AimFix binaries in disposable, socket-free .NET 6 processes."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shlex
import shutil
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
REPORT = ROOT / ".godot/persist36"
DIST = ROOT / "dist/carcass"
RUNTIME = ROOT / "runtime6/dotnet"
CECIL = ROOT / "game/MelonLoader/net6/Mono.Cecil.dll"
NET = ROOT / "game/UserLibs/LiteNetLib.dll"
SERVER = DIST / "Mods/SkyCoopServer.dll"
CLIENT = DIST / "Mods/SkyCoopClient.dll"
MANIFEST_HASH = "96e81e2a8ade2de449411e11820ccd107ba2b082c74eb00d7d19c9d447218ae8"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def check_dist(log):
    manifest = DIST / "SHA256SUMS"
    if digest(manifest) != MANIFEST_HASH:
        raise ValueError("unexpected AimFix manifest")
    for line in manifest.read_text().splitlines():
        expected, name = line.split("  ")
        if digest(DIST / name) != expected:
            raise ValueError(f"dist hash mismatch: {name}")
        print(line, file=log)


class Run:
    def __init__(self, work, log):
        self.work = work
        self.log = log
        self.env = dict(os.environ, DOTNET_CLI_HOME=str(work), TMPDIR=str(work),
                        DOTNET_EnableDiagnostics="0", DOTNET_PROCESSOR_COUNT="4",
                        DOTNET_CLI_TELEMETRY_OPTOUT="1", DOTNET_NOLOGO="1",
                        DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="1", DOTNET_ROLL_FORWARD="Disable")
        # SDK selection matches toolchain.py. Use only its compiler, never restore.
        self.dotnet = shutil.which("dotnet")
        version, base = self.command(self.dotnet, "--list-sdks").strip().splitlines()[-1].split(" [")
        self.csc = Path(base.rstrip("]")) / version / "Roslyn/bincore/csc.dll"

    def command(self, *args, output=None):
        argv = list(map(str, args))
        print("$ " + shlex.join(argv), file=self.log, flush=True)
        p = subprocess.run(argv, cwd=self.work, env=self.env, stdout=subprocess.PIPE,
                           stderr=subprocess.STDOUT, text=True, timeout=60)
        if output and not p.returncode:
            output.write_text(p.stdout)
            print(f"output -> {output}", file=self.log)
        else:
            print(p.stdout, end="", file=self.log)
        print(f"exit {p.returncode}", file=self.log, flush=True)
        if p.returncode:
            raise RuntimeError(f"{Path(argv[0]).name} exit {p.returncode}\n{p.stdout[-2500:]}")
        return p.stdout

    def compile(self, name, files, extra):
        dll = self.work / (name + ".dll")
        refs = sorted((ROOT / "net6ref").glob("*.dll")) + extra
        self.command(self.dotnet, self.csc, "-nologo", "-deterministic+", "-optimize+",
                     "-nostdlib+", "-langversion:latest", "-target:exe", "-main:" + name,
                     "-out:" + str(dll), *["-r:" + str(r) for r in refs],
                     *[ROOT / "tests" / f for f in files])
        dll.with_suffix(".runtimeconfig.json").write_text(json.dumps({"runtimeOptions": {
            "tfm": "net6.0", "framework": {"name": "Microsoft.NETCore.App", "version":
                next((ROOT / "runtime6/shared/Microsoft.NETCore.App").iterdir()).name}}}))
        return dll


def scene_copy(run, probe, source, destination):
    # Use the embedded scene name as the server filename. The server itself
    # interpolates that name into its output path, so require a single component.
    if not source.is_file() or source.stat().st_size > 32 * 1024 * 1024:
        raise ValueError("expected one scene JSON file of at most 32 MiB")
    before = source.read_bytes()
    name = json.loads(before)["SceneName"]
    if not isinstance(name, str) or not re.fullmatch(r"[A-Za-z0-9_][A-Za-z0-9_. -]{0,159}", name):
        raise ValueError("unsupported scene filename")
    world = destination / "world"
    live = world / "ServerSaves/36/Scenes" / name
    live.parent.mkdir(parents=True)
    live.write_bytes(before)
    paths = {"source": str(source.resolve())}
    for phase in ("original", "copy-in", "copy-reload", "second-reload"):
        if phase != "original":
            # Prove each successful stop actually wrote its output.
            os.utime(live, ns=(1000000000, 1000000000))
            mode = "copy-reload" if phase == "second-reload" else phase
            run.command(RUNTIME, probe, mode, world, name)
            if live.stat().st_mtime_ns == 1000000000:
                raise RuntimeError("scene file was not rewritten")
        snapshot = destination / phase / name
        snapshot.parent.mkdir()
        shutil.copyfile(live, snapshot)
        paths[phase] = str(snapshot)
        print(f"{phase} SHA256 {digest(snapshot)}", file=run.log)
    if source.read_bytes() != before:
        raise RuntimeError("source changed during copy verification")
    (destination / "scene-paths.json").write_text(json.dumps(paths, indent=2) + "\n")
    return paths


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--trace-only", action="store_true")
    group.add_argument("--copy-scene", type=Path, metavar="SCENE_FILE",
                       help="load and stop a disposable copy, retaining original and post-stop snapshots")
    args = parser.parse_args()
    REPORT.mkdir(parents=True, exist_ok=True)
    report = Path(tempfile.mkdtemp(prefix="comparison-", dir=REPORT)) if args.copy_scene else REPORT
    print(f"Evidence directory: {report}", flush=True)
    logfile = report / ("trace-only.log" if args.trace_only else "run.log")
    with tempfile.TemporaryDirectory(dir=report) as scratch, logfile.open("w") as log:
        check_dist(log)
        run = Run(Path(scratch), log)
        shutil.copyfile(CECIL, run.work / CECIL.name)
        tracer = run.compile("Persist36Trace", ["Persist36Trace.cs", "LanternBinding.cs"], [CECIL])
        run.command(RUNTIME, tracer, CLIENT, SERVER,
                    ROOT / "game/MelonLoader/Il2CppAssemblies/Assembly-CSharp.dll",
                    output=report / "installed-il.log")
        if not args.trace_only:
            for path in [SERVER, *sorted((DIST / "UserLibs").glob("*.dll")),
                         ROOT / "game/UserLibs/Mono.Nat.dll"]:
                shutil.copyfile(path, run.work / path.name)
            probe = run.compile("Persist36", ["Persist36.cs", "LanternMemory.cs"], [SERVER, NET])
            run.command(RUNTIME, tracer, "bind", NET, probe, run.work / NET.name)
            if args.copy_scene:
                scene_copy(run, probe, args.copy_scene, report)
                print(f"Scene comparison paths: {report / 'scene-paths.json'}")
            else:
                world = run.work / "synthetic"
                for phase in ("seed", "reload-1", "reload-2"):
                    run.command(RUNTIME, probe, phase, world)
                sample = report / "synthetic-workshop.json"
                shutil.copyfile(world / "ServerSaves/36/Scenes/Workshop", sample)
                snapshots = scene_copy(run, probe, sample, run.work / "copy-smoke")
                if any(digest(Path(path)) != digest(sample) for path in snapshots.values()):
                    raise ValueError("synthetic round trip changed the saved Workshop scene")
                print("PASS synthetic seed, two cold reloads, and copy-scene smoke")
        check_dist(log)
    print("Verified dist hashes and wrote installed-il.log")


if __name__ == "__main__":
    main()
