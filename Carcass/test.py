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

def regression_exe(prod):
    files=['tests/'+s+'.cs' for s in ('Regression','Ux31','Wire','Baseline','HarvestDraw',
                                     'HarvestInput','HarvestEnvironment','HarvestAssets','Meat','NativePanel','RabbitSettlements','RabbitInteraction')]
    files.extend(prod/'src'/(s+'.cs') for s in ('Harvest','BodyView','NativeHarvest','RabbitClient','HarvestMenu','BitmapCard'))
    return compile_cs('Regression',files,[B/SV,NET,B/'Carcass.Server.dll',B/'Carcass.Shared.dll'],
                      main='Carcass.ClientSide.Harvest')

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
        for args in [('--meat',tmp/'meat-world'),('--ground',),('--native',tmp/'native-world'),('--input',),()]:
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
    parser.add_argument('--rabbit-settlements',type=Path,metavar='BUILT_TREE',
                        help='run just the rabbit settlement regressions against this built 3.1 tree')
    args=parser.parse_args()
    if args.meat or args.rabbit32:
        # Only the client sources vary. The shared protocol and host are unchanged.
        out=H/'dist/carcass'
        for dll in (out/'Mods'/SV,out/'UserLibs/Carcass.Server.dll',out/'UserLibs/Carcass.Shared.dll',
                    NET,G/'UserLibs/Mono.Nat.dll'):
            copy(dll,B/dll.name)
        with tempfile.TemporaryDirectory(dir=B) as scratch:
            probe=['--rabbit32'] if args.rabbit32 else ['--client','--meat']
            sys.exit(sp.run([RT,regression_exe((args.rabbit32 or args.meat).resolve()),*probe,scratch],cwd=B,timeout=120,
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
