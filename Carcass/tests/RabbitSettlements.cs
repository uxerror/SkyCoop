using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carcass.ServerSide;
using Il2Cpp;
using LiteNetLib;
using SkyCoop;
using SkyCoopServer;
using UnityEngine;
using static SkyCoopServer.DataStr;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        // Only delivery to player zero is delayed. Requests still run through
        // the patched server, including its real scene checkpoint.
        sealed class RabbitWorld
        {
            public readonly Server Host;
            public readonly SceneData Scene;
            public readonly Regression.MemoryWire Wire;
            List<Message> deferred;

            public RabbitWorld(string saves)
            {
                Fixture();
                FilesManager.SetSavesFolder(saves);
                Host=Baseline.World();
                Wire=new Regression.MemoryWire(Host);
                ModMain.scene="Fixture"; Enter(ModMain.scene);
                GameManager.location.position=new(1,2,2);
                Scene=Host.m_ScenesData.GetSceneData(ModMain.scene);
                Wire.ClientReceive=(type,reader)=>{
                    Check(type==Message.Response,"unexpected host packet");
                    if(deferred==null) Receive(type,reader);
                    else deferred.Add(Message.Read(reader));
                };
                ModMain.Client.wire=w=>Wire.Raw(0,w);
            }

            public List<Message> Capture(Action send)
            {
                deferred=new();
                try { send(); return deferred; }
                finally { deferred=null; }
            }

            public string Spawn(bool live,float x=1)
            {
                var a=Baseline.Animal(Scene,"WILDLIFE_Rabbit");
                a.m_Position=new(x,2,3);
                var id=a.m_GUID;
                if(live) {
                    a.m_Owner=1; a.m_Active=true;
                    Check(NetworkStone(new BaseAi{parentHook=new Comps.BaseAiHook{m_GUID=id}}),"stone hook");
                } else a.Damage(Host,Scene,100);
                return id;
            }

            public static void Interact(string id)
            {
                var body=session.Bodies.GetValueOrDefault(id)??stuns[id].Body;
                var camera=GameManager.camera.transform;
                camera.forward=new(0,0,1);
                camera.position=BodyView.Position(body)-camera.forward;
                Tick();
                Views[id].Interaction.PerformInteraction();
            }

            public Action Prepare(string id,bool kill)
            {
                if(!kill) return ()=>Interact(id);
                Interact(id);
                var hand=GameManager.player.m_ItemInHands?.m_WildlifeItem;
                Check(hand,"missing native hand");
                var held=carry.Request;
                Deliver(RabbitWireTest.Reply(held,"carried"));
                Check(GameManager.player.m_ItemInHands?.m_WildlifeItem==hand && !GameManager.player.inventory.Any(),
                    "carried before kill");
                Tick();
                return hand.OnKilled;
            }
        }

        static void PassDeadline()
        {
            Time.realtimeSinceStartup+=11;
            Tick();
        }

        static void WrongRabbitReplies(Message expected)
        {
            var before=HUDMessage.Last;
            foreach(var op in new[]{"carried","rabbit-denied"})
                foreach(Action<Message> change in new Action<Message>[] { m=>m.Id=Guid.NewGuid().ToString(),
                    m=>m.Action=Guid.NewGuid(), m=>m.Token=Guid.NewGuid(), m=>m.Version++, m=>m.Scene="Other" }) {
                    var wrong=RabbitWireTest.Reply(expected,op);
                    change(wrong); Deliver(wrong);
                }
            Check(GameManager.player.inventory.Count==0 && HUDMessage.Last==before,"mismatched rabbit reply had an effect");
        }

        static void LateRabbit(RabbitWorld w,bool kill,bool snapshot)
        {
            var id=w.Spawn(kill);
            var next=w.Spawn(true,1.5f);
            var submit=w.Prepare(id,kill);
            // This snapshot precedes the debit on the host. It reaches the
            // client after submission and before the original ordered replies.
            var refresh=w.Capture(()=>w.Host.m_ScenesData.SendAllGears("Fixture",w.Wire.Ends[0]));
            var replies=w.Capture(submit);
            Check(replies.Select(m=>m.Op).SequenceEqual(new[]{"carried",kill?"escaped":"remove"}) &&
                w.Scene.m_Animals.Count==1 && !Rules.Save(w.Scene).Contains(id),"host did not debit the rabbit");
            if(snapshot) refresh.ForEach(Deliver); else PassDeadline();

            var claim=w.Capture(()=>RabbitWorld.Interact(next));
            Check(claim.Any(m=>m.Op=="held"),"new claim was blocked");
            WrongRabbitReplies(replies[0]);
            replies.ForEach(Deliver);
            replies.ForEach(Deliver);
            var gear=GameManager.player.inventory.SingleOrDefault();
            var stock=gear?.m_BodyHarvest;
            Check(gear?.name=="GEAR_RabbitCarcass" && stock && stock.m_HasInitialized &&
                stock.m_MeatAvailableKG.Kg==1 && stock.m_GutAvailableUnits==1 && stock.m_HideAvailableUnits==1,
                "late debit did not yield one initialized carcass");
            claim.ForEach(Deliver);
            var hand=GameManager.player.m_ItemInHands?.m_WildlifeItem;
            Check(hand,"old reply cancelled the newer claim");
            hand.OnReleased();
            Deliver(RabbitWireTest.Reply(claim.Last(m=>m.Op=="held"),"carried"));
            Check(GameManager.player.inventory.Count==1 && !GameManager.player.m_ItemInHands,"released rabbit paid");
        }

        static void FailedRabbit(RabbitWorld w,bool kill,string saves)
        {
            var id=w.Spawn(kill);
            var submit=w.Prepare(id,kill);
            var region=w.Scene.m_AnimalSpawners["region"];
            var pending=region.m_RespawnPending;
            var previous=FilesManager.s_SaveDirectory;
            Directory.CreateDirectory(saves);
            var file=Path.Combine(saves,"regular-file");
            File.WriteAllText(file,"x");
            List<Message> replies;
            FilesManager.s_SaveDirectory=file;
            try { replies=w.Capture(submit); }
            finally { FilesManager.s_SaveDirectory=previous; }
            Check(replies.Select(m=>m.Op).SequenceEqual(kill ? new[]{"escaped","rabbit-denied"} : new[]{"rabbit-denied"}),
                "unexpected checkpoint reply order");
            Check(region.m_RespawnPending==pending && (kill ? w.Scene.m_Animals.Values.Single().m_Health==10 :
                Rules.Save(w.Scene).Contains(id)),"failed checkpoint spent host stock");
            if(!kill) PassDeadline();
            WrongRabbitReplies(replies.Last());
            replies.ForEach(Deliver);
            Check(!GameManager.player.inventory.Any() && !GameManager.player.m_ItemInHands && HUDMessage.Last!=null,
                "missing failure notice after "+string.Join(", ",replies.Select(m=>m.Op)));
            var end=HUDMessage.Count;
            Tick();
            replies.ForEach(Deliver);
            Deliver(RabbitWireTest.Reply(replies.Last(),"carried"));
            Check(HUDMessage.Count==end && !GameManager.player.inventory.Any(),"denial or grant replay after failure");
        }

        static void DeniedPickupThenRetry(RabbitWorld w)
        {
            var id=w.Spawn(false);
            var peer=w.Host.GetPlayerDataByNetPeer(w.Wire.Ends[0]);
            var position=peer.m_Position;
            peer.m_Position=new(100,2,3);
            var denial=w.Capture(w.Prepare(id,false)).Single();
            Check(denial.Op=="rabbit-denied" && Rules.Save(w.Scene).Contains(id),"expected a range denial");
            PassDeadline();
            peer.m_Position=position;
            var retry=w.Capture(w.Prepare(id,false));
            Check(retry[0].Op=="carried" && retry[0].Action!=denial.Action,"retry was not debited");
            Deliver(denial);
            Check(HUDMessage.Last!=null,"missing notice for the first pickup");
            Deliver(denial);
            Deliver(RabbitWireTest.Reply(denial,"carried"));
            Check(!GameManager.player.inventory.Any(),"denied pickup paid on replay");
            retry.ForEach(Deliver);
            retry.ForEach(Deliver);
            Check(GameManager.player.inventory.Count==1,"old denial interfered with a newer pickup of the same body");
        }

        static void DetachedRabbit(RabbitWorld w,bool kill,string boundary)
        {
            var player=GameManager.player;
            var id=w.Spawn(kill);
            var replies=w.Capture(w.Prepare(id,kill));
            Check(replies[0].Op=="carried","missing original grant");
            switch(boundary) {
            case "disconnect":
                ModMain.Client.m_HostEndPoint.ConnectionState=ConnectionState.Disconnected;
                Deliver(replies[0]); Tick();
                ModMain.Client=new(); Enter("Fixture"); break;
            case "session": Enter("Fixture"); break;
            case "scene": ModMain.scene="Other"; Tick(); ModMain.scene="Fixture"; break;
            case "player": GameManager.player=new(); Tick(); GameManager.player=player; break;
            case "peer": ModMain.Client.m_HostEndPoint=new(); break;
            case "client": ModMain.Client=new(){m_HostEndPoint=ModMain.Client.m_HostEndPoint}; break;
            }
            replies.ForEach(Deliver);
            Check(!player.inventory.Any() && !GameManager.player.inventory.Any(),"grant crossed "+boundary);
        }

        static void RabbitCapacity(RabbitWorld w)
        {
            var ids=Enumerable.Range(0,9).Select(i=>w.Spawn(false,1+(i-4)*.3f)).ToArray();
            var unpaid=new List<Message>();
            foreach(var id in ids.Take(8)) {
                var batch=w.Capture(w.Prepare(id,false));
                unpaid.Add(batch.Single(m=>m.Op=="carried"));
                PassDeadline();
            }
            RabbitWorld.Interact(ids[8]);
            Check(Sent.Count(m=>m.Op=="pickup")==8 && Rules.Save(w.Scene).Contains(ids[8]) && HUDMessage.Last!=null,
                "client submitted beyond capacity or did not explain the refusal");
            Deliver(unpaid[0]);
            RabbitWorld.Interact(ids[8]);
            unpaid.ForEach(Deliver);
            unpaid.ForEach(Deliver);
            Check(GameManager.player.inventory.Count==9 && Rules.Save(w.Scene)=="[]",
                "capacity lost an unpaid debit, blocked retry or paid a replay");
        }

        static int Main(string[] args)
        {
            if(args[0]=="--rabbit32") return RabbitInteractionTests(args[1]);
            if(args[0]!="--rabbit-settlements") return Regression.Main(args);
            Install();
            int failed=0;
            void Scenario(string name,Action<RabbitWorld,string> test) {
                try {
                    var saves=Path.Combine(args[1],name);
                    test(new RabbitWorld(saves),saves);
                    Console.WriteLine("GREEN "+name);
                } catch(Exception e) { failed++; Console.WriteLine("RED "+name+" — "+e); }
            }
            foreach(bool kill in new[]{false,true}) {
                var action=kill?"kill":"pickup";
                foreach(bool snapshot in new[]{false,true})
                    Scenario(action+(snapshot?"-snapshot":"-timeout"),(w,_)=>LateRabbit(w,kill,snapshot));
                Scenario(action+"-checkpoint-denied",(w,saves)=>FailedRabbit(w,kill,saves));
                foreach(var boundary in new[]{"disconnect","session","scene","player","peer","client"})
                    Scenario(action+"-"+boundary,(w,_)=>DetachedRabbit(w,kill,boundary));
            }
            Scenario("denied-pickup-then-retry",(w,_)=>DeniedPickupThenRetry(w));
            Scenario("settlement-capacity",(w,_)=>RabbitCapacity(w));
            return failed==0 ? 0 : 42;
        }
    }
}
