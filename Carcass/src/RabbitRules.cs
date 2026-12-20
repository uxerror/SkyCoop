using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using LiteNetLib;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

namespace Carcass.ServerSide
{
    public static partial class Rules
    {
        sealed class Stun
        {
            public SceneData Scene;
            public AnimalEntity Animal;
            public Body Appearance;
            public Guid Generation=Guid.NewGuid(), Claim, Token;
            public NetPeer Holder;
            public long Until;
            public Message Show => new Message {Op="stunned",Scene=Scene.m_SceneName,Id=Appearance.Id,
                Body=Appearance,Token=Generation,Version=1};
        }
        // While suspended the normal scene save contains one healthy fleeing animal.
        // On restart there is no hand claim to recover or local award to redeliver.
        static readonly ConditionalWeakTable<AnimalEntity,Stun> Suspended=new();
        public static bool SuspendedRabbit(AnimalEntity a) => Suspended.TryGetValue(a,out _);

        static void EndStun(Server s,Session session,Stun stun)
        {
            session.Rabbits.Remove(stun.Appearance.Id);
            Suspended.Remove(stun.Animal);
            Broadcast(s,session,stun.Scene,new Message{Op="escaped",Scene=stun.Scene.m_SceneName,
                Id=stun.Appearance.Id,Token=stun.Generation});
        }
        static void SweepRabbits(Server s,Session session)
        {
            foreach(var stun in session.Rabbits.Values.ToArray())
                if(session.Net.Now>=stun.Until || !Current(s,stun.Scene) ||
                    !stun.Scene.m_Animals.TryGetValue(stun.Animal.m_GUID,out var a) || a!=stun.Animal ||
                    (stun.Holder!=null && !Allowed(s,stun.Holder,stun.Scene,stun.Appearance)))
                    EndStun(s,session,stun);
        }

        static bool CommitKill(Server s,Stun stun)
        {
            var sc=stun.Scene;
            var animal=stun.Animal;
            if(!sc.m_Animals.Remove(animal.m_GUID)) return false;
            sc.m_AnimalSpawners.TryGetValue(animal.m_SpawnerGUID??"",out var region);
            var next=region?.m_NextRespawnAllowed??0;
            var pending=region?.m_RespawnPending??0;
            bool saved=false;
            try {
                region?.OnAnimalDied(s.m_Timeline?.m_ElapsedInGameHours??0,s.m_Config.m_ExperienceMode);
                saved=Checkpoint(s,sc);
                return saved;
            } catch(Exception e) {
                Logger.Log("Rabbit death checkpoint failed: "+e.Message);
                return false;
            } finally {
                if(!saved) {
                    if(region!=null) { region.m_NextRespawnAllowed=next; region.m_RespawnPending=pending; }
                    sc.m_Animals.Add(animal.m_GUID,animal);
                }
            }
        }

        static bool RabbitRequest(Server s,Session ss,NetPeer peer,Message r)
        {
            if(r.Op is not ("stone" or "claim" or "release" or "kill" or "pickup")) return false;
            var reply=new Message {Op="rabbit-denied",Scene=r.Scene,Id=r.Id,Action=r.Action,Token=r.Token,Version=r.Version};
            var p=s.GetPlayerDataByNetPeer(peer);
            if(r.Take!=null || p?.m_Scene!=r.Scene || !s.m_ScenesData.m_LoadedScenes.TryGetValue(r.Scene,out var sc) ||
                !Current(s,sc)) { ss.Net.Send(peer,reply); return true; }
            bool free=!ss.Jobs.ContainsKey(peer.Id) && !ss.Rabbits.Values.Any(x=>x.Holder==peer);
            if(r.Op=="stone" && r.Token==Guid.Empty && r.Version==1 && sc.m_Animals.TryGetValue(r.Id,out var animal) &&
                animal.m_Active && animal.m_AiState!=2 && animal.m_Owner>=0 && animal.m_Prefab=="WILDLIFE_Rabbit" &&
                !animal.m_Summoned && !SuspendedRabbit(animal) && animal.m_Health>0 && float.IsFinite(animal.m_Health)) {
                var pos=animal.m_Position;
                var rot=Quaternion.Normalize(animal.m_Rotation);
                var appearance=new Body { Id=r.Id,Prefab=animal.m_Prefab,Version=1,Left=Species.Stock(animal.m_Prefab),
                    Pose=new[]{pos.X,pos.Y,pos.Z,rot.X,rot.Y,rot.Z,rot.W} };
                if(appearance.Valid() && Allowed(s,peer,sc,appearance,35f)) {
                    // Rekey before any response. An old controller packet cannot kill, move
                    // or hide the recovering animal, even across a save/load or slot reuse.
                    sc.m_Animals.Remove(r.Id);
                    animal.m_GUID=Guid.NewGuid().ToString();
                    animal.m_Owner=-1;
                    animal.m_Active=animal.m_IsBeingHeld=false;
                    animal.m_RetakeCooldown=0;
                    animal.m_AiStatePrevious=20;
                    animal.m_AiState=4;
                    animal.m_Velocity=Vector3.Zero;
                    sc.m_Animals.Add(animal.m_GUID,animal);
                    var stun=new Stun{Scene=sc,Animal=animal,Appearance=appearance,Until=ss.Net.Now+8000};
                    Suspended.Add(animal,stun);
                    ss.Rabbits.Add(r.Id,stun);
                    foreach(var end in ss.Net.Peers(s)) if(s.GetPlayerDataByNetPeer(end)?.m_Scene==r.Scene) {
                        ss.Net.RemoveLive(end,r.Id);
                        ss.Net.Send(end,stun.Show);
                    }
                    return true;
                }
            } else if(r.Op=="pickup" && free && r.Token==Guid.Empty && Table(sc).TryGetValue(r.Id,out var dead) &&
                dead.Version==r.Version && dead.WholeRabbit && Allowed(s,peer,sc,dead) && !ss.Jobs.Values.Any(j=>j.Body==dead)) {
                Table(sc).Remove(r.Id);
                if(Checkpoint(s,sc)) {
                    reply.Op="carried";
                    ss.Net.Send(peer,reply);
                    Broadcast(s,ss,sc,new Message{Op="remove",Scene=r.Scene,Id=r.Id});
                    return true;
                }
                Table(sc).Add(r.Id,dead);
            } else if(ss.Rabbits.TryGetValue(r.Id,out var stun) && stun.Scene==sc && r.Version==1 &&
                Allowed(s,peer,sc,stun.Appearance)) {
                if(r.Op=="claim" && free && stun.Holder==null && r.Token==stun.Generation) {
                    stun.Holder=peer; stun.Token=Guid.NewGuid(); stun.Claim=r.Action;
                    stun.Until=ss.Net.Now+45000;
                    Broadcast(s,ss,sc,new Message{Op="hidden",Scene=r.Scene,Id=r.Id,Token=stun.Generation});
                    reply.Op="held"; reply.Token=stun.Token;
                    ss.Net.Send(peer,reply);
                    return true;
                }
                if(stun.Holder==peer && r.Token==stun.Token && r.Action==stun.Claim) {
                    if(r.Op=="release") { EndStun(s,ss,stun); return true; }
                    if(r.Op=="kill") {
                        try {
                            if(CommitKill(s,stun)) {
                                reply.Op="carried";
                                ss.Net.Send(peer,reply);
                                return true;
                            }
                        } finally { EndStun(s,ss,stun); }
                    }
                }
            }
            ss.Net.Send(peer,reply);
            return true;
        }
    }
}
