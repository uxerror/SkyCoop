using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Text.Json.Nodes;
using System.Text.Json;
using Carcass.ClientSide;
using Il2Cpp;
using Il2CppTLD.Gear;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoop;
using SkyCoopClient;
using SkyCoopServer;
using UnityEngine;
using static SkyCoopServer.DataStr;

class GroundLampTest : IDisposable
{
    const string Lamp="GEAR_KeroseneLampB";
    static void Check(bool ok,string msg){if(!ok)throw new Exception(msg);}
    readonly Server s=Baseline.World(3);
    readonly List<NetPeer> connections=new();
    readonly List<Observer> clients=new();
    readonly bool sockets;
    static readonly FieldInfo sceneField=typeof(GroundBridge).Assembly.GetType("Carcass.ClientSide.Harvest")?
        .GetField("groundScene",BindingFlags.Static|BindingFlags.NonPublic);
    sealed class Observer {
        public NetManager net; public NetPeer peer,accepted;
        public Dictionary<string,GameObject> roots=new();
        public Dictionary<string,GearDataVisual> rows=new();
        public object scene=sceneField==null?null:Activator.CreateInstance(sceneField.FieldType,true);
        public int snapshots,removed,pickups,times;
        public GroundLampTest world;
        public string room;
        public byte[] lastVisual;
        public Action<GearDataVisual> retry;
        public void Select(){sceneField?.SetValue(null,scene);ModMain.room=room;}
        public void Receive(NetDataReader r,DeliveryMethod delivery) {
            Select(); var type=(Packet.Type)r.GetInt();
            GearsSync.Visual=Spawn;
            switch(type){
            case Packet.Type.ServerUpdateInGameTime:GroundBridge.TimePacket(r);times++;break;
            case Packet.Type.ClientSendGear:lastVisual=r.GetRemainingBytes();r=new NetDataReader(lastVisual);ClientHandle.ClientSendGear(r);break;
            case Packet.Type.ClientPickUpGear:ClientHandle.ClientPickUpGear(r);pickups++;break;
            case Packet.Type.ClientRemoveGear:
                string guid=r.GetString();GroundBridge.Remove(guid);roots.Remove(guid);rows.Remove(guid);removed++;break;
            default:return;
            }
            Check(r.AvailableBytes==0,"packet trailing bytes "+type);
        }
        public bool delayFactory;
        public void Spawn(GearDataVisual data) {
            snapshots++;
            if (retry!=null) {var action=retry;retry=null;action(data);return;}
            if(delayFactory && data.m_GearName==Lamp && data.m_Style!=0){GroundBridge.Factory(null,data);return;}
            if(!roots.TryGetValue(data.m_GUID,out var root)){
                root=roots[data.m_GUID]=new GameObject(data.m_GearName);
                if(data.m_GearName==Lamp){
                    var fx=new GameObject("FX");fx.transform.SetParent(root.transform,false);
                    fx.transform.localPosition=new Vector3(.00182f,.00329f,-.00496f);
                    var bulb=new GameObject("LightIndoor");bulb.transform.SetParent(fx.transform,false);
                    bulb.transform.localPosition=new Vector3(0,.167f,0); bulb.AddComponent<Light>().enabled=true;
                }
            }
            rows[data.m_GUID]=data;GroundBridge.Visual(root,data);
        }
        public void Clock(float h) {
            int before=times;ServerSend.SendTime(accepted,.65f,h,false,0,3);
            world.Pump(()=>times>before);
            Check(ModMain.Client.m_LastServerTime==h,"server elapsed hours in time packet");
        }
        public bool Lit(string id)=>roots[id].GetComponentsInChildren<Light>(true)
            .Count(l=>l.enabled && !l.gameObject.destroyed && l.gameObject.activeInHierarchy && l.type==LightType.Point && l.range>1 && l.intensity>0 && l.cullingMask!=0)==1;
    }
    GroundLampTest(bool sockets,string saves) {
        this.sockets=sockets;FilesManager.SetSavesFolder(saves);
        var events=new EventBasedNetListener();s.m_Instance=new NetManager(events){IPv6Enabled=false};
        s.m_Rules.m_CanUseTransitions=false;
        s.m_ScenesData.m_LoadedScenes.Add("Other",new SceneData{m_SceneName="Other"});
        s.m_Timeline=new Timeline(s){m_ElapsedInGameHours=40};
        events.ConnectionRequestEvent+=r=>r.AcceptIfKey("ground35");
        events.PeerConnectedEvent+=connections.Add;
        events.NetworkReceiveEvent+=(p,r,c,d)=>{s.ExecutePacketEvent(r.GetInt(),p,r);r.Recycle();};
        if(sockets)Start(s.m_Instance);
    }
    static void Start(NetManager net){Check(net.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0),"localhost bind");}
    void Pump(Func<bool> done) {
        var clock=Stopwatch.StartNew();
        while(!done()) {
            Check(clock.ElapsedMilliseconds<6000,"packet timeout");
            if(!sockets){LanternMemory.Deliver();continue;}
            s.m_Instance.PollEvents();foreach(var c in clients)c.net.PollEvents();Thread.Sleep(1);
        }
    }
    Observer Join(string room) {
        var c=new Observer{world=this,room=room};int id=clients.Count; clients.Add(c);
        if(sockets){
            var ev=new EventBasedNetListener();c.net=new NetManager(ev){IPv6Enabled=false};
            ev.NetworkReceiveEvent+=(p,r,ch,d)=>{c.Receive(r,d);r.Recycle();};
            Start(c.net);c.peer=c.net.Connect("127.0.0.1",s.m_Instance.LocalPort,"ground35");
            Pump(()=>connections.Count>id && c.peer.ConnectionState==ConnectionState.Connected);
            c.accepted=connections.Single(p=>p.Port==c.net.LocalPort);
        }else{c.peer=LanternMemory.Connect(connections,s,c.Receive,id);c.accepted=connections[id];}
        var player=s.GetPlayerDataByNetPeer(c.accepted);
        player.m_Scene=room;player.m_GamePlayState=PlayerData.GamePlayState.Alive;
        c.Select();Harvest.EnterRoom(room);
        return c;
    }
    static GearItemSaveDataProxy Saved(long fuel,bool on)=>new(){m_KeroseneLampItemSerialized=Utils.SerializeObject(
        new KeroseneLampItemSaveDataProxy{m_CurrentFuelLitersProxy=new(fuel),m_OnProxy=on,m_HoursPlayed=15})};
    string Drop(Observer c,string name,long fuel,long rate,bool on,float stockFinish=0,int stockStyle=0,string recipe="") {
        c.Select();
        var go=new GameObject(name);var gear=go.AddComponent<GearItem>();
        if(name==Lamp){var lamp=gear.m_KeroseneLampItem=go.AddComponent<KeroseneLampItem>();
            lamp.on=on;lamp.rate=new(rate);lamp.m_CurrentFuelLiters=new(fuel);}
        gear.save=Saved(fuel,false);
        gear.save.m_KeroseneLampItemSerialized=gear.save.m_KeroseneLampItemSerialized.Insert(1,"\"futureExtension\":{\"v\":[2,1]},");
        return DepositInstance(c,gear,stockStyle,recipe,stockFinish);
    }
    string DepositInstance(Observer c,GearItem gear,int stockStyle,string recipe,float stockFinish) {
        c.Select();
        if(c.accepted.Id==0) {
            GroundBridge.Preview(gear);
            if(gear.m_KeroseneLampItem)gear.m_KeroseneLampItem.on=false;
            GroundBridge.Stowed();
            GroundBridge.Place(gear);
        } else GroundBridge.Capture(gear);
        // Model the native unequip before the stock postfix.
        if(gear.m_KeroseneLampItem)gear.m_KeroseneLampItem.on=false;
        ClientSend.Sink=w=>c.peer.Send(w,DeliveryMethod.ReliableOrdered);
        var ids=c.rows.Keys.ToHashSet();
        GroundBridge.Deposit(gear,.4325f,stockStyle,recipe,3.5f,.75f,stockFinish);
        Pump(()=>c.rows.Keys.Except(ids).Any());return c.rows.Keys.Except(ids).Single();
    }
    void Enter(Observer c,string name) {
        c.room=name;c.Select();Harvest.ResetScene();Harvest.EnterRoom(name);
        Check(c.roots.Keys.All(id=>!c.Lit(id)),"scene reset left a light");
        c.roots.Clear();c.rows.Clear();
        var w=new NetDataWriter();w.Put((int)Packet.Type.ClientLoadedScene);w.Put(name);
        c.peer.Send(w,DeliveryMethod.ReliableOrdered);
        Pump(()=>s.GetPlayerDataByNetPeer(c.accepted).m_Scene==name);
    }
    void InvalidDeposits(Observer c,string id) {
        var scene=s.m_ScenesData.GetSceneData("Fixture");
        var before=scene.m_Gears[id].Save();int count=scene.m_Gears.Count;
        ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());s.ExecutePacketEvent(r.GetInt(),c.accepted,r);};
        foreach(var (style,finish,pot) in new[]{(0x3501,float.NaN,""),(0x3501,-1f,""),(0x3501,2f,id),
                                              (0x3502,2f,""),(0x3503,.5f,"")})
            ClientSend.SendGear(Lamp,default,default,"{}",1,style,"",-1,"",0,0,pot,finish);
        var retired=(NetPeer)typeof(object).GetMethod("MemberwiseClone",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(c.accepted,null);
        var request=new NetDataWriter();request.Put(id);
        s.ExecutePacketEvent((int)Packet.Type.ClientPickUpGear,retired,new NetDataReader(request.CopyData()));
        ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());s.ExecutePacketEvent(r.GetInt(),retired,r);};
        ClientSend.SendGear(Lamp,default,default,before.JSON,1,0x3501,"",-1,"",0,0,"",2);
        Check(count==scene.m_Gears.Count && scene.m_Gears[id].m_Visual.m_FinishProcessTime==before.FinishProcessTime &&
            scene.m_Gears[id].m_Data.m_JSON==before.JSON && scene.m_Gears[id].m_Visual.m_ProductGUID=="","foreign/stale deposit changed an existing GUID");
    }
    GearsSync.GearPickedElement Pickup(Observer c,string id) {
        var w=new NetDataWriter();w.Put((int)Packet.Type.ClientPickUpGear);w.Put(id);
        int n=c.pickups;c.peer.Send(w,DeliveryMethod.ReliableOrdered);Pump(()=>c.pickups>n);
        return GearsSync.picked;
    }
    void Snapshot(Observer c,int count) {
        int n=c.snapshots;s.m_ScenesData.SendAllGears("Fixture",c.accepted);
        Pump(()=>c.snapshots==n+count);
    }
    static GearItem Restore(GearsSync.GearPickedElement data,bool on) {
        var proxy=Utils.DeserializeObject<GearItemSaveDataProxy>(data.m_JSON);
        var obj=new GameObject(data.m_GearName);var gear=obj.AddComponent<GearItem>();
        gear.m_KeroseneLampItem=obj.AddComponent<KeroseneLampItem>();
        gear.m_KeroseneLampItem.rate=new(300);
        GroundBridge.Restore(data,gear,proxy);
        var lamp=Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(proxy.m_KeroseneLampItemSerialized);
        Check(proxy.m_CurrentHPProxy==43.25f && proxy.m_Other=="opaque:42","saved item changed");
        Check(lamp.m_OnProxy==on && lamp.m_HoursPlayed==700,"native on/time before Deserialize");
        Check(proxy.m_KeroseneLampItemSerialized.Contains("futureExtension") && gear.m_KeroseneLampItem.on==on &&
            gear.m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==lamp.m_CurrentFuelLitersProxy.m_Units,"native catch-up or lost nested data");
        return gear;
    }
    void Run() {
        var a=Join("Fixture");var b=Join("Fixture");a.Clock(40);b.Clock(40);
        var id=Drop(a,Lamp,600,300,true);Pump(()=>b.rows.ContainsKey(id));
        var v=b.rows[id];Console.WriteLine($"PLACED guid={id} style={v.m_Style} finish={v.m_FinishProcessTime} placer={a.Lit(id)} peer={b.Lit(id)}");
        Check(a.Lit(id) && b.Lit(id) && v.m_FinishProcessTime==42,"burning placement must illuminate both observers until host hour 42");
        var bulb=a.roots[id].GetComponentsInChildren<Light>(true).Single(l=>l.type==LightType.Point);
        Check(bulb.renderMode==LightRenderMode.ForcePixel && bulb.cullingMask==-1 && bulb.range==25 && bulb.intensity==2.4f &&
            Math.Abs(bulb.transform.localPosition.y-.17029f)<.00001f && !a.roots[id].transform.Find("FX").gameObject.activeSelf,
            "authored anchor, scene culling or native FX isolation");
        var other=Drop(b,Lamp,900,150,true);var dark=Drop(a,Lamp,800,400,false);
        var torch=Drop(a,"GEAR_Torch",0,0,false,49,1);
        var cook=Drop(a,"GEAR_RawMeatDeer",0,0,false,0,3,"GEAR_CookedMeatDeer");
        Pump(()=>b.rows.Count==5 && a.rows.Count==5);
        Check(a.Lit(other) && !a.Lit(dark) && !a.Lit(torch) && a.rows[torch].m_FinishProcessTime==49,"independent lighting and torch expiry");
        Check(b.rows[cook].m_Volume==3.5f && b.rows[cook].m_BeingCookedTime==.75f,"cooking fields");
        var root=a.roots[id];Snapshot(a,5);Snapshot(a,5);
        Check(a.roots[id]==root && root.GetComponentsInChildren<Light>(true).Length==2 && a.Lit(id),"duplicate replay created light");
        InvalidDeposits(b,id);
        var before=s.m_ScenesData.GetSceneData("Fixture");
        var raw=Utils.DeserializeObject<GearItemSaveDataProxy>(before.m_Gears[id].m_Data.m_JSON);
        Check(!Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(raw.m_KeroseneLampItemSerialized).m_OnProxy,
            "lit drop rewrote the native off-flag produced by unequip");
        s.m_ScenesData.UnloadScene(s,"Fixture");
        var path=Path.Combine(FilesManager.s_SaveDirectory,"17","Scenes","Fixture");
        var disk=JsonNode.Parse(File.ReadAllText(path));
        var legacy=disk["Gears"].AsArray().Single(n=>(string)n["GUID"]==dark).AsObject();
        legacy.Remove("Style");legacy.Remove("FinishProcessTime");legacy.Remove("DroppedTime");
        string oldJson=(string)legacy["JSON"];
        File.WriteAllText(path,disk.ToJsonString());
        s.m_ScenesData.LoadScene("Fixture");
        var after=s.m_ScenesData.GetSceneData("Fixture");
        Check(after!=before && after.m_Gears.Count==5 && after.m_Gears[id].m_Visual.m_DroppedTime==40,"real disk reload");
        var late=Join("Other");Check(Pickup(late,id)==null,"cross-scene pickup");
        late.delayFactory=true;Enter(late,"Fixture");Pump(()=>late.snapshots>=5);
        Check(!late.roots.ContainsKey(id),"factory delay");
        Minimalizer.s_LoadingFlag=true;late.Clock(41);Minimalizer.s_LoadingFlag=false;
        late.delayFactory=false;late.Clock(41);Check(late.Lit(id) && late.Lit(other) && !late.Lit(dark),"late load");
        s.m_Timeline.m_ElapsedInGameHours=41;
        var grant=Pickup(b,id);
        // The native inspection queue can drain much later. Use the server's
        // accepted pickup time even when the observer's clock has advanced.
        b.Clock(41.75f);var restored=Restore(grant,true);
        long remaining=restored.m_KeroseneLampItem.m_CurrentFuelLiters.m_Units;
        Check(grant.m_GUID==id && remaining==300 && restored.m_KeroseneLampItem.switches==0,"other player's authoritative half-fuel pickup");
        GearItem.nativeHours=710; // Native game double applies an extra ten hours.
        var catchup=Restore(grant,true).m_KeroseneLampItem;
        Check(catchup.m_CurrentFuelLiters.m_Units==300 && catchup.switches==1,"native double deduction");
        GearItem.nativeHours=700;
        Pump(()=>clients.All(c=>!c.roots.ContainsKey(id)));
        Check(!bulb.enabled && bulb.gameObject.destroyed,"removed child still emits");
        Check(Pickup(a,id)==null,"duplicate pickup");
        var moved=DepositInstance(b,restored,0,"",0);Pump(()=>late.rows.ContainsKey(moved));
        Check(moved!=id && late.rows[moved].m_FinishProcessTime==42,"reposition reset burn");
        s.m_Timeline.m_ElapsedInGameHours=42;
        foreach(var c in clients){c.Clock(42);Check(!c.Lit(moved) && c.Lit(other),"exact expiry independent of observers");}
        Enter(late,"Other");
        late.delayFactory=true;int seen=late.snapshots;
        Enter(late,"Fixture");Pump(()=>late.snapshots>=seen+5);
        late.delayFactory=false;Time.realtimeSinceStartup+=5;late.Clock(42);
        Check(!late.Lit(moved) && late.Lit(other),"scene return with expired deferred replay");
        Snapshot(late,5);Check(!late.Lit(moved),"expired replay");
        Check(Restore(Pickup(a,moved),false).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==0,"expired pickup refilled");
        Check(Pickup(b,cook).m_CookingResult=="GEAR_CookedMeatDeer","cooking pickup");
        Check(Pickup(b,dark).m_JSON==oldJson,"legacy untagged JSON changed");
        var flare=Drop(a,"GEAR_FlareA",0,0,false,85,1);Check(a.rows[flare].m_FinishProcessTime==85 && !a.Lit(flare),"flare controls");
        var unknown=Drop(a,Lamp,0,200,false,930,123);Check(!a.Lit(unknown),"unrecognized lamp style");
        var untouched=s.m_ScenesData.GetSceneData("Fixture").m_Gears[unknown].m_Data.m_JSON;
        Check(Pickup(b,unknown).m_JSON==untouched,"unknown metadata pickup");
        TestTransitions(a);
        a.Select();Harvest.ResetScene();Check(a.roots.Keys.All(g=>!a.Lit(g)),"disconnect cleanup");
    }
    static void TestTransitions(Observer observer) {
        observer.Select();
        var obj=new GameObject(Lamp);var gear=obj.AddComponent<GearItem>();var lamp=obj.AddComponent<KeroseneLampItem>();
        gear.m_KeroseneLampItem=lamp;lamp.on=true;lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(55);
        gear.save=Saved(55,false);
        GroundBridge.Preview(gear);GroundBridge.Stowed();GroundBridge.Cancel();lamp.on=false;GroundBridge.Place(gear);
        int style=-1;
        ClientSend.Sink=w=>{
            var r=new NetDataReader(w.CopyData());r.GetInt();r.GetString();Packet.GetVector3(r);Packet.GetQuaternion(r);
            r.GetString();r.GetFloat();style=r.GetInt();
        };
        GroundBridge.Deposit(gear,1,0,"",0,0,0);Check(style==0,"cancelled placement latched");
        lamp.on=true;lamp.paused=true;GroundBridge.Place(gear);
        GroundBridge.Deposit(gear,1,0,"",0,0,0);Check(style==0,"paused placement lit");
        lamp.paused=false;lamp.m_TurningOff=true;GroundBridge.Capture(gear);
        GroundBridge.Deposit(gear,1,0,"",0,0,0);Check(style==0,"extinguishing placement lit");
        lamp.m_TurningOff=false;lamp.rate=new(0);GroundBridge.Capture(gear);
        GroundBridge.Deposit(gear,1,0,"",0,0,0);Check(style==0,"guessed burn rate");
        lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(0);GroundBridge.Place(gear);
        GroundBridge.Deposit(gear,1,0,"",0,0,0);Check(style==0,"empty lamp lit");
        lamp.m_CurrentFuelLiters=new(55);gear.save.m_KeroseneLampItemSerialized="future/opaque";
        GroundBridge.Deposit(gear,1,0,"",0,0,0);
        Check(style==0 && gear.save.m_KeroseneLampItemSerialized=="future/opaque","unknown native data");
    }
    public void Dispose(){foreach(var c in clients)c.net?.Stop();if(sockets)s.m_Instance.Stop();}
    static int Main(string[] a){try{
        using(var test=new GroundLampTest(a.Length>1,a[0])) test.Run();
        var failures=new List<string>();
        void Case(string name, Action<GroundLampTest,Observer> body) {
            try {
                using var t=new GroundLampTest(a.Length>1,Path.Combine(a[0],name));
                var c=t.Join("Fixture");c.Clock(40);body(t,c);
                Console.WriteLine("PASS "+name);
            } catch(Exception e) { failures.Add(name+": "+e.Message);Console.WriteLine("FAIL "+failures.Last()); }
        }
        Case("serialized-fuel",(t,c)=>{
            var scene=t.s.m_ScenesData.GetSceneData(c.room);
            ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());t.s.ExecutePacketEvent(r.GetInt(),c.accepted,r);};
            foreach(var json in new[]{"{}",Utils.SerializeObject(Saved(0,true)),Utils.SerializeObject(Saved(600,true))}) {
                ClientSend.SendGear(Lamp,default,default,json,1,0x3501,"",-1,"",0,0,"",float.MaxValue);
                Check(scene.m_Gears.Count==0,"unverified positive lifetime was stored");
            }
        });
        Case("clock-unavailable",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);
            var row=t.s.m_ScenesData.GetSceneData(c.room).m_Gears[id];string json=row.m_Data.m_JSON;
            t.s.m_Timeline=null;
            Check(t.Pickup(c,id)==null && t.s.m_ScenesData.GetSceneData(c.room).m_Gears[id].m_Data.m_JSON==json,"invalid clock granted or removed row");
            t.s.m_Timeline=new Timeline(t.s){m_ElapsedInGameHours=41};
            Check(Restore(t.Pickup(c,id),true).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==300,"retry after clock recovered");
        });
        Case("burn-admission",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);
            var scene=t.s.m_ScenesData.GetSceneData(c.room);string original=scene.m_Gears[id].m_Data.m_JSON;
            void Reject(Action<JsonObject> edit,float duration,string fire="",int slot=-1,string recipe="") {
                var gear=JsonNode.Parse(original).AsObject();
                var inner=JsonNode.Parse((string)gear["m_KeroseneLampItemSerialized"]).AsObject();edit(inner);
                gear["m_KeroseneLampItemSerialized"]=inner.ToJsonString();
                ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());t.s.ExecutePacketEvent(r.GetInt(),c.accepted,r);};
                ClientSend.SendGear(Lamp,default,default,gear.ToJsonString(),1,0x3501,fire,slot,recipe,0,0,"",duration);
                Check(scene.m_Gears.Count==1 && scene.m_Gears[id].m_Data.m_JSON==original,"inconsistent tagged deposit accepted");
            }
            Reject(l=>l["m_CurrentFuelLitersProxy"]["m_Units"]=0,2);
            Reject(l=>l["m_CurrentFuelLitersProxy"]["m_Units"]=150,2);
            Reject(l=>l["m_CurrentFuelLitersProxy"]["m_Units"]=long.MaxValue,2);
            Reject(l=>l["m_CurrentFuelLitersProxy"]["m_units"]=0,2);
            Reject(l=>l["m_OnProxy"]="true",2);
            Reject(l=>l["SkyCoopGround35Burn"]=0,2);
            Reject(l=>l["SkyCoopGround35Burn"]=1,600);
            Reject(l=>l["SkyCoopGround35Burn"]=long.MaxValue,(float)(600d/long.MaxValue));
            Reject(l=>l["SkyCoopGround35Debit"]=-1,2);
            Reject(l=>l["SkyCoopGround35Debit"]=1,2);
            Reject(l=>{},float.MaxValue);Reject(l=>{},2,recipe:"recipe");Reject(l=>{},2,"fire",0);
            var oversized=t.Drop(c,Lamp,long.MaxValue,1,true);
            var opaque=scene.m_Gears[oversized];
            Check(opaque.m_Visual.m_Style==0 && !c.Lit(oversized) &&
                Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(Utils.DeserializeObject<GearItemSaveDataProxy>(opaque.m_Data.m_JSON)
                    .m_KeroseneLampItemSerialized).m_CurrentFuelLitersProxy.m_Units==long.MaxValue,"ordinary fallback discarded native fuel");
            var go=new GameObject(Lamp);var gearItem=go.AddComponent<GearItem>();
            var lamp=gearItem.m_KeroseneLampItem=go.AddComponent<KeroseneLampItem>();lamp.on=true;
            lamp.rate=new(300);lamp.m_CurrentFuelLiters=new(600);gearItem.save=Saved(600,true);
            int bytes=System.Text.Encoding.UTF8.GetByteCount(Utils.SerializeObject(gearItem.save));
            gearItem.save.m_Other+=new string('x',65520-bytes);
            string full=Utils.SerializeObject(gearItem.save);
            var largeId=t.DepositInstance(c,gearItem,0,"",0);
            Check(!c.Lit(largeId) && scene.m_Gears[largeId].m_Data.m_JSON==full,"optional tag displaced original item at packet size limit");
        });
        Case("invalid-save",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);
            var row=t.s.m_ScenesData.GetSceneData(c.room).m_Gears[id];
            row.m_Visual.m_FinishProcessTime=39;
            Check(t.Pickup(c,id)==null && t.s.m_ScenesData.GetSceneData(c.room).m_Gears.ContainsKey(id),"invalid interval granted original fuel");
            row.m_Visual.m_FinishProcessTime=float.MaxValue;
            t.Snapshot(c,1);Check(!c.Lit(id),"unbounded saved interval emitted a light");
            row.m_Visual.m_FinishProcessTime=42;
            row.m_Data.m_JSON="opaque/old";
            Check(t.Pickup(c,id)==null && row.m_Data.m_JSON=="opaque/old","malformed tagged save rewritten");
        });
        Case("sub-clock-fuel",(t,c)=>{
            t.s.m_Timeline.m_ElapsedInGameHours=100000;c.Clock(100000);
            var id=t.Drop(c,Lamp,1,300,true);
            Check(c.Lit(id),"one unit dark at placement hour 100000");
            for(int i=0;i<3;i++) {
                var gear=Restore(t.Pickup(c,id),true);
                Check(gear.m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==1,"positive fuel vanished at zero elapsed");
                id=t.DepositInstance(c,gear,0,"",0);
            }
            t.s.m_Timeline.m_ElapsedInGameHours=MathF.BitIncrement(100000);c.Clock(t.s.m_Timeline.m_ElapsedInGameHours);
            Check(!c.Lit(id) && Restore(t.Pickup(c,id),false).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==0,"small interval failed to expire");
        });
        Case("host-ticks",(t,c)=>{
            t.s.m_Weather=new WeatherManager(t.s);
            t.s.m_Timeline.m_ElapsedInGameHours=100000;c.Clock(100000);
            var id=t.Drop(c,Lamp,1,300,true);int start=c.times;
            for(int i=0;i<3;i++)t.s.m_Timeline.UpdateEverySecond();
            t.Pump(()=>c.times>=start+3);
            Check(t.s.m_Timeline.m_ElapsedInGameHours>100000 && !c.Lit(id),"stock tick stalled with a live lamp");
            Check(Restore(t.Pickup(c,id),false).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==0,"host tick failed to consume fuel");
        });
        Case("fractional-reposition",(t,c)=>{
            var id=t.Drop(c,Lamp,1,4,true);
            for(int i=1;i<=3;i++) {
                t.s.m_Timeline.m_ElapsedInGameHours=40+i/16f;c.Clock(t.s.m_Timeline.m_ElapsedInGameHours);
                var gear=Restore(t.Pickup(c,id),true);gear.m_KeroseneLampItem.rate=new(4);
                id=t.DepositInstance(c,gear,0,"",0);
                Check(c.rows[id].m_FinishProcessTime==40.25f,"sub-unit rounding reset expiry");
            }
            t.s.m_Timeline.m_ElapsedInGameHours=40.25f;c.Clock(40.25f);
            Check(!c.Lit(id) && Restore(t.Pickup(c,id),false).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==0,"fractional expiry");
        });
        Case("preview-transitions",(t,c)=>{
            var obj=new GameObject(Lamp);var gear=obj.AddComponent<GearItem>();
            var lamp=gear.m_KeroseneLampItem=obj.AddComponent<KeroseneLampItem>();
            lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(55);gear.save=Saved(55,false);
            int Style() {
                int style=-1;
                ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());r.GetInt();r.GetString();Packet.GetVector3(r);Packet.GetQuaternion(r);
                    r.GetString();r.GetFloat();style=r.GetInt();};
                GroundBridge.Place(gear);GroundBridge.Deposit(gear,1,0,"",0,0,0);return style;
            }
            lamp.on=true;GroundBridge.StartPreview(gear);lamp.paused=true;Check(Style()==0,"pause masked by active preview");
            lamp.paused=false;GroundBridge.StartPreview(gear);lamp.m_TurningOff=true;Check(Style()==0,"extinguishing masked by active preview");
            lamp.m_TurningOff=false;GroundBridge.StartPreview(gear);lamp.on=false;Check(Style()==0,"off without placement stow");
            lamp.on=true;GroundBridge.Preview(gear);GroundBridge.SwitchOff(lamp);lamp.on=false;GroundBridge.Stowed();
            Check(Style()!=0,"ordinary placement stow lost burning sample");
            lamp.on=true;GroundBridge.Preview(gear);lamp.on=false;GroundBridge.Stowed();GroundBridge.SwitchOff(lamp);
            Check(Style()==0,"explicit off after placement stow masked");
        });
        Case("placement-stow-pause",(t,c)=>{
            var go=new GameObject(Lamp);var gear=go.AddComponent<GearItem>();
            var lamp=gear.m_KeroseneLampItem=go.AddComponent<KeroseneLampItem>();
            int Style(bool separatePause) {
                lamp.paused=false;lamp.on=true;lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(55);gear.save=Saved(55,true);
                GroundBridge.StartPreview(gear);GroundBridge.Preview(gear);GroundBridge.Pause(lamp);
                lamp.paused=true;GroundBridge.Stowed();
                if(separatePause) GroundBridge.Pause(lamp);
                GroundBridge.Place(gear);
                int style=-1;
                ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());r.GetInt();r.GetString();Packet.GetVector3(r);
                    Packet.GetQuaternion(r);r.GetString();r.GetFloat();style=r.GetInt();};
                GroundBridge.Deposit(gear,1,0,"",0,0,0);return style;
            }
            Check(Style(false)==0x3501,"burning preview lost to its own placement pause");
            Check(Style(true)==0,"independent pause inherited placement exemption");
        });
        Case("preview-and-saved-switch",(t,c)=>{
            var go=new GameObject(Lamp);var gear=go.AddComponent<GearItem>();
            var lamp=gear.m_KeroseneLampItem=go.AddComponent<KeroseneLampItem>();
            lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(55);
            int Style(bool savedOn,string interruption) {
                lamp.on=true;gear.save=Saved(55,savedOn);GroundBridge.StartPreview(gear);
                if(interruption=="empty hands") { GroundBridge.Preview(null);GroundBridge.Stowed(); }
                if(interruption=="off") GroundBridge.SwitchOff(lamp);
                if(interruption=="cancel") GroundBridge.Cancel();
                var placed=gear.Rewrap();
                Check(!ReferenceEquals(gear,placed) && gear==placed,"native identity fixture");
                lamp.on=false;GroundBridge.Place(placed);GroundBridge.Exit();
                if(interruption=="late off") GroundBridge.SwitchOff(lamp);
                int style=-1;
                ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());r.GetInt();r.GetString();Packet.GetVector3(r);
                    Packet.GetQuaternion(r);r.GetString();r.GetFloat();style=r.GetInt();};
                GroundBridge.Deposit(placed.Rewrap(),1,0,"",0,0,0);return style;
            }
            Check(Style(true,"")==0x3501,"lit preview and native saved switch lost before stock postfix");
            Check(Style(true,"empty hands")==0x3501,"unequipping an empty hand erased the object being placed");
            Check(Style(false,"")==0 && Style(true,"off")==0 && Style(true,"cancel")==0 && Style(true,"late off")==0,
                "uncorroborated, extinguished or cancelled sample carried over");
        });
        Case("restore-inside-cancel",(t,c)=>{
            var go=new GameObject(Lamp);var gear=go.AddComponent<GearItem>();
            var lamp=gear.m_KeroseneLampItem=go.AddComponent<KeroseneLampItem>();
            lamp.on=true;lamp.rate=new(11);lamp.m_CurrentFuelLiters=new(55);gear.save=Saved(55,false);
            GroundBridge.Preview(gear);lamp.on=false;GroundBridge.Stowed();
            GroundBridge.CancelPrefix(); // Before a nested RestoreTransform postfix can send.
            int style=-1;
            ClientSend.Sink=w=>{var r=new NetDataReader(w.CopyData());r.GetInt();r.GetString();Packet.GetVector3(r);
                Packet.GetQuaternion(r);r.GetString();r.GetFloat();style=r.GetInt();};
            GroundBridge.Deposit(gear,1,0,"",0,0,0);
            Check(style==0,"cancelled stow tagged an ordinary restore");
        });
        Case("integer-volume-converter",(t,c)=>{
            Utils.scalarVolume=true;
            try {
                var id=t.Drop(c,Lamp,600,300,true);
                Check(c.Lit(id),"verified scalar fuel went through Style 0");
                t.s.m_Timeline.m_ElapsedInGameHours=41;
                Check(Restore(t.Pickup(c,id),true).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==300,
                    "converted fuel failed to settle in its original representation");
            } finally { Utils.scalarVolume=false; }
        });
        Case("removed-replay",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);var visual=c.rows[id];var old=c.roots[id];
            c.roots.Remove(id);c.Spawn(visual);
            Check(!old.GetComponentsInChildren<Light>(true).Any(l=>l.enabled && l.type==LightType.Point) && c.Lit(id),"replacement root");
            t.Pickup(c,id);t.Pump(()=>!c.roots.ContainsKey(id));
            c.Spawn(visual);Check(!c.Lit(id),"retired GUID relit");
            c.delayFactory=true;c.Spawn(visual);c.delayFactory=false;int count=c.snapshots;
            Time.realtimeSinceStartup+=5;c.Clock(40);Check(c.snapshots==count,"retired GUID deferred");
        });
        Case("old-scene-replay",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);var visual=c.rows[id];var bytes=c.lastVisual;t.Enter(c,"Other");c.Clock(40);
            int seen=c.snapshots;ClientHandle.ClientSendGear(new NetDataReader(bytes));
            Check(c.snapshots==seen,"old wire snapshot entered new scene");
            c.Spawn(visual);Check(!c.Lit(id),"old scene emitted after entry");
            c.delayFactory=true;c.Spawn(visual);c.delayFactory=false;int count=c.snapshots;
            Time.realtimeSinceStartup+=5;c.Clock(40);Check(c.snapshots==count,"old scene was queued");
        });
        Case("retirement-during-retry",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);var visual=c.rows[id];
            c.delayFactory=true;c.Spawn(visual);c.delayFactory=false;
            c.retry=v=>{GroundBridge.Remove(id);throw new InvalidOperationException("factory interrupted");};
            Time.realtimeSinceStartup+=5;c.Clock(40);
            int seen=c.snapshots;Time.realtimeSinceStartup+=5;c.Clock(40);
            Check(c.retry==null && c.snapshots==seen && !c.Lit(id),"factory exception resurrected retired GUID");
        });
        Case("saved-world-restart",(t,c)=>{
            var id=t.Drop(c,Lamp,1_000_000_001,300_000_000,true);
            t.s.m_Timeline.m_ElapsedInGameHours=41.5f;
            string dir=FilesManager.s_SaveDirectory;
            string file=Path.Combine(dir,"timeline-test.json");
            t.s.m_ScenesData.UnloadScene(t.s,c.room);
            File.WriteAllText(file,JsonSerializer.Serialize(t.s.m_Timeline.Save()));
            using var next=new GroundLampTest(t.sockets,Path.GetDirectoryName(dir));
            next.s.m_Timeline=new Timeline(next.s,JsonSerializer.Deserialize<Timeline.SaveData>(File.ReadAllText(file)));
            next.s.m_ScenesData.m_LoadedScenes.Remove("Fixture");next.s.m_ScenesData.LoadScene("Fixture");
            var peer=next.Join("Fixture");peer.Clock(next.s.m_Timeline.m_ElapsedInGameHours);next.Snapshot(peer,1);
            Check(peer.Lit(id),"valid persisted interval lost at restart");
            var item=Restore(next.Pickup(peer,id),true);
            Check(item.m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==550_000_001,"large integer fuel settled through a float fraction");
        });
        Case("legacy-tagged-row",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,false);var row=t.s.m_ScenesData.GetSceneData(c.room).m_Gears[id];
            row.m_Visual.m_Style=0x3502;row.m_Visual.m_FinishProcessTime=42;
            t.Snapshot(c,1);Check(c.Lit(id),"bounded 3.5 save lost light");
            t.s.m_Timeline.m_ElapsedInGameHours=41;
            Check(Restore(t.Pickup(c,id),true).m_KeroseneLampItem.m_CurrentFuelLiters.m_Units==300,"bounded 3.5 save fuel");
        });
        Case("restore-fallback",(t,c)=>{
            var id=t.Drop(c,Lamp,600,300,true);t.s.m_Timeline.m_ElapsedInGameHours=41;
            var grant=t.Pickup(c,id);
            foreach(var name in new[]{Lamp,"GEAR_Other"}) {
                var proxy=Utils.DeserializeObject<GearItemSaveDataProxy>(grant.m_JSON);
                var original=proxy.m_KeroseneLampItemSerialized;
                var obj=new GameObject(name);var gear=obj.AddComponent<GearItem>();
                var lamp=gear.m_KeroseneLampItem=obj.AddComponent<KeroseneLampItem>();lamp.rate=new(300);
                lamp.badClock=true;
                TimeOfDay.hours=name==Lamp ? float.NaN : 700;
                try { GroundBridge.Restore(grant,gear,proxy); }
                finally { TimeOfDay.hours=700; }
                Check(!lamp.on && lamp.switches==0 && lamp.m_CurrentFuelLiters.m_Units==300 &&
                    proxy.m_KeroseneLampItemSerialized==original,"failed rebase or wrong instance altered settled item");
            }
        });
        if(failures.Count>0)throw new Exception(string.Join(" | ",failures));
        Console.WriteLine("GREEN ground lamp packets, observers, scene file and pickups");return 0;}
        catch(Exception e){Console.WriteLine("RED "+e);return 42;}}
}
