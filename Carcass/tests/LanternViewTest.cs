using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carcass;
using Carcass.ClientSide;
using Il2Cpp;
using LiteNetLib.Utils;
using SkyCoop;
using UnityEngine;
using N = System.Numerics;
using Player = SkyCoop.Comps.NetworkPlayer;

class LanternViewTest
{
    internal static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    static void Near(Vector3 a,Vector3 b,string message) => Check((a-b).sqrMagnitude<0.0000001f,message+" "+a+" "+b);
    internal static GameObject Child(GameObject parent,string name,Vector3 pos=default)
    {
        var obj=new GameObject(name);
        obj.transform.SetParent(parent.transform,false); obj.transform.localPosition=pos;
        return obj;
    }
    static MeshRenderer MeshPart(GameObject go,params Vector3[] vertices)
    {
        var bounds=new Bounds(vertices[0],Vector3.zero);
        foreach(var v in vertices) bounds.Encapsulate(v);
        go.AddComponent<MeshFilter>().sharedMesh=new(){bounds=bounds,vertices=vertices,isReadable=true};
        return go.AddComponent<MeshRenderer>();
    }
    internal static (Vector3 Handle,Vector3 Bulb) Prefab(bool readable)
    {
        var prefab=AssetManager.asset=new GameObject(HeldLantern.Gear);
        var group=Child(prefab,"art",new(.25f,.10f,.18f));
        group.transform.localRotation=new(N.Quaternion.CreateFromYawPitchRoll(.67f,.10f,.04f));
        group.transform.localScale=new(.8f,1.1f,1.2f);
        var body=Child(group,"tank");
        MeshPart(body,new(-.1f,0,-.08f),new(.1f,.14f,.08f));
        if(readable) MeshPart(Child(group,"vent cap",new(.02f,.43f,.01f)),new(-.02f,0,0),new(.02f,.02f,0));
        var bail=Child(group,readable?"bail":"detail",new(-.08f,.28f,.02f));
        MeshPart(bail,new(-.06f,0,0),new(.06f,0,0),new(-.06f,.13f,0),new(.06f,.13f,0));
        var intensity=prefab.AddComponent<KeroseneLampIntensity>();
        var cold=intensity.m_Glass=Child(group,"cold glass",new(0,.19f,0));
        MeshPart(cold,new(-.04f,-.04f,-.04f),new(.04f,.04f,.04f));
        var hot=intensity.m_LitGlass=Child(group,"lit glass",cold.transform.localPosition);
        MeshPart(hot,new(-.04f,-.04f,-.04f),new(.04f,.04f,.04f));
        hot.SetActive(false);
        var far=MeshPart(Child(group,"coarse"),new(-2,0,-2),new(2,2,2));
        prefab.AddComponent<LODGroup>().levels=new[]{new LOD{renderers=new[]{body.GetComponent<MeshRenderer>()}},new LOD{renderers=new[]{far}}};
        // Independent expected crest using the authored bail endpoints.
        var left=bail.transform.TransformPoint(new(-.06f,.13f,0));
        var right=bail.transform.TransformPoint(new(.06f,.13f,0));
        var handle=(left+right)*.5f;
        handle.y=Math.Max(left.y,right.y);
        if(!readable) {
            var corners=bail.GetComponent<MeshFilter>().sharedMesh.vertices.Select(bail.transform.TransformPoint).ToArray();
            handle.x=(corners.Min(v=>v.x)+corners.Max(v=>v.x))/2;
            handle.z=(corners.Min(v=>v.z)+corners.Max(v=>v.z))/2;
        }
        bail.GetComponent<MeshFilter>().sharedMesh.isReadable=readable;
        return (handle,cold.transform.position);
    }
    static void Build(Player p)=>Harvest.AddLantern(p,HeldLantern.Gear,Player.GearHandPose.Lantern,true);
    internal static Player Avatar(int id,bool initialize=true)
    {
        var body=new GameObject("player");
        var p=body.AddComponent<Player>(); p.m_PlayerID=id;
        p.m_Animator=body.AddComponent<Animator>();
        var hand=Child(body,"hand_r");
        p.m_Animator.hand=hand.transform;
        var middle=Child(hand,"middle_r_1",new(.015249f,.117553f,-.019513f));
        Child(Child(middle,"middle_r_2"),"middle_r_3",new(.01f,-.01f,.025f));
        Child(hand,"index_r_1",new(.032782f,.113867f,-.028985f));
        Child(hand,"ring_r_1",new(-.004755f,.114327f,-.013287f));
        PlayersManager.s_Players.Add(p);
        if(initialize) { Build(p); Harvest.LanternVisibility(p,true); }
        return p;
    }
    static Light Lamp(Player p)=>p.lamp.GetComponentsInChildren<Light>(true).Single();
    internal static bool Burning(Player p)=>Lamp(p).enabled && Lamp(p).gameObject.activeInHierarchy;
    static void Grip(bool readable)
    {
        var expected=Prefab(readable);
        var p=Avatar(1);
        var q=Avatar(2);
        Harvest.AddLantern(p,HeldLantern.Gear,Player.GearHandPose.Lantern,true);
        p.SetGear(HeldLantern.Gear,1); q.SetGear(HeldLantern.Gear,0);
        var hand=p.m_Animator.hand;
        var root=p.lamp.transform;
        Check(root.parent==hand && hand.children.Count(c=>c.name==HeldLantern.Gear)==1,"one hand-parented visual");
        var mid=hand.Find("middle_r_1"); var tip=mid.Find("middle_r_2/middle_r_3");
        var meshes=p.lamp.GetComponentsInChildren<MeshRenderer>(true);
        Check(meshes.Length==(readable?5:4) && meshes.Single(r=>r.name=="lit glass").enabled && !meshes.Single(r=>r.name=="cold glass").enabled,"glass/LOD selection");
        Near(Lamp(p).transform.localPosition,expected.Bulb,"glass center");
        Check(Lamp(p).type==LightType.Point && Lamp(p).intensity>0 && Lamp(p).range>1 && Lamp(p).cullingMask==-1,"world point light");
        for(int i=0;i<240;i++) {
            var phase=i*.08f;
            p.transform.localPosition=new(i*.023f,1-.6f*MathF.Abs(MathF.Sin(phase)),i*.01f);
            p.transform.localRotation=new(N.Quaternion.CreateFromYawPitchRoll(phase,0,0));
            p.transform.localScale=new(.9f,1.1f,1.04f);
            hand.localPosition=new(.19f,.32f+MathF.Sin(phase)*.1f,.08f);
            hand.localRotation=new(N.Quaternion.CreateFromYawPitchRoll(phase*.4f,MathF.Cos(phase),.5f));
            tip.localPosition=new(.01f,-.01f,.022f+.01f*MathF.Cos(phase));
            Harvest.PoseLantern(p);
            Near(root.TransformPoint(expected.Handle),(mid.position+tip.position)*.5f,"grip");
            Near((root.TransformPoint(Vector3.up)-root.position).normalized,Vector3.up,"upright");
            var previous=root.localPosition;
            Harvest.PoseLantern(p);
            Near(root.localPosition,previous,"drift");
            Check(Burning(p) && !Burning(q),"independent lamps");
        }
        p.SetGear(HeldLantern.Gear,0);
        Check(!Burning(p) && p.lamp.activeSelf && meshes.Single(r=>r.name=="cold glass").enabled,"extinguish in hand");
        p.SetGear(HeldLantern.Gear,1); q.SetGear(HeldLantern.Gear,1);
        Harvest.LanternVisibility(p,false);
        Harvest.LanternVisibility(p,true);
        Harvest.PoseLantern(p);
        Check(!Burning(p) && !p.lamp.activeSelf && Burning(q),"depart/reuse");
        p.SetGear(HeldLantern.Gear,1); p.SetGear("GEAR_Torch",17);
        Check(!Lamp(p).enabled && !p.lamp.activeSelf && !AssetManager.asset.transform.Find("art/lit glass").gameObject.activeSelf,"switch and prefab isolation");
        ModMain.Client.id=2; Harvest.PoseLantern(q);
        Check(!Burning(q) && !q.lamp.activeSelf,"no local duplicate");
        ModMain.Client.id=0;
        Harvest.ResetForScene();
        Check(!q.lamp.activeSelf && !Lamp(q).enabled,"scene teardown");
        PlayersManager.s_Players.Clear();
    }

