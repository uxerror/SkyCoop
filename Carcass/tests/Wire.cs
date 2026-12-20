using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Threading;
using Carcass;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

// A host client and two remote clients, all going through the actual LiteNetLib endpoints.
// Run explicitly with test.py --loopback on a machine that permits binding IPv4 loopback.
class Wire : IDisposable
{
    internal sealed class View
    {
        public ClientSession State;
        public List<Message> Inbox=new();
        public List<string> Removed=new();
        public List<int[]> Paid=new();
        public NetManager Net;
        public NetPeer Peer;
        public void Read(int type, NetDataReader r, Action<Message> send)
        {
            if(type==(int)Packet.Type.ServerAnimalRemoved) { Removed.Add(r.GetString()); return; }
            if(type!=Message.Response) throw new Exception("unexpected packet "+type);
            var msg=Message.Read(r) ?? throw new Exception("decode");
            Inbox.Add(msg);
            State.Receive(msg,send,(species,take)=>Paid.Add(take));
        }
    }

    readonly Server server;
    readonly List<NetPeer> peers=new();
    readonly List<View> clients=new();
    Wire(Server s)
    {
        server=s;
        var l=new EventBasedNetListener();
        s.m_Instance=new NetManager(l){IPv6Enabled=false};
        l.ConnectionRequestEvent+=r=>r.AcceptIfKey("carcass-fixture");
        l.PeerConnectedEvent+=p=>peers.Add(p);
        l.NetworkReceiveEvent+=(p,r,ch,delivery)=>{
            s.ExecutePacketEvent(r.GetInt(),p,r);
            r.Recycle();
        };
        Bind(s.m_Instance);
    }
    static void Bind(NetManager m)
    {
        if(!m.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0)) throw new Exception("loopback bind");
    }
    void Join(string scene)
    {
        var l=new EventBasedNetListener();
        var v=new View {State=new ClientSession(scene),Net=new NetManager(l){IPv6Enabled=false}};
        clients.Add(v);
        l.NetworkReceiveEvent+=(p,r,ch,d)=>{
            v.Read(r.GetInt(),r,msg=>p.Send(msg.Packet(Message.Request),DeliveryMethod.ReliableOrdered));
            r.Recycle();
        };
        Bind(v.Net);
        v.Peer=v.Net.Connect("127.0.0.1",server.m_Instance.LocalPort,"carcass-fixture");
        Pump(()=>peers.Count==clients.Count && v.Net.ConnectedPeersCount==1);
        var player=server.GetPlayerDataByNetPeer(peers.Last());
        player.m_Scene=scene;
        player.m_Position=new Vector3(1,2,3);
        player.m_GamePlayState=PlayerData.GamePlayState.Alive;
    }
    void Pump(Func<bool> done)
    {
        var time=Stopwatch.StartNew();
        while(!done()) {
            if(time.ElapsedMilliseconds>9000) throw new Exception("loopback timeout");
            server.m_Instance.PollEvents();
            foreach(var v in clients) v.Net.PollEvents();
            Thread.Sleep(2);
        }
    }
    internal static NetDataWriter Sync(AnimalEntity a,float hp)
    {
        var w=new NetDataWriter();
        w.Put((int)Packet.Type.ClientAnimalControlReply);
        w.Put(a.m_GUID); w.Put(a.m_Position); w.Put(Quaternion.Identity);
        w.Put(0); w.Put(0); // animator parameter count
        w.Put(false); w.Put(hp); w.Put(0f); w.Put(0); w.Put(Vector3.Zero); w.Put(0f); w.Put(false);
        return w;
    }
    void RabbitRace(SceneData scene)
    {
        var views=clients.Take(2).ToArray();
        void Send(View v,Message msg) => v.Peer.Send(msg.Packet(Message.Request),DeliveryMethod.ReliableOrdered);
        foreach(var choice in new[]{"release","kill"}) {
            var a=Baseline.Animal(scene,"WILDLIFE_Rabbit");
            a.m_Owner=peers[0].Id; a.m_Active=true;
            var id=a.m_GUID;
            Send(views[1],RabbitWireTest.Request("stone",id));
            Pump(()=>views.All(v=>v.Removed.Contains(id) && v.Inbox.Any(m=>m.Op=="stunned" && m.Id==id)));
            foreach(var v in views) {
                var claim=RabbitWireTest.Request("claim",id);
                claim.Token=v.Inbox.Last(m=>m.Id==id && m.Op=="stunned").Token;
                Send(v,claim);
            }
            Pump(()=>views.Sum(v=>v.Inbox.Count(m=>m.Id==id && (m.Op=="held" || m.Op=="rabbit-denied")))==2);
            var winner=views.Single(v=>v.Inbox.Any(m=>m.Id==id && m.Op=="held"));
            var held=winner.Inbox.Last(m=>m.Id==id && m.Op=="held");
            var loser=views.Single(v=>v!=winner);
            Send(loser,RabbitWireTest.Reply(held,"kill"));
            Pump(()=>loser.Inbox.Count(m=>m.Op=="rabbit-denied" && m.Id==id)==2);
            Send(winner,RabbitWireTest.Reply(held,choice));
            Send(winner,RabbitWireTest.Reply(held,"kill"));
            Pump(()=>views.All(v=>v.Inbox.Any(m=>m.Id==id && m.Op=="escaped")) &&
                winner.Inbox.Any(m=>m.Id==id && m.Op=="rabbit-denied"));
            if(views.Sum(v=>v.Inbox.Count(m=>m.Id==id && m.Op=="carried"))!=(choice=="kill"?1:0) ||
                scene.m_Animals.ContainsValue(a)!=(choice=="release") || views.Any(v=>v.State.Bodies.ContainsKey(id)) ||
                clients[2].Inbox.Any(m=>m.Id==id)) throw new Exception("socket rabbit settlement");
        }
        Console.WriteLine("GREEN loopback: remote stone, contested live rabbit, foreign token use, release, single carry grant and duplicate kill");
    }

    internal static void Run(string saves)
    {
        FilesManager.SetSavesFolder(saves);
        var s=Baseline.World();
        var scene=s.m_ScenesData.GetSceneData("Fixture");
        using var wire=new Wire(s);
        wire.Join("Fixture"); wire.Join("Fixture"); wire.Join("Other");
        wire.RabbitRace(scene);
        var a=Baseline.Animal(scene,"WILDLIFE_CougarA");
        a.m_Owner=wire.peers[0].Id;
        var clients=wire.clients;
        clients[0].Peer.Send(Sync(a,0),DeliveryMethod.ReliableOrdered);
        wire.Pump(()=>clients.Take(2).All(v=>v.State.Bodies.ContainsKey(a.m_GUID) && v.Removed.Contains(a.m_GUID)));
        foreach(var v in clients.Take(2)) {
            var req=v.State.Start(v.State.Bodies[a.m_GUID],new[]{1,0,0,0,0});
            v.Peer.Send(req.Packet(Message.Request),DeliveryMethod.ReliableOrdered);
        }
        wire.Pump(()=>clients.Sum(v=>v.Inbox.Count(m=>m.Op=="started" || m.Op=="denied"))==2);
        var winner=clients.Single(v=>v.State.Pending?.Token!=Guid.Empty && v.State.Pending!=null);
        var timer=Stopwatch.StartNew();
        wire.Pump(()=>timer.Elapsed.TotalSeconds>=winner.State.Pending.Seconds+0.15);
        var finish=winner.State.Finish().Packet(Message.Request);
        winner.Peer.Send(finish,DeliveryMethod.ReliableOrdered);
        winner.Peer.Send(finish,DeliveryMethod.ReliableOrdered);
        wire.Pump(()=>winner.Paid.Count==1 && clients.Take(2).All(v=>v.State.Bodies[a.m_GUID].Left[0]==47)
            && winner.Inbox.Any(m=>m.Op=="denied"));
        if(clients[2].Inbox.Any() || clients[2].Removed.Any() || scene.m_Gears.Count!=0)
            throw new Exception("scene isolation");
        Regression.Reload(s,saves);
        clients[2].State=new ClientSession("Fixture");
        s.GetPlayerDataByNetPeer(wire.peers[2]).m_Scene="Fixture";
        s.m_ScenesData.SendAllGears("Fixture",wire.peers[2]);
        wire.Pump(()=>clients[2].State.Bodies.TryGetValue(a.m_GUID,out var b) && b.Left[0]==47);
        Console.WriteLine("GREEN loopback: owner death, two competing clients, one timed grant, replay rejected, disk reload and late join");
    }
    public void Dispose()
    {
        foreach(var v in clients) v.Net.Stop();
        server.m_Instance.Stop();
    }
}
