"""Default suite uses byte packets in one process. --loopback also binds IPv4 localhost."""
import argparse
import sys
import tempfile
from toolchain import *

def run(*args, expected=0, show=True, env=None):
    result=sp.run(args,cwd=B,stdout=sp.PIPE,stderr=sp.STDOUT,text=True,timeout=120,env=env)
    if result.returncode!=expected:
        raise RuntimeError(f'{args} returned {result.returncode}\n{result.stdout}')
    if show:
        print(result.stdout.strip(),flush=True)
    return result.stdout

def variants():
    names=set()
    def visit(value):
        if isinstance(value,dict):
            for key,child in value.items():
                if key in ('NormalPrefab','AuroraPrefab') and child:
                    names.add(child)
                visit(child)
        elif isinstance(value,list):
            for child in value:
                visit(child)
    visit(json.loads((H/'Sandbox').read_bytes()))
    assert len(names)==17,names
    return sorted(names)

def regression_exe(prod, lantern_cleanup=False):
    files=['tests/'+s+'.cs' for s in ('Regression','Ux31','Wire','Baseline','HarvestDraw',
                                     'HarvestInput','HarvestEnvironment','HarvestAssets','Meat','NativePanel','RabbitSettlements','RabbitInteraction','Aim36')]
    files.extend(prod/'src'/(s+'.cs') for s in ('Harvest','BodyView','NativeHarvest','RabbitClient'))
    # Older source trees still compile their GUI against the legacy boundary.
    files.extend(p for p in (prod/'src').glob('*.cs') if p.stem in ('HarvestMenu','BitmapCard'))
    if lantern_cleanup:
        files.append('tests/LanternCleanup.cs')
    return compile_cs('Regression',files,[B/SV,NET,B/'Carcass.Server.dll',B/'Carcass.Shared.dll'],
                      main='Carcass.ClientSide.Harvest')

def lantern_probe(out, prod, loopback=False):
    catalog=json.loads((G/'tld_Data/StreamingAssets/aa/catalog.json').read_bytes())
    assert 'Assets/Prefabs/Gear/LightSources/GEAR_KeroseneLampB.prefab' in catalog['m_InternalIds']
    for dll in [*out.glob('*/*.dll'), NET, G/'UserLibs/Mono.Nat.dll', CECIL]:
        copy(dll,B/dll.name)
    probe=compile_cs('LanternProbe',['tests/LanternProbe.cs','tests/LanternBinding.cs','tests/Baseline.cs'],
                     [B/SV, NET, CECIL],main='LanternProbe')
    args=[RT,probe,B/CL,B/'Carcass.Client.dll']
    files=['tests/LanternRig.cs','tests/LanternSender.cs']
    visual=prod/'src/Lantern.cs'
    if visual.exists():
        files.extend([visual,'tests/LanternViewTest.cs','tests/LanternLoopback.cs','tests/LanternMemory.cs','tests/Baseline.cs'])
        regression_exe(prod,lantern_cleanup=True)
    rig=compile_cs('LanternRig',files,[B/SV,B/'Carcass.Shared.dll',NET],
                   main='LanternViewTest' if visual.exists() else 'LanternSender')
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        bound=Path(scratch)/rig.name
        args.extend([rig,bound])
        if visual.exists():
            args.extend([NET,bound.parent/NET.name])
        result=sp.run(args,cwd=B,timeout=120)
        if not bound.is_file():
            raise RuntimeError('failed to bind production held-gear IL')
        copy(bound,rig)
        if not visual.exists():
            old=sp.run([RT,rig],cwd=B,timeout=120)
            return result.returncode or old.returncode
        for dep in [B/'LanternRig.runtimeconfig.json',B/SV,B/'Carcass.Server.dll',B/'Carcass.Shared.dll',B/'Mono.Nat.dll']:
            copy(dep,bound.parent/dep.name)
        codes=[result.returncode]
        for mode in ('--memory','--memory-fresh'):
            codes.append(sp.run([RT,bound,mode],cwd=B,timeout=120).returncode)
    codes.append(sp.run([RT,rig],cwd=B,timeout=120).returncode)
    if loopback:
        codes.append(sp.run([RT,rig,'--loopback'],cwd=B,timeout=120).returncode)
    return int(any(codes))