    static void Visibility(bool early)
    {
        Prefab(true);
        var p=Avatar(1,false);
        var other=Avatar(2,false);
        Harvest.LanternVisibility(other,false);
        if(early) {
            Harvest.LanternVisibility(p,true);
            Build(other); Build(p);
            p.SetGear(HeldLantern.Gear,1);
        } else {
            Build(p); Build(other);
            Harvest.LanternVisibility(p,false);
            p.SetGear(HeldLantern.Gear,1);
            Check(!Burning(p),"snapshot hidden until present");
            Harvest.LanternVisibility(p,true);
        }
        other.SetGear(HeldLantern.Gear,1);
        Check(Burning(p) && !Burning(other),"visibility/snapshot order per avatar");
        Harvest.LanternVisibility(p,true);
        Harvest.LanternVisibility(p,false);
        Harvest.LanternVisibility(p,true);
        Check(!Burning(p) && p.m_VisualData.m_GearInHands=="","old occupancy cleared on departure");
    }

    static void Recovery(bool missingHand)
    {
        Prefab(true);
        var p=Avatar(1,false);
        var hand=p.m_Animator.hand;
        var prefab=AssetManager.asset;
        if(missingHand) p.m_Animator.hand=null; else AssetManager.asset=null;
        Harvest.LanternVisibility(p,true);
        Build(p); p.SetGear(HeldLantern.Gear,1);
        int before=AssetManager.lookups;
        for(int i=0;i<200;i++) Harvest.PoseLantern(p);
        Check(AssetManager.lookups-before<=1,"per-frame construction loop");
        p.m_Animator.hand=hand; AssetManager.asset=prefab;
        for(int i=0;i<8;i++) { Time.realtimeSinceStartup++; Harvest.PoseLantern(p); }
        Check(p.lamp && Burning(p) && p.lanternHandPose,"restored dependency must build, pose and light held lamp");
        var original=p.lamp;
        Build(p); p.SetGear("",0); p.SetGear(HeldLantern.Gear,1);
        Check(original==p.lamp && original.GetComponentsInChildren<Light>(true).Length==1 &&
              hand.children.Count(c=>c.name==HeldLantern.Gear)==1,"one registered visual after retry");
    }

