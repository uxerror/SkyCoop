"""Rebuild the deployment tree from the two pinned local mod binaries."""
from toolchain import *
import tempfile

def build():
    if sha(MOD/SV) != '23bbb4a929639382d2bf69126e8bf6913c4c165004d1514a555c4b625df75bb6' or sha(MOD/CL) != '0fc4e856457a547af0116049c7c095b7f874b3058172ceabb1e9a87a97b573c6':
        raise ValueError('Expected Infinity save-fixed server and stock RebornV1 client')
    shared = compile_cs('Carcass.Shared',['src/Carcass.cs','src/ClientSession.cs','src/LanternState.cs','src/GroundLampFuel.cs'],[NET],False)
    server = compile_cs('Carcass.Server',['src/HuntRules.cs','src/RabbitRules.cs','src/LanternRules.cs','src/GroundLampRules.cs'],[MOD/SV,NET,shared],False)
    interop = G/'MelonLoader/Il2CppAssemblies'
    loader = G/'MelonLoader/net6'
    wrappers = ['Assembly-CSharp','Il2Cppmscorlib','Il2CppSystem','Il2CppTLD.Addressables','Il2CppTLD.IntBackedUnit','UnityEngine.CoreModule',
                'UnityEngine.InputLegacyModule','UnityEngine.IMGUIModule','UnityEngine.PhysicsModule',
                'UnityEngine.AnimationModule','UnityEngine.AIModule','Unity.Addressables','Unity.ResourceManager']
    refs = [interop/(name+'.dll') for name in wrappers] + [loader/(name+'.dll') for name in
            ['MelonLoader','Il2CppInterop.Runtime','0Harmony']]
    patcher = compile_cs('Patcher',['src/Patcher.cs'],[CECIL])
    copy(CECIL,B/CECIL.name)
    out = H/'dist/carcass'
    with tempfile.TemporaryDirectory(dir=B) as scratch:
        tmp=Path(scratch)
        sp.run([RT,patcher,MOD/CL,tmp/CL,"--reference"],check=True)
        client = compile_cs('Carcass.Client',['src/Harvest.cs','src/NativeHarvest.cs','src/RabbitClient.cs','src/HarvestMenu.cs','src/BitmapCard.cs','src/BodyView.cs','src/Lantern.cs','src/GroundLamp.cs','src/GroundLampHooks.cs'],refs+[tmp/CL,MOD/SV,NET,shared],False)
        (tmp/CL).unlink()
        for name in [SV,CL]:
            sp.run([RT,patcher,MOD/name,tmp/name],check=True)
        for name in [SV,CL]:
            copy(tmp/name,out/'Mods'/name)
    for dll in [shared,server,client]:
        copy(dll,out/'UserLibs'/dll.name)
    paths = sorted([out/'Mods'/SV,out/'Mods'/CL]+[out/'UserLibs'/p.name for p in (shared,server,client)])
    manifest=''.join(sha(p)+'  '+p.relative_to(out).as_posix()+'\n' for p in paths)
    (B/'carcass-SHA256SUMS').write_text(manifest)
    (out/'SHA256SUMS').write_text(manifest)
    print(manifest,end='')

if __name__ == '__main__':
    build()