def lantern_source(prod, loopback=False, probe=lantern_probe):
    # Build exactly the selected production sources with this workspace's pinned inputs.
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        clean=Path(scratch)
        for path in [prod/'build.py', prod/'toolchain.py', *(prod/'src').glob('*.cs')]:
            copy(path,clean/path.relative_to(prod))
        sp.run([sys.executable,clean/'build.py'],check=True,cwd=clean)
        return probe(clean/'dist/carcass',prod,loopback)

def ground_probe(out, prod, loopback=False):
    for dll in [*out.glob('*/*.dll'), NET, G/'UserLibs/Mono.Nat.dll', CECIL]:
        copy(dll,B/dll.name)
    files=['tests/GroundLampTest.cs','tests/GroundLampRig.cs','tests/Baseline.cs','tests/LanternMemory.cs']
    visual=prod/'src/GroundLamp.cs'
    if visual.exists():
        files.append(visual)
    rig=compile_cs('GroundLampTest',files,[B/SV,B/'Carcass.Shared.dll',NET],main='GroundLampTest')
    binder=compile_cs('GroundLampBinding',['tests/GroundLampBinding.cs','tests/LanternBinding.cs'],[CECIL])
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        tmp=Path(scratch)
        bound=tmp/rig.name
        run(RT,binder,B/CL,rig,bound,NET,tmp/NET.name)
        for dep in [B/'GroundLampTest.runtimeconfig.json',B/SV,B/'Carcass.Server.dll',B/'Carcass.Shared.dll',B/'Mono.Nat.dll']:
            copy(dep,tmp/dep.name)
        code=sp.run([RT,bound,tmp/'world'],cwd=tmp,timeout=120).returncode
        if not code and loopback:
            copy(NET,tmp/NET.name)
            code=sp.run([RT,bound,tmp/'socket-world','--loopback'],cwd=tmp,timeout=120).returncode
        return code