    static void RetryLimit()
    {
        var p=Avatar(1,false);
        AssetManager.asset=null;
        int before=AssetManager.lookups;
        Harvest.LanternVisibility(p,true);
        Build(p); p.SetGear(HeldLantern.Gear,1);
        for(int i=0;i<200;i++) { Time.realtimeSinceStartup+=5; p.SetGear(HeldLantern.Gear,1); Harvest.PoseLantern(p); }
        Check(AssetManager.lookups-before is >1 and <=12,"bounded retries across repeated gear snapshots");
        Prefab(true);
        p.SetGear("",0); p.SetGear(HeldLantern.Gear,1);
        Time.realtimeSinceStartup+=5; Harvest.PoseLantern(p);
        Check(p.lamp && Burning(p),"fresh equip re-arms exhausted construction attempts");
    }

    static void LongRecovery(bool missingHand)
    {
        Prefab(true);
        var p=Avatar(1,false);
        var prefab=AssetManager.asset;
        var hand=p.m_Animator.hand;
        if(missingHand) p.m_Animator.hand=null; else AssetManager.asset=null;
        Harvest.LanternVisibility(p,true);
        p.SetGear(HeldLantern.Gear,1);
        // Keep the same equip through the quick retries and several slow retries.
        // Snapshots arrive more often than the cooldown and can change the variant.
        int before=AssetManager.lookups;
        for(int second=1;second<=1000;second++) {
            Time.realtimeSinceStartup++;
            if(second%3==0) p.SetGear(HeldLantern.Gear,second%2);
            for(int frame=0;frame<60;frame++) Harvest.PoseLantern(p);
        }
        Check(AssetManager.lookups-before<=12 && !p.lamp,"snapshot traffic bypassed construction cooldown");
        p.m_Animator.hand=hand; AssetManager.asset=prefab;
        for(int second=0;second<300 && !p.lamp;second++) {
            Time.realtimeSinceStartup++;
            Harvest.PoseLantern(p);
        }
        Check(p.lamp && p.lanternHandPose && Burning(p),"continued equip did not recover from prolonged dependency loss");
        Check(hand.children.Count(c=>c.name==HeldLantern.Gear)==1,"one hand visual after prolonged loss");
    }

