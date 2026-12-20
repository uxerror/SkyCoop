using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using Carcass;
using Carcass.ClientSide;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoop;
using SkyCoopServer;
using static SkyCoopServer.DataStr;
using Player = SkyCoop.Comps.NetworkPlayer;

// Actual stock codecs are installed into the headless client by LanternBinding.
// Server.ExecutePacketEvent, scene snapshots and disconnect cleanup run in the
// deployment DLL. Each observer has its own avatar roster and local player ID.
sealed class LanternLoopback : IDisposable
{
    sealed class Observer
    {
        public NetManager Net;
        public NetPeer Peer, Accepted;
        public List<Player> Avatars = new();
        public int Received;
        public void Select() { PlayersManager.s_Players=Avatars; ModMain.Client.id=Accepted.Id; }
        public bool Lit(int id)=>LanternViewTest.Burning(Avatars[id]);
        public void Receive(NetDataReader r,DeliveryMethod method)
        {
            Select();
            switch ((Packet.Type)r.GetInt()) {
            case Packet.Type.ClientHoldigGear:
                LanternViewTest.Check(method==DeliveryMethod.ReliableOrdered,"held gear delivery");
                ClientHandle.ClientHoldingGear(r);
                Received++;
                break;
            case Packet.Type.ClientScene:
                LanternViewTest.Check(method==DeliveryMethod.ReliableOrdered,"visibility delivery");
                var player=Avatars[r.GetInt()]; bool present=r.GetBool();
                Harvest.LanternVisibility(player,present); player.gameObject.SetActive(present);
                break;
            }
        }
        public void Gear(string name,int variant) {
            Select();
            ClientSend.SendToHostAction=w=>Peer.Send(w,DeliveryMethod.ReliableOrdered);
            ClientSend.SendHoldingGear(name,variant);
        }
        public void Scene(string scene) {
            var w=new NetDataWriter();
            w.Put((int)Packet.Type.ClientLoadedScene); w.Put(scene);
            Peer.Send(w,DeliveryMethod.ReliableOrdered);
        }
    }

