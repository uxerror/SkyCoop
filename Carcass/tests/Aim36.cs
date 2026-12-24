using System;
using System.Linq;
using Il2Cpp;
using SkyCoop;
using UnityEngine;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static int Aim36Tests()
        {
            Install();
            int failed=0;
            void Scenario(string name, Action<BodyView,BoxCollider> test,bool rabbit=false) {
                try {
                    Physics.surfaces=null;
                    Physics.centerHits=Array.Empty<Component>();
                    MeshRenderer.fixtureBounds=new Bounds{size=new(1,.24f,1)};
                    Fixture(rabbit ? "WILDLIFE_Rabbit" : "WILDLIFE_Stag");
                    if(rabbit) session.Bodies[rabbitId].Left[0]--; // partial rabbit uses the ground panel
                    var view=Views[rabbitId];
                    focus=null; // native selection can precede the next Update
                    test(view,view.Interaction.GetComponent<BoxCollider>());
                    Console.WriteLine("GREEN "+name);
                } catch(Exception e) {failed++; Console.WriteLine("RED "+name+" — "+e.Message);}
                finally {MeshRenderer.fixtureBounds=default; Physics.surfaces=null;}
            }
            RaycastHit Stock(BoxCollider box,Vector3 position,Vector3 point,Vector3 crosshair) {
                var camera=GameManager.camera.transform;
                camera.position=position;
                camera.forward=new Ray(position,crosshair-position).direction;
                var ray=new Ray(position,point-position);
                Check(box.bounds.IntersectRay(ray,out float d) && d>0,"invalid stock ray fixture");
                var n=ray.direction;
                return new RaycastHit{collider=box,point=position+new Vector3(n.x*d,n.y*d,n.z*d)};
            }
            GameObject Map(RaycastHit hit,GameObject stock=null) {
                GearItem gear=null;
                FindGround(hit,ref gear,ref stock);
                return stock;
            }
            RaycastHit Edge(BoxCollider box) {
                var c=box.bounds.center;
                float radius=box.size.x/2;
                return Stock(box,new(radius+.02f,1.65f,c.z),
                    new(radius-.01f,c.y+box.size.y/2,c.z),new(radius+.02f,c.y,c.z));
            }
            void Open(BodyView view) {
                Check(view.Interaction.PerformInteraction() && opened==rabbitId &&
                    InterfaceManager.bodyPanel.IsEnabled() && Sent.Count==0,"first native callback missed the stock panel");
                Check(!view.Interaction.PerformInteraction() && Sent.Count==0,"repeated opening press accepted");
            }
            void Refuse(BodyView view) {
                Check(!view.Interaction.PerformInteraction() && opened==null && native==null && Sent.Count==0,
                    "stale/obstructed callback accepted");
            }

            Scenario("stock edge maps with a center-ray miss",(v,box)=>{
                var hit=Edge(box);
                Check(!box.bounds.IntersectRay(new Ray(GameManager.camera.transform.position,GameManager.camera.transform.forward),out _),
                    "center ray should miss");
                Check(Map(hit)==v.Interaction.gameObject,"discarded exact native hit");
                Open(v);
            });
            Scenario("stock already supplied a target, first edge callback",(v,box)=>{
                Check(Map(Edge(box),v.Interaction.gameObject)==v.Interaction.gameObject,"stock mapping changed");
                Open(v);
            });
            foreach(var pos in new[]{new Vector3(0,1.70f,.97f),new Vector3(.35f,.72f,.68f),new Vector3(-1.6f,.45f,2.1f)})
                Scenario("direct face from "+pos,(v,box)=>{
                    var hit=Stock(box,pos,box.bounds.center,box.bounds.center);
                    Physics.surfaces=(r,d)=>SurfaceHits(r,d,new[]{new RaycastHit{
                        point=hit.point,normal=new(0,1,0),collider=box}});
                    Check(Map(hit)==v.Interaction.gameObject,"direct physical mapping missed");
                    Open(v);
                });
            Scenario("visible rabbit face with slope behind entry",(v,box)=>{
                var c=box.bounds.center;
                var pos=new Vector3(0,1.5f,c.z);
                var hit=Stock(box,pos,c,c);
                var slope=new RaycastHit{collider=new GameObject("slope").AddComponent<BoxCollider>(),
                    point=c+new Vector3(0,.05f,0),normal=new(.3f,.95f,0)};
                Physics.surfaces=(r,d)=>SurfaceHits(r,d,new[]{slope});
                Check(Map(hit)==v.Interaction.gameObject,"hidden center vetoed an exposed physical face");
                Open(v);
            },rabbit:true);
            Scenario("wall two millimeters before a large body",(v,box)=>{
                var c=box.bounds.center;
                var hit=Stock(box,new(0,1.4f,c.z),c,c);
                Check(Map(hit)==v.Interaction.gameObject,"initial hover");
                var wall=new RaycastHit{collider=new GameObject("wall").AddComponent<BoxCollider>(),
                    point=hit.point+new Vector3(0,.002f,0),normal=new(0,1,0)};
                Physics.surfaces=(r,d)=>SurfaceHits(r,d,new[]{wall});
                Refuse(v);
            });
            Scenario("collider moved off aim between hover and callback",(v,box)=>{
                var c=box.bounds.center;
                var hit=Stock(box,new(0,1.4f,c.z),c,c);
                Check(Map(hit)==v.Interaction.gameObject,"initial hover");
                box.transform.position+=new Vector3(1,0,0);
                Refuse(v);
            });
            Scenario("moved collider enters current aim before Update",(v,box)=>{
                box.transform.position+=new Vector3(1,0,0);
                var c=box.bounds.center;
                var hit=Stock(box,new(c.x,1.4f,c.z),c,c);
                Check(Map(hit)==v.Interaction.gameObject,"used creation-time bounds");
                Open(v);
            });
            foreach(string change in new[]{"turn","camera translation","next frame","new gear hit","cover","range","menu","disabled input"})
                Scenario("off-axis callback after "+change,(v,box)=>{
                    Map(Edge(box),v.Interaction.gameObject);
                    var cam=GameManager.camera.transform;
                    switch(change) {
                        case "turn": cam.forward=new(1,0,0); break;
                        case "camera translation": cam.position+=new Vector3(.3f,0,0); break;
                        case "next frame": Time.frameCount++; break;
                        case "new gear hit":
                            var gear=new GameObject("gear"); gear.AddComponent<GearItem>();
                            Check(Map(new RaycastHit{collider=gear.AddComponent<BoxCollider>()},gear)==gear,"gear stolen");
                            break;
                        case "cover": Physics.obstruction=true; break;
                        case "range": GameManager.location.position=new(0,0,-1.91f); break;
                        case "menu": InterfaceManager.immediate=true; break;
                        case "disabled input": GameManager.player.allowInteraction=false; break;
                    }
                    Refuse(v);
                });
            Scenario("camera range is independent of player reach",(v,box)=>{
                var c=box.bounds.center;
                var hit=Stock(box,new(0,4.5f,c.z),c,c);
                Check(!Map(hit),"camera range widened");
                Refuse(v);
            });
            Scenario("rabbit edge after turning onto empty margin",(v,box)=>{
                var c=box.bounds.center;
                var pos=new Vector3(0,1.5f,c.z);
                var hit=Stock(box,pos,c,c);
                Check(Map(hit)==v.Interaction.gameObject,"initial rabbit hover");
                var outside=new Vector3(box.size.x/2+.07f,c.y+box.size.y/2,c.z);
                var ray=new Ray(pos,outside-pos);
                Check(!box.bounds.IntersectRay(ray,out _) && v.RabbitAim.IntersectRay(ray,out _),"margin geometry");
                GameManager.camera.transform.forward=ray.direction;
                Refuse(v);
            },rabbit:true);
            foreach(bool gearFirst in new[]{true,false})
            foreach(bool reborn in new[]{false,true})
                Scenario($"gear ahead of floor inside rabbit margin, gear first={gearFirst} Reborn={reborn}",(v,box)=>{
                    var c=box.bounds.center;
                    var p=new Vector3(box.size.x/2+.09f,c.y,c.z);
                    GameManager.camera.transform.position=p+new Vector3(0,1.45f,0);
                    GameManager.camera.transform.forward=new(0,-1,0);
                    var floor=new RaycastHit{point=p,normal=new(0,1,0),
                        collider=new GameObject("floor").AddComponent<BoxCollider>()};
                    Check(Map(floor)==v.Interaction.gameObject,"initial floor mapping");
                    var item=new GameObject("gear");
                    if(reborn) item.AddComponent<Comps.DroppedGearVisual>(); else item.AddComponent<GearItem>();
                    var gear=new RaycastHit{point=p+new Vector3(0,.1f,0),normal=floor.normal,
                        collider=item.AddComponent<BoxCollider>()};
                    var surfaces=gearFirst ? new[]{gear,floor} : new[]{floor,gear};
                    Physics.surfaces=(r,d)=>SurfaceHits(r,d,surfaces);
                    Refuse(v);
                },rabbit:true);
            Scenario("physical neighbor moves closer in the callback frame",(v,box)=>{
                var b=new Body{Id=Guid.NewGuid().ToString(),Prefab="WILDLIFE_Stag",Version=1,
                    Pose=new float[]{1.5f,0,1,0,0,0,1},Left=Species.Stock("WILDLIFE_Stag")};
                Deliver(new Message{Op="body",Scene=session.Scene,Body=b});
                Tick();
                var c=box.bounds.center;
                var pos=c+new Vector3(0,1.6f,0);
                Check(Map(Stock(box,pos,c,c))==v.Interaction.gameObject,"initial mapping");
                var nearer=Views[b.Id].Interaction.GetComponent<BoxCollider>();
                nearer.transform.position=c+new Vector3(0,.05f,0);
                Refuse(v);
                Check(Map(Stock(nearer,pos,c,c))==nearer.gameObject && Views[b.Id].Interaction.PerformInteraction() &&
                    opened==b.Id,"new native pick did not select the nearer neighbor");
            });
            Scenario("new center target after an off-axis pick",(v,box)=>{
                var b=new Body{Id=Guid.NewGuid().ToString(),Prefab="WILDLIFE_Stag",Version=1,
                    Pose=new float[]{1.5f,0,1,0,0,0,1},Left=Species.Stock("WILDLIFE_Stag")};
                Deliver(new Message{Op="body",Scene=session.Scene,Body=b});
                Tick();
                Check(Map(Edge(box))==v.Interaction.gameObject,"initial off-axis mapping");
                var neighbor=Views[b.Id].Interaction.GetComponent<BoxCollider>();
                neighbor.size=new(.02f,.06f,.06f);
                neighbor.transform.position=GameManager.camera.transform.position+new Vector3(0,-.8f,0);
                Refuse(v);
            });
            Scenario("hidden stun retains geometry for delayed held reply",(v,box)=>{
                var c=box.bounds.center;
                var ray=new Ray(c+new Vector3(0,1.6f,0),new(0,-1,0));
                v.Dispose();
                UnityEngine.Object.Destroy(box); // end of frame between hidden and held
                Check(Hit(v,ray,4f,out _),"lost the geometry used to validate the held reply");
            },rabbit:true);
            foreach(bool ownFirst in new[]{false,true})
                Scenario("own collider and wall in sight query, own first="+ownFirst,(v,box)=>{
                    var c=box.bounds.center;
                    var own=Stock(box,c+new Vector3(0,1.5f,0),c,c);
                    Check(Map(own)==v.Interaction.gameObject,"initial mapping");
                    own.normal=new(0,1,0);
                    var wall=new RaycastHit{point=own.point+new Vector3(0,.03f,0),normal=own.normal,
                        collider=new GameObject("separate wall").AddComponent<BoxCollider>()};
                    var surfaces=ownFirst ? new[]{own,wall} : new[]{wall,own};
                    Physics.surfaces=(r,d)=>SurfaceHits(r,d,surfaces);
                    Refuse(v);
                });
            return failed==0 ? 0 : 42;
        }
    }
}
