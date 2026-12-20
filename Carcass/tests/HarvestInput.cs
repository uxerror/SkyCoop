using System;
using System.Collections.Generic;
using System.Linq;
using Il2Cpp;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoop;
using SkyCoopClient;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static readonly string rabbitId=Guid.NewGuid().ToString();
        static List<Message> Sent=>ModMain.Client.sent;
        static void Deliver(Message m)
        {
            var r=new NetDataReader(m.Packet(Message.Response).CopyData());
            Check(Receive(r.GetInt(),r),"packet was not handled");
        }
        static void Tick(KeyCode? key=null)
        {
            Time.frameCount++;
            Time.realtimeSinceStartup+=0.02f;
            Input.key=key;
            Update();
            // Pinned CanvasUI.Update detects the rising edge of main Return
            // after the Harvest.Update prefix in ModMain.OnUpdate.
            if(key==KeyCode.Return && !uConsole.m_On) CanvasUI.ToggleChat();
        }
        static void Fixture(string prefab="WILDLIFE_Rabbit")
        {
            Reset();
            Time.frameCount++;
            GameManager.player=new();
            GameManager.condition=new();
            GameManager.hunger=new();
            GameManager.bag=new();
            GameManager.location=new();
            GameManager.camera=new();
            GameManager.m_IsPaused=GameManager.s_IsGameplaySuspended=false;
            InterfaceManager.immediate=InterfaceManager.cached=false;
            CanvasUI.m_ChatIsOpen=uConsole.m_On=Minimalizer.s_LoadingFlag=Physics.obstruction=false;
            ModMain.Client=new();
            ModMain.scene="Lake";
            Enter(ModMain.scene);
            Deliver(new Message {Op="body",Scene="Lake",Body=new Body { Id=rabbitId,Prefab=prefab,
                Version=1,Left=Species.Stock(prefab),Pose=new float[]{0,0,1,0,0,0,1} }});
            Tick();
            Check(focus==rabbitId,"fixture missing G prompt");
        }
        static void OpenRabbit()
        {
            Input.shift=true;
            try { Tick(KeyCode.G); } finally { Input.shift=false; }
            Check(opened==rabbitId,"Shift+G did not open rabbit");
        }
        static Message RequestMeat(KeyCode enter=KeyCode.KeypadEnter)
        {
            OpenRabbit();
            Tick(KeyCode.RightArrow);
            Tick(enter);
            return Sent.Last(m=>m.Op=="start");
        }
        static Message Accept(Message request)
        {
            var ack=new Message {Op="started",Id=rabbitId,Scene="Lake",Version=request.Version+1,
                Action=request.Action,Token=Guid.NewGuid(),Seconds=Species.Seconds(request.Take)};
            Deliver(ack);
            return ack;
        }
        static Message Commit()
        {
            var req=RequestMeat();
            var ack=Accept(req);
            Time.realtimeSinceStartup+=ack.Seconds+0.2f;
            Tick();
            var finish=Sent.Single(m=>m.Op=="finish");
            Check(finish.Action==req.Action && finish.Token==ack.Token,"finish lost identity");
            return new Message {Op="grant",Scene="Lake",Id=rabbitId,Action=req.Action,Token=ack.Token,
                Version=ack.Version,Take=req.Take};
        }
        static bool PromptPainted()
        {
            GUI.images.Clear();
            Draw();
            return LocateInk("SHIFT").HasValue;
        }
        static int InputTests()
        {
            Install();
            int failed=0;
            void Scenario(string name, Action test) {
                try {
                    Logger.errors.Clear(); Fixture(); test();
                    Check(Logger.errors.Count==0,string.Join("\n",Logger.errors));
                    Console.WriteLine("GREEN "+name);
                } catch(Exception e) { failed++; Console.WriteLine("RED "+name+" — "+e.Message); }
            }
            Scenario("stone retained after inspect, repeated Backspace, movement ownership",()=>{
                var p=GameManager.player;
                for(int i=0;i<3;i++) {
                    OpenRabbit(); Tick(KeyCode.Backspace); Tick();
                    Check(opened==null && focus==rabbitId && p.GetControlMode()==PlayerControlMode.Normal,"failed to close");
                }
                Check(p.modeWrites==0,$"harvest wrote global mode {p.modeWrites} times");
            });
            Scenario("second G cancels once, no same-frame reopen",()=>{
                OpenRabbit(); Update(); Check(opened==rabbitId,"read opening edge twice");
                Tick(KeyCode.G); Check(opened==null,"second G did not close");
                Update();
                Check(opened==null && Sent.Count==0,"G edge left menu open");
                Tick(); OpenRabbit();
            });
            Scenario("foreign lock acquired during selection",()=>{
                OpenRabbit(); GameManager.player.mode=PlayerControlMode.Locked;
                Tick(KeyCode.Backspace); Tick();
                Check(opened==null && focus==null && GameManager.player.mode==PlayerControlMode.Locked,"released foreign lock");
            });
            Scenario("camera free, displacement cancels before finish, range blocks prompt",()=>{
                var ack=Accept(RequestMeat());
                GameManager.camera.transform.forward=new(0,0,-1); Tick();
                Check(opened==rabbitId,"look cancelled work");
                GameManager.location.position=new(0.5f,0,0); Tick();
                Check(opened==null && Sent.Single(m=>m.Op=="cancel").Token==ack.Token,"movement did not cancel lease");
                GameManager.camera.transform.forward=default; Tick(); OpenRabbit();
                GameManager.location.position=new(0,0,5); Tick(); Tick();
                Check(opened==null && focus==null && !PromptPainted(),"out-of-range prompt");
            });
            Scenario("repaint and G respect inspect, controller, chat, pause and panel ownership",()=>{
                foreach(var set in new Action<bool>[] {v=>GameManager.player.inspecting=v,
                    v=>GameManager.player.controller=!v,v=>CanvasUI.m_ChatIsOpen=v,v=>uConsole.m_On=v,
                    v=>GameManager.m_IsPaused=v,v=>InterfaceManager.immediate=v,v=>GameManager.condition.dead=v,
                    v=>Minimalizer.s_LoadingFlag=v,v=>GameManager.s_IsGameplaySuspended=v,
                    v=>ModMain.Client.m_IsReady=!v}) {
                    Tick(); Check(PromptPainted(),"missing valid prompt");
                    set(true); Check(!PromptPainted(),"stale G on repaint");
                    Tick(KeyCode.G); Check(opened==null && !PromptPainted(),"invalid G");
                    set(false);
                }
                GameManager.camera=null; Tick();
                Check(focus==null && !PromptPainted(),"stale aim without camera");
            });
            Scenario("Esc belongs to game",()=>{
                OpenRabbit(); Tick(KeyCode.Escape); Check(opened==rabbitId,"raw Escape closed menu");
                GameManager.m_IsPaused=true; Tick(); Check(opened==null && GameManager.m_IsPaused,"pause ownership");
            });
            Scenario("main Enter belongs to exactly one UI",()=>{
                OpenRabbit();
                Tick(KeyCode.RightArrow); Tick(KeyCode.Return);
                Check(!CanvasUI.m_ChatIsOpen && Sent.Count(m=>m.Op=="start")==1,"Enter opened chat while starting work");
                GameManager.m_IsPaused=true; Tick(); Check(opened==null && GameManager.m_IsPaused,"pause ownership");
                GameManager.m_IsPaused=false; Tick(KeyCode.Return);
                Check(CanvasUI.m_ChatIsOpen,"ordinary Return no longer opens chat");
            });
            Scenario("cached HUD sample after stone inspect, G Enter Backspace then walk",()=>{
                InterfaceManager.cached=true;
                OpenRabbit(); Tick(KeyCode.Return); Tick(KeyCode.Backspace); Tick();
                Check(focus==rabbitId && PromptPainted() && GameManager.player.mode==PlayerControlMode.Normal,"prompt did not return");
                // MenuHook.InputManager_ProcessInput skips the native update while
                // chat is open. Its two movement postfixes then return Vector2.zero.
                Check(!CanvasUI.m_ChatIsOpen && GameManager.player.controller,"G prompt returned with gameplay input blocked");
                Physics.obstruction=true; Check(!PromptPainted(),"stale prompt through obstruction");
                Physics.obstruction=false; GameManager.location.position=new(0,0,6);
                Check(!PromptPainted(),"stale prompt after leaving reach");
            });
            Scenario("request timeout, late start cancelled, active disconnect clears UI",()=>{
                var req=RequestMeat(); Time.realtimeSinceStartup+=11; Tick(); Tick();
                Check(opened==null && focus==rabbitId,"request timeout");
                var late=Accept(req);
                Check(Sent.Single(m=>m.Op=="cancel").Token==late.Token,"late start leaked lease");
                Accept(RequestMeat()); ModMain.Client.m_HostEndPoint.ConnectionState=ConnectionState.Disconnected;
                Tick(); Check(session==null && opened==null && !PromptPainted(),"disconnect retained UI");
            });
            Scenario("pre-finish tool loss cancels without spending",()=>{
                GameManager.bag.tool=new(); OpenRabbit(); Tick(KeyCode.DownArrow); Tick(KeyCode.RightArrow);
                Tick(KeyCode.KeypadEnter); var ack=Accept(Sent.Single());
                GameManager.bag.tool.worn=true; Tick();
                Check(opened==null && Sent.Last().Op=="cancel" && Sent.Last().Token==ack.Token &&
                    GameManager.player.inventory.Count==0 && GameManager.hunger.charged==0,"tool loss consumed work");
            });
            Scenario("committed grant exactly once despite G, pause, lock and movement",()=>{
                var grant=Commit();
                GameManager.player.mode=PlayerControlMode.Locked;
                InterfaceManager.immediate=GameManager.m_IsPaused=true;
                GameManager.location.position=new(0,0,6); Tick(KeyCode.G);
                Deliver(grant); Deliver(grant);
                var item=GameManager.player.inventory.Single();
                Check(item.WeightKG.Kg==0.25f && item.m_FoodItem.m_CaloriesRemaining==125 &&
                    GameManager.hunger.charged==4.5f,"incorrect award");
                Check(GameManager.player.mode==PlayerControlMode.Locked && GameManager.m_IsPaused &&
                    !Sent.Any(m=>m.Op=="cancel"),"commit stole controls or cancelled");
            });
            Scenario("finish timeout releases menu, late grant preserves newer selection",()=>{
                var grant=Commit(); Time.realtimeSinceStartup+=20; Tick(); Tick(); OpenRabbit();
                var wrong=Guid.NewGuid(); var correct=grant.Token; grant.Token=wrong; Deliver(grant);
                Check(GameManager.player.inventory.Count==0,"wrong late token granted");
                grant.Token=correct; Deliver(grant); Deliver(grant);
                Check(opened==rabbitId && GameManager.player.inventory.Count==1,"lost late grant or newer selection");
            });
            Scenario("disconnect after finish fences old grant across rejoin",()=>{
                var grant=Commit(); ModMain.Client.m_HostEndPoint.ConnectionState=ConnectionState.Disconnected; Tick();
                Fixture(); Deliver(grant);
                Check(GameManager.player.inventory.Count==0 && opened==null,"stale reward crossed connection");
            });
            Scenario("bounded transition snapshots, idle frames stay quiet",()=>{
                int count()=>Logger.messages.Count(s=>s.StartsWith("Carcass input "));
                for(int i=0;i<100;i++) {OpenRabbit(); Tick(KeyCode.Backspace); Tick();}
                int transitions=count();
                for(int i=0;i<100;i++) Tick();
                Check(count()==transitions && transitions>0 && transitions<=80,"unbounded diagnostics");
                Check(Logger.messages.Any(s=>s.Contains("after-close") && s.Contains("mode=Normal") &&
                    s.Contains("inspect=False gear=GEAR_Stone") && s.Contains("context=HUD") &&
                    s.Contains("overlay=False") && s.Contains("chat=False")),"missing input-owner snapshot");
            });
            Scenario("cancel send throws during local reset and snapshot reset",CancelSendDuringReset);
            Scenario("late grant charges the dropped selected tool",DroppedToolGrant);
            Scenario("unpayable selected tool consumes the grant without loot",UnpayableToolGrant);
            Scenario("selected tool costs nothing on denial or pre-finish cancel",DeniedOrCancelledTool);
            Scenario("player replacement while native panel is bound or rebound",NativePlayerReplacement);
            return failed==0?0:42;
        }
    }
}