    static void PoseRecovery(bool snapshot)
    {
        Prefab(true);
        var p=Avatar(1,false);
        p.failLampPose=true;
        Harvest.LanternVisibility(p,true);
        p.SetGear(HeldLantern.Gear,1); // The nested restoration fails after registration.
        var original=p.lamp;
        int lookups=AssetManager.lookups;
        Check(original && !p.lanternHandPose && p.registeredLampPoseCalls==1,"registration and failed hand pose");
        for(int second=0;second<1000;second++) {
            Time.realtimeSinceStartup++;
            for(int frame=0;frame<60;frame++) Harvest.PoseLantern(p);
        }
        Check(p.registeredLampPoseCalls is >1 and <=12,"unavailable hand pose must retry at bounded cost");
        p.failLampPose=false;
        int attempts=p.registeredLampPoseCalls;
        if(snapshot) p.SetGear(HeldLantern.Gear,0);
        for(int second=0;second<600;second++) {
            Time.realtimeSinceStartup++;
            Harvest.PoseLantern(p);
        }
        Check(p.lanternHandPose && p.registeredLampPoseCalls==attempts+1 && original.activeSelf &&
              Burning(p)==!snapshot,"successful stock hand pose completes restoration once with the current variant");
        Check(p.lamp==original && AssetManager.lookups==lookups && original.GetComponentsInChildren<Light>(true).Length==1 &&
              p.m_Animator.hand.children.Count(c=>c.name==HeldLantern.Gear)==1,"pose retry reused the registered visual");
    }

    static void PoseCancelled(bool depart)
    {
        Prefab(true);
        var p=Avatar(1,false);
        p.SetGear(HeldLantern.Gear,1);
        p.failLampPose=true;
        Build(p); // A failure inside the equipment hook must also return to its caller.
        Harvest.LanternVisibility(p,true);
        var original=p.lamp;
        if(depart) Harvest.LanternVisibility(p,false); else p.SetGear("GEAR_Torch",17);
        int calls=p.registeredLampPoseCalls;
        Time.realtimeSinceStartup+=300;
        Harvest.LanternVisibility(p,true);
        Harvest.PoseLantern(p);
        Check(!original.activeSelf && !Burning(p) && p.registeredLampPoseCalls==calls &&
              p.m_VisualData.m_GearInHands==(depart?"":"GEAR_Torch") && p.m_VisualData.m_GearVariant==(depart?0:17),
              "pending restoration must respect departure and gear changes");
        p.failLampPose=false;
        p.SetGear(HeldLantern.Gear,1);
        Check(p.lamp==original && p.lanternHandPose && Burning(p),"subsequent equip uses the registered visual");
    }

    static void StaticGrip(bool readable)
    {
        // geometry.log and handle.log describe one translated, scaled prefab
        // with a static knob, single glass hierarchy and no upright bail.
        var prefab=AssetManager.asset=new GameObject(HeldLantern.Gear);
        prefab.transform.localPosition=new(-20.380718f,1.720052f,22.139698f);
        prefab.transform.localScale=new(1.25f,1.25f,1.25f);
        var shell=Child(prefab,"KeroseneLampB");
        var body=MeshPart(shell,new(-.07097154f,.00088665f,-.08060360f),new(.07097154f,.15172556f,.08044022f),
            new(-.06026f,.26383f,-.06026f),new(.06026f,.26383f,.06026f),
            new(-.00706f,.29276f,-.00753f),new(.00706f,.29276f,.00753f),
            new(-.00506f,.30256447f,-.0054f),new(.00506f,.30256447f,.0054f));
        var glass=Child(Child(prefab,"GEAR_KeroseneLampBGlass"),"KeroseneLampBGlassMesh");
        MeshPart(glass,new(-.04998884f,.13385905f,-.04998884f),new(.04998884f,.19792755f,.04998884f));
        var staticMesh=shell.GetComponent<MeshFilter>().sharedMesh;
        staticMesh.name="KeroseneLampBStaticMesh";
        var glassMesh=glass.GetComponent<MeshFilter>().sharedMesh;
        glassMesh.name="KeroseneLampBGlassMesh";
        staticMesh.isReadable=glassMesh.isReadable=readable;
        var p=Avatar(1);
        p.SetGear(HeldLantern.Gear,1);
        var root=p.lamp.transform;
        var parts=p.lamp.GetComponentsInChildren<MeshFilter>(true);
        var model=parts.Single(f=>f.sharedMesh==staticMesh);
        Near(root.InverseTransformPoint(model.transform.TransformPoint(new(0,.30256447f,0))),new(0,.37820559f,0),"measured shell scale and pivot");
        var bail=parts.Where(f=>f.sharedMesh!=staticMesh && f.sharedMesh!=glassMesh).ToArray();
        Check(bail.Length>0,"measured static knob requires visible upright bail geometry");
        var verts=new List<Vector3>();
        foreach(var f in bail) {
            var renderer=f.GetComponent<MeshRenderer>();
            Check(renderer && renderer.enabled && renderer.gameObject.activeInHierarchy && renderer.sharedMaterial &&
                f.sharedMesh.triangles.Length>=6,"bail has visible triangles and material");
            var pts=f.sharedMesh.vertices;
            verts.AddRange(f.sharedMesh.triangles.Select(i=>root.InverseTransformPoint(f.transform.TransformPoint(pts[i]))));
        }
        // FPS measurements provide the target silhouette, including a bar
        // spanning the curled fingers above an open space over the knob.
        float top=verts.Max(v=>v.y);
        var bar=verts.Where(v=>v.y>top-.009f).ToArray();
        var hinges=verts.Where(v=>v.y<.34f).ToArray();
        Check(top>.48f && top<.52f && bar.Min(v=>v.z)<-.022f && bar.Max(v=>v.z)>.022f &&
              hinges.Any(v=>v.z<-.045f) && hinges.Any(v=>v.z>.045f),"upright hoop height, palm width and tank attachment");
        var grip=new Vector3((bar.Min(v=>v.x)+bar.Max(v=>v.x))*.5f,(bar.Min(v=>v.y)+top)*.5f,
            (bar.Min(v=>v.z)+bar.Max(v=>v.z))*.5f);
        var hand=p.m_Animator.hand;
        var middle=hand.Find("middle_r_1"); var tip=middle.Find("middle_r_2/middle_r_3");
        for(int i=0;i<60;i++) {
            hand.localRotation=new(N.Quaternion.CreateFromYawPitchRoll(i*.13f,MathF.Sin(i*.2f),.5f));
            Harvest.PoseLantern(p);
            Check((root.TransformPoint(grip)-(middle.position+tip.position)*.5f).sqrMagnitude<.000025f,"bar crosses animated palm");
            Near((root.TransformPoint(Vector3.up)-root.position).normalized,Vector3.up,"static lamp upright");
        }
        Near(Lamp(p).transform.localPosition,new(0,.16589330f*1.25f,0),"measured single glass center");
    }

