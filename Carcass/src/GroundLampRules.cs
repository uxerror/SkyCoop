using System;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using LiteNetLib;
using LiteNetLib.Utils;
using SkyCoopServer;
using static SkyCoopServer.DataStr;

namespace Carcass.ServerSide
{
    public static partial class Rules
    {
        static int groundLogs;
        static long groundMinute;
        static void GroundLog(string msg) {
            long minute=Environment.TickCount64/60000;
            if (minute!=groundMinute) { groundMinute=minute; groundLogs=0; }
            if (groundLogs>=64) return;
            groundLogs++;
            Logger.Log("Фонарь на земле | "+msg);
        }

        // Only a new deposit can introduce a duration. The stock handler picks
        // the scene from the peer and allocates the item GUID itself.
        public static bool GroundDeposit(NetPeer peer,Server server,string name,ref int style,ref float finish,
                                        string json,string pot,bool slot,bool recipe)
        {
            if (name!=HeldLantern.Gear) return true;
            if (!PlacedLantern.Reserved(style)) {
                GroundLog($"приём обычный игрок={peer.Id} style={style}");
                return true;
            }
            if (style!=PlacedLantern.Deposit || !CurrentGearSender(peer,server) ||
                !server.m_Rules.m_CanDropItems || !string.IsNullOrEmpty(pot) || slot || recipe) {
                GroundLog($"отказ контекст style={style}"); return false;
            }
            var player=server.GetPlayerDataByNetPeer(peer);
            if (player?.m_GamePlayState!=PlayerData.GamePlayState.Alive || string.IsNullOrEmpty(player.m_Scene)) {
                GroundLog("отказ игрок/сцена"); return false;
            }
            float now=server.m_Timeline?.m_ElapsedInGameHours ?? float.NaN;
            if (!GroundLampFuel.TryRead(json,out _,out var lamp,out long units) ||
                !GroundLampFuel.TryBurn(lamp,units,out _,out _,out double duration) || finish!=(float)duration) {
                GroundLog($"отказ данные/срок игрок={peer.Id}"); return false;
            }
            if (!GroundLampFuel.ClockValid(now)) {
                GroundLog("возврат часы сервера");
                ServerSend.SendPickUpGear(peer,name,json,true);
                return false;
            }
            style=PlacedLantern.World;
            finish=GroundLampFuel.Finish(now,duration);
            GroundLog($"размещение игрок={peer.Id} сцена={player.m_Scene} час={now} до={finish}");
            return true;
        }

        public static bool TaggedLamp(GearDataContainer row) =>
            row?.m_Visual.m_GearName==HeldLantern.Gear && PlacedLantern.Reserved(row.m_Visual.m_Style);

        static bool ReadInterval(GearDataContainer row,out JsonObject gear,out JsonObject lamp,
                                 out long units,out double debit,out double hours,out long rate)
        {
            gear=null;lamp=null;units=0;debit=0;hours=0;rate=0;
            var v=row.m_Visual;
            if (!PlacedLantern.IsWorld(v.m_Style) || !row.m_Data.m_DroppedByPlayer || v.m_HasCookingSlot ||
                v.m_HasCookingRecipe || !string.IsNullOrEmpty(v.m_ProductGUID) || !string.IsNullOrEmpty(v.m_CookpotGUID) ||
                !GroundLampFuel.ClockValid(v.m_DroppedTime) || !GroundLampFuel.TryRead(row.m_Data.m_JSON,out gear,out lamp,out units))
                return false;
            float start=v.m_DroppedTime, end=v.m_FinishProcessTime;
            if (v.m_Style==PlacedLantern.LegacyWorld) {
                hours=(double)end-start;
                return hours>0 && hours<=GroundLampFuel.MaxHours;
            }
            return GroundLampFuel.TryBurn(lamp,units,out rate,out debit,out hours) && end==GroundLampFuel.Finish(start,hours);
        }

        // The IL switch gives ordinary, successfully granted and refused rows
        // distinct continuations. Only a successful tagged reply reaches removal.
        public static int SendGroundPickup(NetPeer peer,GearDataContainer row,Server server)
        {
            if (!TaggedLamp(row)) return 0;
            var v=row.m_Visual;
            float now=server.m_Timeline?.m_ElapsedInGameHours ?? float.NaN;
            if (!GroundLampFuel.ClockValid(now) || now<v.m_DroppedTime ||
                !ReadInterval(row,out var gear,out var lamp,out long units,out double debit,out double hours,out long rate)) {
                ServerSend.SendPickUpGearFailed(peer);
                return 2;
            }
            double elapsed=(double)now-v.m_DroppedTime;
            double fuel=elapsed>=hours ? 0 : v.m_Style==PlacedLantern.LegacyWorld ?
                units*((hours-elapsed)/hours) : Math.Max(0,(units-debit)-elapsed*rate);
            long whole=(long)Math.Ceiling(fuel);
            GroundLampFuel.SetUnits(lamp,whole);
            // Until the receiving item supplies its native clock, keep the
            // settled grant stowed so native catch-up cannot debit it again.
            lamp["m_OnProxy"]=false;
            lamp.Remove(GroundLampFuel.Burn);
            lamp[GroundLampFuel.Debt]=whole-fuel;
            gear[GroundLampFuel.LampField]=lamp.ToJsonString();
            string settled=gear.ToJsonString();
            if (!GroundLampFuel.FitsPacket(settled)) {
                ServerSend.SendPickUpGearFailed(peer);
                return 2;
            }
            ServerSend.SendPickUpGear(peer,v.m_GearName,settled,false,0,"",0,PlacedLantern.Pickup,row.m_Data.m_GUID);
            GroundLog($"подбор {v.m_GUID} игрок={peer.Id} час={now} остаток={whole}");
            return 1;
        }

        public static void SendScopedVisual(GearDataVisual v,NetPeer peer,string scene,Server server)
        {
            if (v.m_GearName!=HeldLantern.Gear || !PlacedLantern.IsWorld(v.m_Style)) {
                ServerSend.SendGearVisual(v,peer);
                return;
            }
            if (!string.IsNullOrEmpty(v.m_CookpotGUID)) return;
            var row=server.m_ScenesData.GetGear(scene,v.m_GUID);
            float now=server.m_Timeline?.m_ElapsedInGameHours ?? float.NaN;
            bool valid=row!=null && GroundLampFuel.ClockValid(now) && now>=v.m_DroppedTime &&
                ReadInterval(row,out _,out _,out _,out _,out _,out _);
            GroundLog($"отправка модели {v.m_GUID} valid={valid} час={now}");
            var writer=new NetDataWriter();
            writer.Put((int)Packet.Type.ClientSendGear);
            writer.Put(v);
            writer.Put(scene);
            writer.Put(valid);
            writer.Put(v.m_DroppedTime);
            peer.Send(writer,DeliveryMethod.ReliableOrdered);
        }

        // At large world ages the stock one-second increment can round to
        // zero forever. Carry those sub-ULP ticks until the wire clock advances.
        sealed class TickRemainder { public double Hours; }
        static readonly ConditionalWeakTable<Timeline,TickRemainder> tickRemainders=new();
        public static float AdvanceGroundClock(float now,float step,Timeline timeline)
        {
            float next=now+step;
            if (!(step>0) || !GroundLampFuel.ClockValid(now) || next!=now) return next;
            var carry=tickRemainders.GetOrCreateValue(timeline);
            carry.Hours+=step;
            float spacing=MathF.BitIncrement(now)-now;
            if (carry.Hours<spacing) return now;
            carry.Hours-=spacing;
            return MathF.BitIncrement(now);
        }
    }
}
