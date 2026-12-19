"""Pinned local inputs and an offline Roslyn/.NET 6 toolchain."""
from pathlib import Path
import hashlib
import json
import os
import shutil
import subprocess as sp

H = Path(__file__).resolve().parent
B = H/'build'
B.mkdir(exist_ok=True)
G = Path(os.environ.get('TLD_DIR', H/'game')).resolve()
REF = Path(os.environ.get('NET6_REF', H/'net6ref')).resolve()
MOD = G/'Mods'
SV, CL = 'SkyCoopServer.dll', 'SkyCoopClient.dll'
NET = G/'UserLibs/LiteNetLib.dll'
CECIL = G/'MelonLoader/net6/Mono.Cecil.dll'
os.environ.update(TLD_DIR=str(G), NET6_REF=str(REF))
for key,value in [('DOTNET_PROCESSOR_COUNT','4'),('DOTNET_EnableDiagnostics','0'),
                  ('DOTNET_CLI_HOME',str(B)),('TMPDIR',str(B))]:
    os.environ.setdefault(key,value)
DOTNET = shutil.which('dotnet')
sdk = sp.check_output([DOTNET,'--list-sdks'],text=True).splitlines()[-1]
version,root = sdk.split(' [')
CSC = Path(root.rstrip(']'))/version/'Roslyn/bincore/csc.dll'
RT = os.environ.get('DOTNET6', str(H/'runtime6/dotnet'))
if not os.path.isfile(RT):
    RT = DOTNET
    os.environ['DOTNET_ROLL_FORWARD'] = 'Major'
os.environ['DOTNET6'] = RT

def compile_cs(name, files, extra, exe=True, main=None):
    out=B/(name+'.dll')
    refs=sorted(REF.glob('*.dll'))
    if not refs or not CSC.is_file():
        raise FileNotFoundError('Need a local .NET SDK and net6 reference pack')
    args=[DOTNET,str(CSC),'-nologo','-deterministic+','-optimize+','-nostdlib+','-langversion:latest',
          '-target:'+('exe' if exe else 'library'),'-out:'+str(out),'-pathmap:'+str(H)+'=/src']
    if main:
        args.append('-main:'+main)
    sp.run(args+['-r:'+str(x) for x in refs+extra]+[str(H/x) for x in files],check=True)
    if exe:
        config={'runtimeOptions':{'tfm':'net6.0','framework':{'name':'Microsoft.NETCore.App','version':'6.0.0'}}}
        (B/(name+'.runtimeconfig.json')).write_text(json.dumps(config))
    return out

def copy(src,dst):
    dst=Path(dst)
    dst.parent.mkdir(parents=True,exist_ok=True)
    shutil.copyfile(src,dst)

def sha(path):
    return hashlib.sha256(Path(path).read_bytes()).hexdigest()
