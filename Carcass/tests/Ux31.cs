using System;
using System.Linq;
using Carcass;
using Carcass.ServerSide;
using SkyCoopServer;

internal static class RabbitWireTest
{
    internal static Message Request(string op,string id,int version=1) => new Message{
        Op=op,Id=id,Scene="Fixture",Version=version,Action=Guid.NewGuid()
    };
    internal static Message Reply(Message m,string op) => new Message{
        Op=op,Scene=m.Scene,Id=m.Id,Version=m.Version,Token=m.Token,Action=m.Action
    };
    static void Check(bool ok,string text) { if(!ok) throw new Exception(text); }
    internal static int Run(string saves)
    {
        try {
            FilesManager.SetSavesFolder(saves);
            var server=Baseline.World();
            var scene=server.m_ScenesData.GetSceneData("Fixture");
            var wire=new Regression.MemoryWire(server);
            foreach(string end in new[]{"ignore","release","disconnect","disk failure","kill"}) {
                var a=Baseline.Animal(scene,"WILDLIFE_Rabbit");
                a.m_Owner=0; a.m_Active=true;
                var id=a.m_GUID;
                wire.Request(1,Request("stone",id));
                var stun=wire.Views[0].Inbox.LastOrDefault(m=>m.Op=="stunned" && m.Id==id);
                Check(stun!=null && a.m_Health==10 && !wire.Views[0].State.Bodies.ContainsKey(id),
                    "remote stone must create a nonharvestable stun while preserving live HP");
                var claim=Request("claim",id); claim.Token=stun.Token;
                wire.BeginIfDeadForbidden(id);
                wire.Raw(0,Wire.Sync(new DataStr.AnimalEntity{m_GUID=id},0));
                Check(scene.m_Animals.ContainsValue(a) && a.m_Health==10,"stale controller report applied after rekey");
                a.Damage(server,scene,100);
                Check(a.m_Health==10 && !a.CanDespawn(9999),"late damage or population cleanup during stun");
                if(end=="ignore") {
                    wire.Clock+=60000; Rules.Tick(server);
                } else {
                    wire.Request(1,claim); wire.Request(0,claim);
                    var held=wire.Views[1].Inbox.Last(m=>m.Op=="held" && m.Id==id);
                    Check(!wire.Views[0].Inbox.Any(m=>m.Op=="held" && m.Id==id),"two holders");
                    var kill=Reply(held,"kill");
                    wire.Request(0,kill);
                    if(end=="disconnect") Rules.Leave(server,1);
                    else if(end=="disk failure") {
                        var dir=FilesManager.s_SaveDirectory;
                        int pending=scene.m_AnimalSpawners["region"].m_RespawnPending;
                        var obstruction=System.IO.Path.Combine(saves,"regular-file");
                        System.IO.Directory.CreateDirectory(saves);
                        System.IO.File.WriteAllText(obstruction,"x");
                        FilesManager.s_SaveDirectory=obstruction;
                        try { wire.Request(1,kill); } finally { FilesManager.s_SaveDirectory=dir; }
                        Check(scene.m_AnimalSpawners["region"].m_RespawnPending==pending,"failed save changed population");
                    } else wire.Request(1,Reply(held,end));
                    wire.Request(1,kill); wire.Request(1,claim);
                    int grants=wire.Views.Sum(v=>v.Inbox.Count(m=>m.Op=="carried" && m.Id==id));
                    Check(grants==(end=="kill"?1:0),"late kill, release or duplicate grant");
                }
                Check(!scene.m_Animals.ContainsKey(id) && !wire.Views[0].State.Bodies.ContainsKey(id),"old life accessible");
                Check(scene.m_Animals.ContainsValue(a)==(end!="kill"),"live recovery or kill removal");
                if(end!="kill") Check(a.m_Health==10 && !a.m_IsBeingHeld && a.m_AiState==4,"escaped rabbit not alive");
            }
            var denied=Baseline.Animal(scene,"WILDLIFE_Rabbit");
            denied.m_Owner=0; denied.m_Active=true;
            void RejectStone() {
                int count=wire.Views[0].Inbox.Count(m=>m.Op=="stunned");
                wire.Request(0,Request("stone",denied.m_GUID));
                Check(wire.Views[0].Inbox.Count(m=>m.Op=="stunned")==count && scene.m_Animals.ContainsValue(denied),"invalid stun accepted");
            }
            denied.m_Summoned=true; RejectStone(); denied.m_Summoned=false;
            denied.m_Prefab="WILDLIFE_Wolf"; RejectStone(); denied.m_Prefab="WILDLIFE_Rabbit";
            var player=server.GetPlayerDataByNetPeer(wire.Ends[0]);
            player.m_Position=new System.Numerics.Vector3(100,2,3); RejectStone(); player.m_Position=denied.m_Position;
            var oldId=denied.m_GUID;
            wire.Request(0,Request("stone",oldId));
            var claim2=Request("claim",oldId);
            claim2.Token=wire.Views[0].Inbox.Last(m=>m.Op=="stunned").Token;
            wire.Request(0,claim2);
            var held2=wire.Views[0].Inbox.Last(m=>m.Op=="held");
            wire.Clock+=46000;
            wire.Request(0,Reply(held2,"kill"));
            Check(wire.Views[0].Inbox.Last().Op=="rabbit-denied" && !Rules.SuspendedRabbit(denied),"hold expiry");
            denied.Damage(server,scene,100);
            var partial=wire.Views[0].State.Bodies[denied.m_GUID];
            wire.Begin(1,wire.Views[1].State.Bodies[partial.Id],new[]{1,0,0,0,0});
            wire.Request(0,Request("pickup",partial.Id,partial.Version));
            Check(wire.Views[0].Inbox.Last().Op=="rabbit-denied","harvest reservation bypass");
            wire.Clock+=30000;
            // Start again after the expired reservation and debit a single portion.
            Rules.Tick(server);
            wire.Views[1].State.Cancel();
            wire.Begin(1,wire.Views[1].State.Bodies[partial.Id],new[]{1,0,0,0,0});
            wire.Clock+=4000; wire.Request(1,wire.Views[1].State.Finish());
            partial=wire.Views[0].State.Bodies[partial.Id];
            wire.Request(0,Request("pickup",partial.Id,partial.Version));
            Check(wire.Views[0].Inbox.Last().Op=="rabbit-denied" && partial.Left[0]==3,"partial rabbit became whole");
            var whole=Baseline.Animal(scene,"WILDLIFE_Rabbit");
            whole.Damage(server,scene,11);
            var pickup0=Request("pickup",whole.m_GUID);
            var pickup1=Request("pickup",whole.m_GUID);
            System.Threading.Tasks.Parallel.Invoke(()=>wire.Request(0,pickup0),()=>wire.Request(1,pickup1));
            Check(wire.Views.Sum(v=>v.Inbox.Count(m=>m.Op=="carried" && m.Id==whole.m_GUID))==1 &&
                !Rules.Save(scene).Contains(whole.m_GUID),"dead pickup race");
            Console.WriteLine("GREEN remote stone, live HP, ignore, exclusive remote claim, release, disconnect, kill and replay");
            return 0;
        } catch(Exception e) {Console.WriteLine("RED rabbit transport: "+e);return 42;}
    }
    static void BeginIfDeadForbidden(this Regression.MemoryWire w,string id)
    {
        var req=Request("start",id); req.Take=new[]{1,0,0,0,0};
        w.Request(0,req);
        Check(w.Views[0].Inbox.Last().Op=="denied","stunned rabbit exposed bitmap stock");
    }
}