    static void Cleanup(bool missingRoster)
    {
        Prefab(true);
        var p=Avatar(1); var q=Avatar(2);
        p.SetGear(HeldLantern.Gear,1); q.SetGear(HeldLantern.Gear,1);
        var roster=PlayersManager.s_Players;
        if(missingRoster) PlayersManager.s_Players=null; else p.failStow=true;
        var regression=Assembly.LoadFrom(System.IO.Path.Combine(AppContext.BaseDirectory,"Regression.dll"));
        var integrated=regression.GetType("Carcass.ClientSide.Harvest").GetMethod("CheckLanternCleanup")
            .CreateDelegate<Action<Action>>();
        try {
            integrated(Harvest.ResetForScene);
            Check(!Burning(p) && !Burning(q) && !p.lamp.activeSelf && !q.lamp.activeSelf,"every avatar dark after reset");
            Harvest.LanternVisibility(p,true);
            Harvest.PoseLantern(p);
            Check(!Burning(p),"failed stow cannot restore previous occupancy");
            integrated(()=>throw new Exception("injected lantern cleanup failure"));
        } finally { PlayersManager.s_Players=roster; }
    }
    static int Main(string[] args)
    {
        SkyCoop.Comps.NetworkPlayer.AfterSetGear=Harvest.RefreshLantern;
        int failures=0;
        void Run(string name,Action check) {
            PlayersManager.s_Players=new();
            try { check(); Console.WriteLine("GREEN "+name); }
            catch(Exception e) { failures++; Console.WriteLine("RED "+name+" "+e); }
        }
        if(args.Length!=0) {
            Run(args.Single(),()=>LanternLoopback.Run(args.Single()=="--loopback",args.Single()=="--memory-fresh"));
        } else {
            Run("selected production sender and stock encoder",LanternSender.Run);
            foreach(bool flag in new[]{true,false}) {
                Run("affine rig, 240 poses, two owners, reuse, self, teardown readable="+flag,()=>Grip(flag));
                Run("measured static lamp and glass, palm contact readable="+flag,()=>StaticGrip(flag));
                Run(flag?"visibility before construction":"hidden scene-entry snapshot applied on show",()=>Visibility(flag));
                Run("construction recovery missing "+(flag?"hand":"prefab"),()=>Recovery(flag));
                Run("same equip recovers after prolonged missing "+(flag?"hand":"prefab"),()=>LongRecovery(flag));
                Run("registered hand pose recovers via "+(flag?"snapshot":"late update"),()=>PoseRecovery(flag));
                Run("failed pose followed by "+(flag?"departure":"gear switch"),()=>PoseCancelled(flag));
                Run("integrated harvest and lantern reset missingRoster="+flag,()=>Cleanup(flag));
            }
            Run("retry limit and fresh equip",RetryLimit);
        }
        return failures==0?0:1;
    }
}