    const int Slots=4; // All four joins may receive distinct server IDs.
    readonly Server server=Baseline.World(Slots);
    readonly List<Observer> observers=new();
    readonly List<NetPeer> connections=new();
    static void Start(NetManager m)
    {
        if (!m.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0)) throw new Exception("localhost bind failed");
    }
    readonly bool sockets, freshIds;
    int joins;
    LanternLoopback(bool sockets,bool freshIds)
    {
        this.sockets=sockets;
        this.freshIds=freshIds;
        var events=new EventBasedNetListener();
        server.m_Instance=new NetManager(events){IPv6Enabled=false};
        events.ConnectionRequestEvent+=r=>r.AcceptIfKey("lantern-fixture");
        events.PeerConnectedEvent+=p=>connections.Add(p);
        events.PeerDisconnectedEvent+=(p,info)=>{ connections.RemoveAll(x=>ReferenceEquals(x,p)); server.m_PlayersData.OnPlayerDisconnect(p.Id); };
        events.NetworkReceiveEvent+=(p,r,ch,d)=>{ server.ExecutePacketEvent(r.GetInt(),p,r); r.Recycle(); };
        server.m_Rules.m_CanUseTransitions=false;
        server.m_ScenesData.m_LoadedScenes.Add("Other",new SceneData{m_SceneName="Other"});
        if (sockets) Start(server.m_Instance);
    }
    void Pump(Func<bool> done,string step)
    {
        var timer=Stopwatch.StartNew();
        while(!done()) {
            if(timer.ElapsedMilliseconds>6000) throw new Exception("loopback timeout "+step);
            if (!sockets) { LanternMemory.Deliver(); continue; }
            server.m_Instance.PollEvents();
            foreach(var c in observers) c.Net.PollEvents();
            Thread.Sleep(2);
        }
    }
    Observer Join(string role,string scene)
    {
        var c=new Observer(); observers.Add(c);
        int ordinal=joins++;
        string Describe(NetPeer p)=>p==null?"none":$"{p.Id}/{p.RemoteId}/{p.ConnectionState}";
        string Details()=>$"join={ordinal+1} role={role} scene={scene} slots={Slots} client(id/remote/state)={Describe(c.Peer)} "+
            $"server(id/remote/state)={Describe(c.Accepted)} peers=[{string.Join(",",connections.Select(Describe))}]";
        try {
            PlayersManager.s_Players=c.Avatars;
            for(int i=0;i<Slots;i++) {
                var avatar=LanternViewTest.Avatar(i);
                Harvest.LanternVisibility(avatar,false);
                avatar.gameObject.SetActive(false);
            }
            var events=new EventBasedNetListener();
            c.Net=new NetManager(events){IPv6Enabled=false};
            events.NetworkReceiveEvent+=(p,r,ch,d)=>{ c.Receive(r,d); r.Recycle(); };
            var before=new HashSet<NetPeer>(connections,ReferenceEqualityComparer.Instance);
            if (sockets) {
                Start(c.Net);
                c.Peer=c.Net.Connect("127.0.0.1",server.m_Instance.LocalPort,"lantern-fixture")
                    ?? throw new Exception("Connect returned null");
                Pump(()=>c.Peer.ConnectionState==ConnectionState.Connected &&
                    connections.Any(p=>!before.Contains(p) && p.Port==c.Net.LocalPort),"accept");
            } else {
                int id=freshIds?ordinal:Enumerable.Range(0,Slots).First(n=>connections.All(p=>p.Id!=n));
                c.Peer=LanternMemory.Connect(connections,server,c.Receive,id);
            }
            c.Accepted=connections.Single(p=>!before.Contains(p) && (!sockets || p.Port==c.Net.LocalPort));
            var data=server.GetPlayerDataByNetPeer(c.Accepted) ?? throw new Exception("no player for accepted server peer");
            LanternViewTest.Check(data.m_PlayerID==c.Accepted.Id && ReferenceEquals(server.GetClient(c.Accepted.Id),c.Accepted),
                "server slot/current peer mismatch");
            data.m_GamePlayState=PlayerData.GamePlayState.Alive;
            c.Scene(scene); Pump(()=>data.m_Scene==scene,"scene entry");
            Console.WriteLine($"JOIN {Details()} player={data.m_PlayerID}");
            return c;
        } catch(Exception e) {
            throw new InvalidOperationException(Details(),e);
        }
    }
    internal static void Run(bool sockets,bool freshIds)
    {
        LanternViewTest.Prefab(true);
        using var wire=new LanternLoopback(sockets,freshIds);
        var host=wire.Join("host","Fixture"); var guest=wire.Join("guest","Fixture");
        int a=host.Accepted.Id,b=guest.Accepted.Id;
        host.Gear(HeldLantern.Gear,1); guest.Gear(HeldLantern.Gear,1);
        wire.Pump(()=>host.Lit(b) && guest.Lit(a),"host and guest lit");
        var late=wire.Join("late","Other");
        guest.Gear(HeldLantern.Gear,0);
        wire.Pump(()=>!host.Lit(b),"off");
        LanternViewTest.Check(!late.Lit(a) && !late.Lit(b) && !host.Lit(a) && !guest.Lit(b),"scene and self isolation");
        guest.Gear(HeldLantern.Gear,1); late.Scene("Fixture");
        wire.Pump(()=>late.Lit(a) && late.Lit(b) && host.Lit(b),"late snapshot");
        host.Gear(HeldLantern.Gear,0); host.Gear(HeldLantern.Gear,1); host.Gear("GEAR_Torch",17);
        wire.Pump(()=>late.Avatars[a].m_VisualData.m_GearInHands=="GEAR_Torch","ordered switch");
        LanternViewTest.Check(!late.Lit(a) && late.Lit(b),"independent owners");
        guest.Scene("Other");
        wire.Pump(()=>!late.Lit(b) && !host.Lit(b),"departing scene");
        guest.Scene("Fixture"); guest.Gear(HeldLantern.Gear,1);
        wire.Pump(()=>late.Lit(b),"reenter");
        wire.server.m_PlayersData.SetGameplayState(b,PlayerData.GamePlayState.Dead);
        wire.Pump(()=>!late.Lit(b) && !host.Lit(b),"death");
        wire.server.m_PlayersData.SetGameplayState(b,PlayerData.GamePlayState.Alive);
        guest.Gear(HeldLantern.Gear,1);
        wire.Pump(()=>late.Lit(b) && host.Lit(b),"respawn");
        var old=guest.Accepted;
        if (sockets) guest.Peer.Disconnect();
        else {
            wire.connections.RemoveAll(p=>ReferenceEquals(p,old));
            wire.server.m_PlayersData.OnPlayerDisconnect(old.Id);
        }
        wire.Pump(()=>wire.connections.All(p=>!ReferenceEquals(p,old)) && !late.Lit(b) && !host.Lit(b),"disconnect");
        wire.observers.Remove(guest); guest.Net.Stop();
        var replacement=wire.Join("replacement","Fixture");
        int next=replacement.Accepted.Id;
        LanternViewTest.Check(!late.Lit(b) && !host.Lit(b) && !late.Lit(next) && !host.Lit(next),"replacement starts dark");
        if (!sockets) LanternViewTest.Check(freshIds ? next!=b : next==b,"memory slot policy");
        wire.CheckRetiredPeer(old,replacement);
        replacement.Gear(HeldLantern.Gear,1);
        wire.Pump(()=>late.Lit(next) && host.Lit(next),"new owner");
        LanternViewTest.Check(b==next || !late.Lit(b) && !host.Lit(b),"departed slot still dark");
        replacement.Gear("GEAR_Torch",17);
        wire.Pump(()=>late.Avatars[next].m_VisualData.m_GearVariant==17 && !host.Lit(next),"current owner ordinary gear");
        replacement.Gear("",0);
        wire.Pump(()=>late.Avatars[next].m_VisualData.m_GearInHands=="" && host.Avatars[next].m_VisualData.m_GearInHands=="","current owner stow");
        Console.WriteLine($"GREEN lantern {(sockets?"IPv4 loopback":"in-memory transport")} host/guest, late replay, ordered switch/stow, death, disconnect, replacement {b}->{next}");
    }

    void CheckRetiredPeer(NetPeer retired,Observer replacement)
    {
        int vacated=retired.Id, current=replacement.Accepted.Id;
        (string,int) Gear(int id) {
            var data=server.m_PlayersData.GetPlayer(id).m_VisualData;
            return (data.m_GearInHands,data.m_GearVariant);
        }
        LanternViewTest.Check(!ReferenceEquals(retired,replacement.Accepted),"replacement has its own server peer");
        if(vacated!=current)
            LanternViewTest.Check(Gear(vacated)==("",0),"vacated slot starts empty");
        foreach(var (name,variant) in new[]{(HeldLantern.Gear,1),(HeldLantern.Gear,0),("",0),("GEAR_Torch",17)}) {
            var ownerGear=(HeldLantern.Gear,name==HeldLantern.Gear && variant==1 ? 0 : 1);
            if(Gear(current)!=ownerGear) {
                replacement.Gear(ownerGear.Item1,ownerGear.Item2);
                Pump(()=>Gear(current)==ownerGear,"establish current owner");
            }
            var stale=new NetDataWriter(); stale.Put(name); stale.Put(variant);
            var reader=new NetDataReader(stale.CopyData());
            server.ExecutePacketEvent((int)Packet.Type.ClientHoldigGear,retired,reader);
            LanternViewTest.Check(Gear(current)==ownerGear && (vacated==current || Gear(vacated)==("",0)) &&
                reader.AvailableBytes==stale.Length,$"retired peer {vacated}->{current} accepted '{name}'/{variant}");
        }
        Console.WriteLine($"GREEN {(sockets?"IPv4 loopback":"in-memory transport")} retired server peer {vacated}->{current} rejected for light, extinguish, stow and switch");
    }

    public void Dispose()
    {
        foreach(var c in observers) c.Net?.Stop();
        server.m_Instance.Stop();
    }
}
