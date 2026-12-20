using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Carcass;
using Carcass.ServerSide;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

class Regression
{
    static void Check(bool ok,string msg) { if(!ok) throw new Exception(msg); }
    internal sealed class MemoryWire : Transport
    {
        public long Clock=100;
        public List<NetPeer> Ends=new();
        public List<Wire.View> Views=new();
        public Server Server;
        public Action<int,NetDataReader> ClientReceive;
        internal override long Now => Clock;
        internal override List<NetPeer> Peers(Server s) => Ends.ToList();
        internal override bool Connected(Server s,NetPeer peer) => Ends.Any(p=>ReferenceEquals(p,peer));
        internal override void RemoveLive(NetPeer p,string id) => Views[p.Id].Removed.Add(id);
        internal override void Send(NetPeer p,Message message)
        {
            var r=new NetDataReader(message.Packet(Message.Response).CopyData());
            if(p.Id==0 && ClientReceive!=null) {
                ClientReceive(r.GetInt(),r);
                return;
            }
            Views[p.Id].Read(r.GetInt(),r,cmd=>Request(p.Id,cmd));
        }
        internal static NetPeer Endpoint(int id)
        {
            var p=(NetPeer)FormatterServices.GetUninitializedObject(typeof(NetPeer));
            typeof(LiteNetPeer).GetField("Id").SetValue(p,id);
            return p;
        }
        public MemoryWire(Server s)
        {
            Server=s;
            Rules.SetTransport(s,this);
            for (int i=0;i<3;i++) {
                Ends.Add(Endpoint(i));
                var p=s.GetPlayerDataByNetPeer(Ends[i]);
                p.m_Scene=i<2?"Fixture":"Other";
                p.m_Position=new Vector3(1,2,3);
                p.m_GamePlayState=PlayerData.GamePlayState.Alive;
                Views.Add(new Wire.View{State=new ClientSession(p.m_Scene)});
            }
        }
        public void Raw(int i,NetDataWriter packet)
        {
            var r=new NetDataReader(packet.CopyData());
            Server.ExecutePacketEvent(r.GetInt(),Ends[i],r);
        }
        public void Request(int i,Message req) => Raw(i,req.Packet(Message.Request));
        public Message Begin(int i,Body b,int[] take)
        {
            var req=Views[i].State.Start(b,take);
            Check(req!=null,"local start");
            Request(i,req);
            return req;
        }
    }
    internal static SceneData Reload(Server s,string saves)
    {
        FilesManager.SetSavesFolder(saves);
        var old=s.m_ScenesData.GetSceneData("Fixture");
        s.m_ScenesData.UnloadScene(s,"Fixture");
        Check(Directory.EnumerateFiles(saves,"*",SearchOption.AllDirectories).Any(),"missing scene file");
        s.m_ScenesData.LoadScene("Fixture");
        var loaded=s.m_ScenesData.GetSceneData("Fixture");
        Check(loaded!=null && loaded!=old,"real scene reload");
        return loaded;
    }