def suite(loopback):
    out=H/'dist/carcass'
    baseline=compile_cs('Baseline',['tests/Baseline.cs'],[MOD/SV,NET])
    for src in [MOD/SV,NET,G/'UserLibs/Mono.Nat.dll',CECIL]:
        copy(src,B/src.name)
    run(RT,baseline,expected=42)
    run(sys.executable,H/'build.py',show=False)
    first=(B/'carcass-SHA256SUMS').read_bytes()
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        clean=Path(scratch)
        for path in [H/'build.py', H/'toolchain.py', *(H/'src').glob('*.cs')]:
            copy(path,clean/path.relative_to(H))
        run(sys.executable,clean/'build.py',show=False)
        assert (clean/'build/carcass-SHA256SUMS').read_bytes()==first

    expected={f'Mods/{SV}',f'Mods/{CL}',*[f'UserLibs/Carcass.{p}.dll' for p in ['Server','Client','Shared']]}
    actual={x.relative_to(out).as_posix() for x in out.rglob('*') if x.is_file()}
    assert actual==expected|{"SHA256SUMS"} and (out/"SHA256SUMS").read_bytes()==first,actual
    assert first.decode().splitlines()==[sha(out/p)+'  '+p for p in sorted(expected)]
    for name in expected:
        copy(out/name,B/Path(name).name)
    print('GREEN reproducible builds in two directories, five SHA-256 verified, exact deployment tree',flush=True)
    run(RT,baseline)
    audit=compile_cs('Audit',['tests/Audit.cs'],[CECIL])
    run(RT,audit,G,out)
    if ground_probe(out,H,loopback):
        raise RuntimeError('ground lantern regression')
    if lantern_probe(out,H,loopback):
        raise RuntimeError('lantern regression')
    catalog=json.loads((G/'tld_Data/StreamingAssets/aa/catalog.json').read_bytes())
    assets={Path(s).stem for s in catalog['m_InternalIds'] if s.endswith('.prefab')}
    core={'CORPSE_Deer','CORPSE_Doe','CORPSE_Wolf','CORPSE_Moose','GEAR_RabbitCarcass','GEAR_Gut',
          'GEAR_LeatherHide','GEAR_WolfPelt','GEAR_BearHide','GEAR_MooseHide','GEAR_RabbitPelt',
          *('GEAR_RawMeat'+s for s in ['Deer','Wolf','Bear','Moose','Rabbit'])}
    assert core<=assets,core-assets
    print(f'GREEN {len(core)} base visual and reward prefab paths in local catalog',flush=True)
    regression=regression_exe(H)
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        tmp=Path(scratch)
        run(RT,regression,'--rabbit32',tmp/'rabbit32',
            env={**os.environ,'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT':'1'})
        run(RT,regression,'--rabbit-settlements',tmp/'settlements',
            env={**os.environ,'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT':'1'})
        run(RT,regression,'--rabbit',tmp/'rabbit-world')
        for args in [('--meat',tmp/'meat-world'),('--ground',),('--native',tmp/'native-world'),('--input',),('--native36',),('--aim36',)]:
            run(RT,regression,'--client',*args,env={**os.environ,'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT':'1'})
        all_species=tmp/'variants.txt'
        all_species.write_text('\n'.join(variants()))
        run(RT,regression,all_species,tmp/'world')
        bad=tmp/'unknown.dll'
        bad.write_bytes(b'wrong input')
        new=tmp/'candidate.dll'
        for source in [bad,out/'Mods'/SV,out/'Mods'/CL]:
            assert 'unknown or already patched input' in run(RT,B/'Patcher.dll',source,new,expected=1,show=False)
            assert not new.exists()
        run(RT,B/'Patcher.dll',MOD/SV,bad,expected=1,show=False)
        assert bad.read_bytes()==b'wrong input'
        print('GREEN unknown input, double patch, overwrite rejected',flush=True)
        if loopback:
            run(RT,regression,'--loopback',tmp/'loopback-world')
    assert sha(MOD/SV)=='23bbb4a929639382d2bf69126e8bf6913c4c165004d1514a555c4b625df75bb6'
    assert sha(MOD/CL)=='0fc4e856457a547af0116049c7c095b7f874b3058172ceabb1e9a87a97b573c6'

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--loopback',action='store_true')
    parser.add_argument('--meat',type=Path,metavar='SOURCE_TREE',
                        help='probe ground meat using these client sources and local build dependencies')
    parser.add_argument('--rabbit32',type=Path,metavar='SOURCE_TREE',
                        help='probe rabbit targeting, pickup, inventory and ground harvest using these client sources')
    parser.add_argument('--native36',type=Path,metavar='SOURCE_TREE',
                        help='probe stock-panel routing and special parts using these client sources')
    parser.add_argument('--aim36',type=Path,metavar='SOURCE_TREE',
                        help='probe native ground hit mapping and the first callback using these client sources')
    parser.add_argument('--rabbit-settlements',type=Path,metavar='BUILT_TREE',
                        help='run just the rabbit settlement regressions against this built 3.1 tree')
    parser.add_argument('--lantern',type=Path,metavar='SOURCE_TREE',
                        help='build and probe held lanterns using these production sources')
    parser.add_argument('--ground-lamp',type=Path,metavar='SOURCE_TREE',
                        help='build and probe placed lamps using these production sources')
    args=parser.parse_args()
    if args.ground_lamp:
        sys.exit(lantern_source(args.ground_lamp.resolve(),args.loopback,ground_probe))
    if args.lantern:
        sys.exit(lantern_source(args.lantern.resolve(),args.loopback))
    for source,probe in ((args.rabbit32,('--rabbit32',)), (args.native36,('--client','--native36')),
                         (args.meat,('--client','--meat')), (args.aim36,('--client','--aim36'))):
        if not source:
            continue
        # Only the client sources vary. The shared protocol and host are unchanged.
        out=H/'dist/carcass'
        for dll in (out/'Mods'/SV,out/'UserLibs/Carcass.Server.dll',out/'UserLibs/Carcass.Shared.dll',
                    NET,G/'UserLibs/Mono.Nat.dll'):
            copy(dll,B/dll.name)
        with tempfile.TemporaryDirectory(dir=B) as scratch:
            sys.exit(sp.run([RT,regression_exe(source.resolve()),*probe,scratch],cwd=B,timeout=120,
                            env={**os.environ,'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT':'1'}).returncode)
    if args.rabbit_settlements:
        prod=args.rabbit_settlements.resolve()
        out=prod/'dist/carcass'
        for dll in (out/'Mods'/SV,out/'UserLibs/Carcass.Server.dll',out/'UserLibs/Carcass.Shared.dll',
                    NET,G/'UserLibs/Mono.Nat.dll'):
            copy(dll,B/dll.name)
        with tempfile.TemporaryDirectory(dir=B) as scratch:
            sys.exit(sp.run([RT,regression_exe(prod),'--rabbit-settlements',scratch],cwd=B,timeout=120,
                            env={**os.environ,'DOTNET_SYSTEM_GLOBALIZATION_INVARIANT':'1'}).returncode)
    suite(args.loopback)
