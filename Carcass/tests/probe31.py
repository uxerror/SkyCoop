"""Run UX 3.1 acceptance probes against a previously built production source/tree."""
import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from toolchain import *

prod=Path(sys.argv[1]).resolve()
dist=Path(sys.argv[2]).resolve()
for dll in [*dist.glob('*/*.dll'), NET,G/'UserLibs/Mono.Nat.dll']:
    copy(dll,B/dll.name)
files=['tests/'+s+'.cs' for s in ['Regression','Ux31','Wire','Baseline','HarvestDraw','HarvestEnvironment','HarvestInput','NativePanel','HarvestAssets','Meat']]
files += list(p for p in (prod/'src').glob('*.cs') if p.stem in ('Harvest','BodyView','NativeHarvest','HarvestMenu','BitmapCard','RabbitClient'))
exe=compile_cs('Regression',files,[B/SV,NET,B/'Carcass.Server.dll',B/'Carcass.Shared.dll'],main='Regression')
results=[sp.run([RT,exe,*args],cwd=B).returncode for args in [('--rabbit',B/'probe-world'),('--client','--ground')]]
print('Probe exit codes:',results)
sys.exit(max(results))