    internal static int Main(string[] args)
    {
        if(args[0]=="--rabbit") return RabbitWireTest.Run(args[1]);
        if(args[0]=="--client") return Carcass.ClientSide.Harvest.ClientMain(args.Skip(1).ToArray());
        if(args[0]=="--loopback"){Wire.Run(args[1]); return 0;}
        FilesManager.SetSavesFolder(args[1]);
        var s=Baseline.World();
        var wire=new MemoryWire(s);
        var scene=s.m_ScenesData.GetSceneData("Fixture");
        var v=wire.Views;
        var state=v[0].State;
        var sp=scene.m_AnimalSpawners["region"];
        var variants=File.ReadAllLines(args[0]);
        Check(variants.Length==17,"Sandbox variant count");
        var firstGroup=new Dictionary<string,int[]>();
        var recipes=new Dictionary<string,int[]> {
            ["Doe"]=new[]{32,1,2,0,0}, ["Stag"]=new[]{32,1,2,0,0}, ["Wolf"]=new[]{16,1,2,0,0},
            ["Bear"]=new[]{96,1,8,0,0}, ["Moose"]=new[]{112,1,10,0,0}, ["Rabbit"]=new[]{4,1,1,0,0},
            ["Ptarmigan"]=new[]{2,0,1,4,0}, ["CougarA"]=new[]{48,1,2,0,1}
        };
        foreach(string variant in variants) {
            var animal=Baseline.Animal(scene,variant);
            int before=sp.m_RespawnPending;
            animal.Damage(s,scene,1);
            Check(!state.Bodies.ContainsKey(animal.m_GUID),"nonfatal");
            animal.Damage(s,scene,20);
            animal.Death(s,scene);
            Check(state.Bodies.TryGetValue(animal.m_GUID,out var b),"no synchronized carcass for "+variant);
            Check(b.Prefab==variant && b.Valid() && v[1].State.Bodies.ContainsKey(b.Id) &&
                !scene.m_Animals.ContainsKey(b.Id) && v[0].Removed.Count(id=>id==b.Id)==1 && sp.m_RespawnPending==before+1,
                "death/replay "+variant);
            Check(b.Left.SequenceEqual(recipes[variant.Split('_')[1]]),"independent species recipe "+variant);
            var group=Species.Group(variant);
            if(firstGroup.TryGetValue(group,out var expected)) Check(expected.SequenceEqual(b.Left),"variant resources");
            firstGroup[group]=b.Left;
            wire.Begin(0,b,b.Left);
            wire.Clock+=state.Pending.Seconds*1000L;
            wire.Request(0,state.Finish());
            Check(!state.Bodies.ContainsKey(b.Id) && !v[1].State.Bodies.ContainsKey(b.Id) &&
                v[0].Paid.Last().SequenceEqual(b.Left),"exhaustion "+variant);
        }
        Check(firstGroup.Count==7 && v[0].Paid.Count==17 && firstGroup["bird"][3]>0 && firstGroup["cougar"][4]==1 &&
            !v[2].Inbox.Any() && !v[2].Removed.Any() && scene.m_Gears.Count==0,"group or scene isolation");
        Console.WriteLine("GREEN 17 Sandbox variants, 7 resource groups, nonfatal/death/replay, both clients remove all exhausted bodies");

        var other=Baseline.Animal(scene,"WILDLIFE_Doe");
        other.m_SpawnerGUID="";
        s.m_Timeline=(Timeline)FormatterServices.GetUninitializedObject(typeof(Timeline));
        s.m_Timeline.m_ElapsedInGameHours=1;
        other.m_IsBleeding=true; other.m_BleedingMinutesMax=9;
        other.SetActive(s,scene,true);
        s.m_Timeline=null;
        Check(state.Bodies.ContainsKey(other.m_GUID),"unbound natural animal");
        foreach(string bad in new[]{"summon","position","orientation","prefab"}) {
            var a=Baseline.Animal(scene,bad=="prefab"?"unknown":"WILDLIFE_Rabbit");
            a.m_Summoned=bad=="summon";
            if(bad=="position") a.m_Position=new Vector3(float.NaN,0,0);
            if(bad=="orientation") a.m_Rotation=new Quaternion(0,0,0,0);
            a.Damage(s,scene,99);
            Check(!state.Bodies.ContainsKey(a.m_GUID) && !scene.m_Animals.ContainsKey(a.m_GUID),bad);
        }
        s.m_Weather=(WeatherManager)FormatterServices.GetUninitializedObject(typeof(WeatherManager));
        s.m_Weather.m_CurrentWeatherSetType=(WeatherManager.WeatherType)8;
        var cat=Baseline.Animal(scene,"WILDLIFE_CougarA");
        cat.m_Owner=0; cat.m_PrefabAurora="WILDLIFE_CougarA_Aurora";
        var mismatch=Baseline.Animal(scene,"WILDLIFE_Wolf");
        mismatch.m_PrefabAurora="WILDLIFE_CougarA_Aurora"; mismatch.Damage(s,scene,99);
        Check(!state.Bodies.ContainsKey(mismatch.m_GUID),"inconsistent aurora group");
        wire.Raw(1,Wire.Sync(cat,0));
        Check(scene.m_Animals.ContainsKey(cat.m_GUID),"nonowner sync death");
        wire.Raw(0,Wire.Sync(cat,0)); wire.Raw(0,Wire.Sync(cat,0));
        var id=cat.m_GUID;
        Check(state.Bodies[id].Prefab==cat.m_PrefabAurora,"owner death and real aurora selection");
        var replaced=Baseline.Animal(scene,"WILDLIFE_Bear");
        var current=new AnimalEntity{m_GUID=replaced.m_GUID};
        scene.m_Animals[replaced.m_GUID]=current;
        replaced.Damage(s,scene,99);
        Check(scene.m_Animals.Remove(current.m_GUID) && !state.Bodies.ContainsKey(current.m_GUID),"replaced instance");

        var units=new[]{2,0,0,0,1};
        var a0=state.Start(state.Bodies[id],units);
        var a1=v[1].State.Start(v[1].State.Bodies[id],units);
        Parallel.Invoke(()=>wire.Request(0,a0),()=>wire.Request(1,a1));
        int win=state.Pending!=null?0:1, lose=1-win;
        var ws=v[win].State;
        var job=ws.Pending;
        Check(job?.Token!=Guid.Empty && v[lose].State.Pending==null,"one lease");
        var commit=ws.Finish();
        wire.Request(lose,commit);
        var forged=Message.Read(new NetDataReader(JsonSerializer.SerializeToUtf8Bytes(commit)));
        forged.Action=Guid.NewGuid();
        wire.Request(win,forged);
        Check(v[win].Paid.Count+v[lose].Paid.Count==17,"wrong actor/action");
        wire.Clock+=job.Seconds*1000L;
        wire.Request(win,commit); wire.Request(win,commit);
        var grant=v[win].Inbox.Last(m=>m.Op=="grant");
        int paid=v[win].Paid.Count;
        ws.Receive(grant,m=>{},(p,t)=>throw new Exception("client replay"));
        Check(paid+v[lose].Paid.Count==18 && ws.Bodies[id].Left.SequenceEqual(new[]{46,1,2,0,0}) &&
            v[lose].State.Bodies[id].Left.SequenceEqual(ws.Bodies[id].Left),"partial/replay");
        Console.WriteLine("GREEN simultaneous race, shared partial balances, actor/action checks and double finish/grant rejection");

        var player=s.GetPlayerDataByNetPeer(wire.Ends[0]);
        Message Start(int[] counts=null) => new Message {Op="start",Action=Guid.NewGuid(),Scene="Fixture",
            Id=id,Version=state.Bodies[id].Version,Take=counts??new[]{1,0,0,0,0}};
        void Reject(Message req,int i=0) {
            int before=v[i].Inbox.Count(m=>m.Op=="started");
            wire.Request(i,req);
            Check(before==v[i].Inbox.Count(m=>m.Op=="started"),"invalid start "+req.Op);
        }
        foreach(var bad in new[]{Array.Empty<int>(),new[]{1,2},new int[5],new[]{-1,0,0,0,0},
            new[]{int.MaxValue,0,0,0,0},new[]{1,0,0,1,0}}) Reject(Start(bad));
        var stale=Start(); stale.Version--; Reject(stale);
        var badToken=Start(); badToken.Token=Guid.NewGuid(); Reject(badToken);
        var invalid=Start(); invalid.Id="unknown"; Reject(invalid);
        Reject(Start(),2);
        foreach(var pos in new[]{new Vector3(float.NaN,0,0),new Vector3(10,2,3)}) { player.m_Position=pos; Reject(Start()); }
        player.m_Position=cat.m_Position;
        player.m_GamePlayState=PlayerData.GamePlayState.Dead; Reject(Start()); player.m_GamePlayState=PlayerData.GamePlayState.Alive;
        player.m_PlayerID=12; Reject(Start()); player.m_PlayerID=0;
        player.m_VisualData.m_InVehicle=true; Reject(Start()); player.m_VisualData.m_InVehicle=false;
        player.m_VisualData.m_LastAction=6; Reject(Start()); player.m_VisualData.m_LastAction=0;
        player.m_InteractionGUID="other"; Reject(Start()); player.m_InteractionGUID="";
        foreach(var bytes in new[]{Encoding.UTF8.GetBytes("{"),new byte[4096],Encoding.UTF8.GetBytes("null")}) {
            var packet=new NetDataWriter(); packet.Put(Message.Request); packet.Put(bytes); wire.Raw(0,packet);
        }
        var normal=new[]{1,0,0,0,0};
        wire.Begin(0,state.Bodies[id],normal);
        var simultaneous=Start();
        simultaneous.Id=other.m_GUID; simultaneous.Version=state.Bodies[other.m_GUID].Version; Reject(simultaneous);
        var cancel=state.Cancel(); wire.Request(0,cancel);
        cancel.Op="finish"; wire.Request(0,cancel);
        wire.Begin(0,state.Bodies[id],normal); var early=state.Finish(); wire.Request(0,early);
        Check(v[0].Inbox.Last().Op=="denied","early commit");
        wire.Clock+=30000;
        wire.Begin(0,state.Bodies[id],normal); var expired=state.Finish();
        wire.Clock+=30000; wire.Request(0,expired);
        Check(v[0].Inbox.Last().Op=="denied","timeout");
        wire.Begin(0,state.Bodies[id],normal); var walked=state.Finish();
        player.m_Position=new Vector3(100,0,0); Rules.Tick(s); player.m_Position=cat.m_Position;
        wire.Clock+=6000; wire.Request(0,walked);
        Check(v[0].Inbox.Last().Op=="denied","walked away and back");
        wire.Begin(0,state.Bodies[id],normal); var left=state.Finish();
        s.m_PlayersData.PlayerChangeScene(0,"Other",false); s.m_PlayersData.PlayerChangeScene(0,"Fixture",false);
        wire.Clock+=6000; wire.Request(0,left); Check(v[0].Inbox.Last().Op=="denied","scene round trip");
        wire.Begin(0,state.Bodies[id],normal); var disconnected=state.Finish();
        s.m_PlayersData.OnPlayerDisconnect(0);
        wire.Ends[0]=MemoryWire.Endpoint(0);
        player=s.GetPlayerDataByNetPeer(wire.Ends[0]);
        player.m_Scene="Fixture"; player.m_Position=cat.m_Position; player.m_GamePlayState=PlayerData.GamePlayState.Alive;
        wire.Clock+=6000; wire.Request(0,disconnected); Check(v[0].Inbox.Last().Op=="denied","reused slot");
        Console.WriteLine("GREEN invalid amounts/packet/actor/position/scene/state, early finish, cancel, expiry, distance, scene change, disconnect and slot reuse");

        wire.Begin(0,state.Bodies[id],normal);
        var wrong=state.Finish(); wrong.Token=Guid.NewGuid();
        wire.Clock+=6000; wire.Request(0,wrong);
        Check(v[0].Inbox.Last().Op=="denied","wrong token");
        wire.Clock+=30000;

        // A read-only / invalid world path cannot pay even a valid completed lease.
        var directory=FilesManager.s_SaveDirectory;
        string obstruction=Path.Combine(args[1],"regular-file");
        File.WriteAllText(obstruction,"x");
        FilesManager.s_SaveDirectory=obstruction;
        wire.Begin(0,state.Bodies[id],state.Bodies[id].Left);
        wire.Clock+=state.Pending.Seconds*1000L;
        wire.Request(0,state.Finish());
        Check(v[0].Inbox.Last().Op=="denied" && state.Bodies[id].Left[0]==46 &&
            JsonSerializer.Deserialize<List<Body>>(Rules.Save(scene)).Single(b=>b.Id==id).Left[0]==46,"failed checkpoint spent or paid");
        FilesManager.s_SaveDirectory=directory;
        var disk=FilesManager.LoadSceneFromFile("Fixture",s);
        Check(JsonSerializer.Deserialize<List<Body>>(disk.CarcassesV1).Single(b=>b.Id==id).Left[0]==46,"debit not on disk before later autosave");
        wire.Begin(0,state.Bodies[id],normal); var preSave=state.Finish();
        sp.m_NextRespawnAllowed=float.PositiveInfinity;
        scene=Reload(s,args[1]);
        Check(scene.m_AnimalSpawners["region"].m_NextRespawnAllowed==float.MaxValue,"Infinity save fix");
        wire.Clock+=6000; wire.Request(0,preSave);
        Check(v[0].Inbox.Last().Op=="denied","old token after reload");
        s.GetPlayerDataByNetPeer(wire.Ends[2]).m_Scene="Fixture";
        v[2].State=new ClientSession("Fixture");
        for(int i=0;i<3;i++) s.m_ScenesData.SendAllGears("Fixture",wire.Ends[i]);
        Check(v.All(x=>x.State.Bodies.Count==2 && x.State.Bodies[id].Left.SequenceEqual(new[]{46,1,2,0,0})),
            "disk restore, snapshot reset, late join");
        wire.Begin(0,state.Bodies[id],state.Bodies[id].Left); wire.Clock+=state.Pending.Seconds*1000L;
        var latest=state.Bodies[id];
        wire.Request(0,state.Finish());
        state.Receive(new Message{Op="body",Scene="Fixture",Body=latest},m=>{},(p,t)=>{});
        Check(!state.Bodies.ContainsKey(id),"stale visual update resurrected an exhausted body");
        scene=Reload(s,args[1]);
        for(int i=0;i<3;i++) s.m_ScenesData.SendAllGears("Fixture",wire.Ends[i]);
        Check(v.All(x=>!x.State.Bodies.ContainsKey(id) && x.State.Bodies.Count==1) &&
            scene.m_Gears.Count==0 && !scene.m_Animals.ContainsKey(id),"resurrection");
        var save=scene.Save();
        foreach(var malformed in new[]{"{","[{}]","null"}) {
            save.CarcassesV1=malformed; var bad=new SceneData(save,s);
            Check(Rules.Save(bad)=="[]","corrupt save fail closed");
        }
        save.CarcassesV1=null;
        Check(Rules.Save(new SceneData(save,s))=="[]","legacy scene");
        Console.WriteLine("GREEN real FilesManager disk save/unload/load twice, atomic debit, disk failure rollback, Infinity/partial/exhausted/legacy/corrupt, rejoin and stale visuals");
        return 0;
    }
}
