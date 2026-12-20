using System;
using System.Collections.Generic;
using System.Linq;
using Carcass.ClientSide;
using Il2Cpp;
using LiteNetLib.Utils;
using SkyCoop;
using UnityEngine;

// This probe also runs the original DLL's branch with no lantern helper linked.
static class LanternSender
{
    internal const string Gear = "GEAR_KeroseneLampB";
    static void Require(bool ok,string message) { if (!ok) throw new Exception(message); }
    internal static void Run()
    {
        var lamp=new Il2CppTLD.Gear.KeroseneLampItem();
        var gear=new GearItem{m_KeroseneLampItem=lamp};
        var sent=new List<(string,int)>();
        ClientSend.SendToHostAction=w=>{
            var r=new NetDataReader(w.CopyData());
            Require(r.GetInt()==(int)SkyCoopServer.Packet.Type.ClientHoldigGear,"stock packet id");
            sent.Add((r.GetString(),r.GetInt())); Require(r.AvailableBytes==0,"extra owner fields");
        };
        void Sample(int? variant,string name=Gear) {
            int before=sent.Count;
            PlayersManager.Sample(name,gear);
            Require(variant==null ? sent.Count==before : sent.Count==before+1 && sent.Last()==(name,variant.Value),"stock publisher for "+name+" (expected variant "+variant+", emitted "+(sent.Count-before)+" packet(s))");
        }
        Sample(0); Sample(null);
        lamp.on=true; Sample(1); Sample(null);
        lamp.on=false; Sample(0);
        lamp.on=true; Sample(1);
        lamp.fuel=0; Sample(0);
        lamp.fuel=.3f; Sample(1);
        lamp.paused=true; Sample(0);
        lamp.paused=false; Sample(1);
        lamp.m_TurningOff=true; Sample(0);
        lamp.m_TurningOff=false; Sample(1);
        PlayersManager.m_LocalPlayerData.m_GearVariant=17;
        gear.unequipping=true; Sample(0); Sample(17,"");
        gear.unequipping=false; Sample(1); Sample(17,"GEAR_Torch"); Sample(null,"GEAR_Torch");
        Sample(1); GameManager.condition.dead=true; Sample(0); GameManager.condition.dead=false; Sample(1);
        Time.realtimeSinceStartup+=4; Sample(1); Sample(null);
        Harvest.ResetForScene(); Sample(1);
    }
    static int Main()
    {
        try { Run(); return 0; }
        catch (Exception e) { Console.WriteLine("RED "+e.Message); return 1; }
    }
}
