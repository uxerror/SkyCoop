using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using LiteNetLib.Utils;
using Il2Cpp;
using Il2CppTLD.Gear;
using SkyCoop;
using SkyCoopClient;
using UnityEngine;
using Object = UnityEngine.Object;
using Visual = SkyCoopServer.DataStr.GearDataVisual;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        // A placement preview can outlive a frame. Only the exact native gear
        // object in that operation can consume the pre-unequip sample.
        static GearItem previewBurning, stowedBurning, droppingBurning;
        static GearItem stowPaused, dropPaused, placedPreview;
        static readonly Stack<GearItem> stowing=new();
        // Keep a fractional native unit with its actual inventory instance.
        // Unity may rewrap a native object between managed callbacks.
        static readonly Dictionary<int,(GearItem Gear,double Debit)> debits=new();
        static GroundLampScene groundScene = new();
        static int groundLogs;
        static readonly Dictionary<string,int> groundSamples=new();
        static long logMinute=-1;

        static void RefreshLogBudget()
        {
            long minute=Environment.TickCount64/60000;
            if (minute==logMinute) return;
            logMinute=minute;
            groundSamples.Clear();
            groundLogs=0;
        }

        internal static void GroundTrace(string stage,string detail)
        {
            RefreshLogBudget();
            int n=groundSamples.GetValueOrDefault(stage);
            if (n>=12) return;
            groundSamples[stage]=n+1;
            SkyCoop.Logger.Log(ConsoleColor.DarkYellow,$"Фонарь на земле | {stage} {detail}");
        }

        internal static void GroundLog(string message)
        {
            RefreshLogBudget();
            if (groundLogs>=96) return;
            groundLogs++;
            SkyCoop.Logger.Log(ConsoleColor.DarkYellow,"Фонарь на земле | "+message);
        }

        static KeroseneLampItem LampOf(GearItem gear)
        {
            if (!gear || gear.name!=HeldLantern.Gear) return null;
            var lamp=gear.m_KeroseneLampItem;
            return lamp && lamp.gameObject==gear.gameObject ? lamp : gear.GetComponent<KeroseneLampItem>();
        }

        static bool Burning(KeroseneLampItem lamp) =>
            lamp && lamp.IsOn() && !lamp.IsPaused() && !lamp.m_TurningOff && lamp.m_CurrentFuelLiters.m_Units>0;

        internal static void BeginLampPreview(GearItem gear)
        {
            if (gear && previewBurning==gear) return;
            stowPaused=stowedBurning=null;
            var lamp=LampOf(gear);
            previewBurning=Burning(lamp) ? gear : null;
            if (previewBurning) GroundLog("начало размещения №"+gear.GetInstanceID());
            else if (lamp) GroundTrace("preview-unlit",$"id={gear.GetInstanceID()} on={lamp.IsOn()} paused={lamp.IsPaused()} off={lamp.m_TurningOff} fuel={lamp.m_CurrentFuelLiters.m_Units}");
        }

        internal static void BeginLampStow(GearItem gear)
        {
            // StartPlaceMesh names the object being placed. Unequip names the
            // item in hand, which may be empty or unrelated during inspection.
            if (previewBurning && gear!=previewBurning) {
                GroundTrace("other-stow",$"preview={previewBurning.GetInstanceID()} hand={(gear?gear.GetInstanceID():0)}");
                stowing.Push(null);
                return;
            }
            if (!previewBurning) BeginLampPreview(gear);
            stowing.Push(Burning(LampOf(gear)) || (gear && stowedBurning==gear) ? gear : null);
        }

        internal static void EndLampStow()
        {
            if (stowing.Count==0) return;
            var gear=stowing.Pop();
            if (gear && previewBurning==gear) {
                stowedBurning=gear;
                GroundTrace("stow",$"id={gear.GetInstanceID()} placementPause={stowPaused==gear}");
            }
        }

        internal static void LampPaused(KeroseneLampItem lamp)
        {
            if (stowing.Count!=0 && LampOf(stowing.Peek())==lamp) {
                stowPaused=stowing.Peek();
                return;
            }
            LampSwitchedOff(lamp);
        }

        internal static void LampSwitchedOff(KeroseneLampItem lamp)
        {
            if (stowing.Count!=0 && LampOf(stowing.Peek())==lamp) return;
            if (LampOf(previewBurning)==lamp) {
                GroundTrace("preview-off","id="+previewBurning.GetInstanceID());
                EndLampPreview();
            }
            if (LampOf(droppingBurning)==lamp || LampOf(placedPreview)==lamp) {
                GroundTrace("capture-off","lamp="+lamp.GetInstanceID());
                EndGroundDrop();
            }
        }

        internal static void EndLampPreview() { previewBurning=stowedBurning=stowPaused=null; }

        static bool CanBurn(GearItem gear,KeroseneLampItem lamp) =>
            lamp && (!lamp.IsPaused() || gear==stowPaused || gear==dropPaused) &&
            !lamp.m_TurningOff && lamp.m_CurrentFuelLiters.m_Units>0;

        static bool DropLit(GearItem gear,KeroseneLampItem lamp) => CanBurn(gear,lamp) &&
            (lamp.IsOn() || gear==droppingBurning || gear==stowedBurning ||
                (gear==previewBurning && stowing.Count!=0 && stowing.Peek()==gear));

        public static void CaptureGroundPlacement(GearItem gear)
        {
            // Only the saved object resolved by the stock placement prefix
            // can use the native serialized switch to corroborate a preview.
            placedPreview=gear && gear==previewBurning ? gear : null;
            CaptureGroundDrop(gear);
        }

        public static void CaptureGroundDrop(GearItem gear)
        {
            if (!ModMain.IsMultiplayer()) return;
            var lamp=LampOf(gear);
            droppingBurning=DropLit(gear,lamp) ? gear : null;
            dropPaused=gear && (gear==stowPaused || gear==dropPaused) ? gear : null;
            if (lamp) GroundTrace("capture",$"id={gear.GetInstanceID()} preview={gear==previewBurning} stowed={gear==stowedBurning} on={lamp.IsOn()} paused={lamp.IsPaused()} off={lamp.m_TurningOff} lit={gear==droppingBurning}");
            else if (previewBurning) GroundTrace("capture-miss",$"preview={previewBurning.GetInstanceID()} item={(gear?gear.name:"missing")}");
            if (previewBurning==gear) EndLampPreview();
        }

        public static void EndGroundDrop() { placedPreview=droppingBurning=dropPaused=null; }

        public static void PrepareGroundDrop(GearItem gear,GearItemSaveDataProxy proxy,ref int style,ref float finish,
                                            string pot,string fire,string recipe)
        {
            var lamp=LampOf(gear);
            if (!lamp) {
                if (gear && gear.name==HeldLantern.Gear) GroundTrace("prepare","missing lamp component");
                return;
            }
            bool lit=DropLit(gear,lamp);
            bool corroborate=gear==placedPreview && CanBurn(gear,lamp);
            int id=gear.GetInstanceID();
            EndGroundDrop();
            if (gear==previewBurning) EndLampPreview();
            try {
                if (style!=0 || proxy==null || !string.IsNullOrEmpty(pot) || !string.IsNullOrEmpty(fire) || !string.IsNullOrEmpty(recipe)) {
                    GroundTrace("context",$"id={id} style={style} proxy={proxy!=null} cooking={!string.IsNullOrEmpty(pot+fire+recipe)}"); return;
                }
                string original=proxy.m_KeroseneLampItemSerialized;
                if (string.IsNullOrEmpty(original)) {
                    original=lamp.Serialize();
                    if (!string.IsNullOrEmpty(original)) proxy.m_KeroseneLampItemSerialized=original;
                }
                if (string.IsNullOrEmpty(original)) { GroundTrace("empty-save","id="+id); return; }
                var saved=Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(original);
                if (saved==null) { GroundTrace("native-read","id="+id); return; }
                long units=saved.m_CurrentFuelLitersProxy.m_Units;
                if (!GroundLampFuel.TryReadLamp(original,out var inner,out var encoded)) {
                    var volume=inner?[GroundLampFuel.Volume];
                    GroundTrace("fuel-json",$"id={id} savedUnits={units} shape={volume?.GetType().Name??"missing"} chars={original.Length}"); return;
                }
                // Keep the native payload, including an off-flag written by
                // unequip. The host-issued pickup tag carries the ground state.
                if (!lit && !(corroborate && saved.m_OnProxy)) {
                    GroundTrace("unlit",$"id={id} savedOn={saved.m_OnProxy} preview={corroborate} paused={lamp.IsPaused()} off={lamp.m_TurningOff}");
                    if (saved.m_OnProxy) { inner["m_OnProxy"]=false; original=inner.ToJsonString(); }
                    proxy.m_KeroseneLampItemSerialized=original;
                    return;
                }
                long rate=lamp.GetModifiedFuelBurnLitersPerHour().m_Units;
                double debit=debits.TryGetValue(gear.GetInstanceID(),out var carry) && carry.Gear==gear ? carry.Debit : 0;
                if (encoded!=units || units!=lamp.m_CurrentFuelLiters.m_Units ||
                    inner.ContainsKey(GroundLampFuel.Burn) || inner.ContainsKey(GroundLampFuel.Debt) ||
                    !GroundLampFuel.TryDuration(units,rate,debit,out double hours)) {
                    GroundTrace("fuel-check",$"id={id} json={encoded} native={units} live={lamp.m_CurrentFuelLiters.m_Units} rate={rate} debit={debit}"); return;
                }
                inner[GroundLampFuel.Burn]=rate;
                inner[GroundLampFuel.Debt]=debit;
                proxy.m_KeroseneLampItemSerialized=inner.ToJsonString();
                try {
                    if (!GroundLampFuel.TryRead(Utils.SerializeObject(proxy),out _,out var serialized,out var total) ||
                        total!=units || !GroundLampFuel.TryBurn(serialized,total,out long sentRate,out double sentDebit,out _) ||
                        sentRate!=rate || sentDebit!=debit) { GroundTrace("packet-check","id="+id); return; }
                    style=PlacedLantern.Deposit;
                } finally {
                    if (style!=PlacedLantern.Deposit) proxy.m_KeroseneLampItemSerialized=original;
                }
                finish=(float)hours;
                GroundLog($"сдача №{gear.GetInstanceID()} остаток={units} расход/ч={rate}");
            } catch(Exception e) { GroundTrace("prepare-error",$"id={id} {e.GetType().Name} {e.Message}"); }
        }

        // Called on the one authoritative pickup proxy immediately before native
        // GearItem.Deserialize, even if the local inspect queue delayed the item.
        public static long SettleGroundLamp(GearItem gear,GearItemSaveDataProxy proxy,GearsSync.GearPickedElement data)
        {
            if (data?.m_GearName!=HeldLantern.Gear || data.m_Style!=PlacedLantern.Pickup) return -1;
            if (!LampOf(gear) || proxy==null) { GroundTrace("pickup-target",data.m_GUID); return -1; }
            try {
                var inner=JsonNode.Parse(proxy.m_KeroseneLampItemSerialized).AsObject();
                if (!GroundLampFuel.TryUnits(inner,out long remaining)) { GroundTrace("pickup-json",data.m_GUID); return -1; }
                double debit=(double)inner[GroundLampFuel.Debt];
                if (remaining<0 || remaining>GroundLampFuel.MaxUnits || !(debit>=0 && debit<1) || debit>remaining) {
                    GroundTrace("pickup-fuel",$"{data.m_GUID} units={remaining} debit={debit}"); return -1;
                }
                // Ask the new native lamp for a timestamp in its own save
                // clock domain. The picker may have a different local epoch.
                float localHours=PickupHours(gear);
                if (!float.IsFinite(localHours) || localHours<0) { GroundTrace("pickup-clock",data.m_GUID); return -1; }
                inner["m_HoursPlayed"]=localHours;
                inner["m_OnProxy"]=remaining>0;
                inner.Remove(GroundLampFuel.Debt);
                proxy.m_KeroseneLampItemSerialized=inner.ToJsonString();
                foreach(var pair in debits) if (!pair.Value.Gear) debits.Remove(pair.Key);
                if (debit>0) debits[gear.GetInstanceID()]=(gear,debit);
                else debits.Remove(gear.GetInstanceID());
                GroundLog($"подбор {data.m_GUID} остаток={remaining}");
                return remaining;
            } catch(Exception e) { GroundLog("ошибка чтения при подборе "+e.Message); }
            return -1;
        }

        // A newly instantiated native item may apply its own catch-up on
        // Deserialize. Reconcile only the granted instance and only a mismatch.
        public static void ConfirmGroundPickup(GearItem gear,long remaining)
        {
            if (remaining<0) return;
            try {
                var lamp=LampOf(gear);
                if (!lamp) { GroundLog("нет компонента после подбора"); return; }
                var actual=lamp.m_CurrentFuelLiters;
                if (actual.m_Units!=remaining) {
                    GroundLog($"сверка №{gear.GetInstanceID()} игра={actual.m_Units} сервер={remaining}");
                    actual.m_Units=remaining;
                    lamp.m_CurrentFuelLiters=actual;
                }
                if (remaining>0 && !lamp.IsOn()) lamp.TurnOn(true);
                if (remaining==0 && lamp.IsOn()) lamp.TurnOff(false);
                GroundLog($"получено №{gear.GetInstanceID()} остаток={lamp.m_CurrentFuelLiters.m_Units} горит={lamp.IsOn()}");
            } catch(Exception e) { GroundLog("ошибка сверки при подборе "+e.Message); }
        }

        static float PickupHours(GearItem gear)
        {
            try {
                var target=LampOf(gear);
                if (target) {
                    var local=Utils.DeserializeObject<KeroseneLampItemSaveDataProxy>(target.Serialize());
                    if (local!=null && float.IsFinite(local.m_HoursPlayed)) return local.m_HoursPlayed;
                }
            } catch(Exception e) { GroundLog("часы нового фонаря "+e.Message); }
            return GameManager.GetTimeOfDayComponent().GetHoursPlayedNotPaused();
        }

        static partial void EnterGroundScene(string scene) => groundScene.Room=scene;

        public static bool ReadGroundScene(Visual data,NetDataReader reader)
        {
            if (data.m_GearName!=HeldLantern.Gear) return true;
            if (!PlacedLantern.IsWorld(data.m_Style)) {
                GroundTrace("ordinary-visual",$"{data.m_GUID} style={data.m_Style}");
                return true;
            }
            if (!reader.TryGetString(out string room) || !reader.TryGetBool(out bool valid) || !reader.TryGetFloat(out float start) ||
                string.IsNullOrEmpty(room) || groundScene.Room!=room) {
                GroundTrace("visual-scope",$"{data.m_GUID} room={room} current={groundScene.Room}"); return false;
            }
            GroundTrace("visual",$"{data.m_GUID} valid={valid} start={start} finish={data.m_FinishProcessTime}");
            data.m_DroppedTime=start;
            if (!valid) data.m_Style=0;
            else groundScene.Register(data);
            return true;
        }

        public static void GroundFactoryResult(GameObject root,Visual data)
        {
            if (string.IsNullOrEmpty(data.m_GUID)) return;
            if (data.m_GearName!=HeldLantern.Gear || !PlacedLantern.IsWorld(data.m_Style)) groundScene.Forget(data.m_GUID);
            else if (!root) groundScene.Defer(data);
        }

        public static void ApplyGroundLamp(GameObject root,Visual data)
        {
            if (!root || string.IsNullOrEmpty(data.m_GUID)) return;
            if (data.m_GearName!=HeldLantern.Gear) { groundScene.Forget(data.m_GUID); return; }
            try { groundScene.Apply(root,data); }
            catch(Exception e) { GroundLog("ошибка освещения "+data.m_GUID+" "+e.Message); }
        }
        public static void GroundClock(float hours) => groundScene.Clock(hours);
        public static void RemoveGroundLamp(string guid) => groundScene.Remove(guid);
        static partial void ResetGroundLamps()
        {
            EndGroundDrop();
            EndLampPreview();
            stowing.Clear();
            groundScene.Clear();
        }
    }

    sealed class GroundLampScene
    {
        sealed class Entry { public GameObject Root; public Light Bulb; public float Start,Finish; }
        readonly Dictionary<string,Entry> lights=new();
        readonly List<Visual> pending=new();
        readonly HashSet<string> removed=new();
        ConditionalWeakTable<Visual,object> received=new();
        public string Room;
        float hours=float.NaN;
        float latest=float.NaN;
        float retryAt;

        public void Register(Visual data) => received.GetOrCreateValue(data);
        bool Current(Visual data) => received.TryGetValue(data,out _) && !removed.Contains(data.m_GUID);

        public void Defer(Visual data)
        {
            if (!Current(data)) { Harvest.GroundTrace("factory-stale",data.m_GUID); return; }
            int old=pending.FindIndex(v=>v.m_GUID==data.m_GUID);
            if (old>=0) pending[old]=data;
            else { pending.Add(data); Harvest.GroundLog("ожидание модели "+data.m_GUID); }
        }

        public void Apply(GameObject root,Visual data)
        {
            var fx=root.transform.Find("FX");
            if (fx && fx.gameObject.activeSelf) fx.gameObject.SetActive(false);
            if (!PlacedLantern.IsWorld(data.m_Style)) { Forget(data.m_GUID); return; }
            if (!Current(data)) { Harvest.GroundTrace("model-stale",data.m_GUID); return; }
            pending.RemoveAll(v=>v.m_GUID==data.m_GUID);
            lights.TryGetValue(data.m_GUID,out var entry);
            if (entry!=null && entry.Root!=root) { Forget(data.m_GUID); entry=null; }
            if (!GroundLampFuel.ClockValid(data.m_DroppedTime) || !(data.m_FinishProcessTime>data.m_DroppedTime &&
                data.m_FinishProcessTime<=GroundLampFuel.Finish(data.m_DroppedTime,GroundLampFuel.MaxHours))) {
                Harvest.GroundTrace("model-interval",$"{data.m_GUID} start={data.m_DroppedTime} finish={data.m_FinishProcessTime}");
                Forget(data.m_GUID); return;
            }
            if (entry==null) {
                var bulb=new GameObject("SkyCoop Ground Lamp");
                try {
                    bulb.transform.SetParent(root.transform,false);
                    var anchor=fx ? fx.Find("LightIndoor") : null;
                    bulb.transform.localPosition=anchor ? root.transform.InverseTransformPoint(anchor.position) :
                        new Vector3(.00182f,.17029f,-.00496f);
                    var light=bulb.AddComponent<Light>();
                    light.enabled=false;
                    light.type=LightType.Point;
                    light.color=new Color(1f,.67451f,.36863f);
                    light.range=25f;
                    light.intensity=2.4f;
                    light.renderMode=LightRenderMode.ForcePixel;
                    light.cullingMask=-1;
                    entry=new Entry{Root=root,Bulb=light};
                    lights.Add(data.m_GUID,entry);
                } catch { Object.Destroy(bulb); throw; }
                Harvest.GroundLog($"модель {data.m_GUID} до {data.m_FinishProcessTime} ч часы={hours} active={root.activeInHierarchy}");
            }
            entry.Start=data.m_DroppedTime;
            entry.Finish=data.m_FinishProcessTime;
            Refresh(data.m_GUID,entry);
        }

        void Refresh(string guid,Entry e)
        {
            bool lit=hours>=e.Start && hours<e.Finish;
            if (e.Bulb.enabled==lit) return;
            e.Bulb.enabled=lit;
            Harvest.GroundLog($"свет {guid} горит={lit} час={hours}");
        }

        public void Clock(float current)
        {
            hours=GroundLampFuel.ClockValid(current) && !(current<latest) ? current : float.NaN;
            if (float.IsFinite(hours)) latest=hours;
            foreach(var pair in lights) {
                if (!pair.Value.Root || !pair.Value.Bulb) Forget(pair.Key);
                else Refresh(pair.Key,pair.Value);
            }
            if (pending.Count==0 || Time.realtimeSinceStartup<retryAt || Minimalizer.s_LoadingFlag) return;
            retryAt=Time.realtimeSinceStartup+2;
            // A successful stock replay removes its entry. Rotate failures so
            // an unavailable asset cannot starve the next GUID.
            int count=Math.Min(pending.Count,4);
            for(int i=0;i<count && pending.Count!=0;i++) {
                var data=pending[0];
                pending.RemoveAt(0);
                try { GearsSync.HandleGearDropped(data); }
                catch(Exception e) { Defer(data); Harvest.GroundLog(e.Message); }
            }
        }

        public void Remove(string guid)
        {
            if (string.IsNullOrEmpty(guid)) return;
            removed.Add(guid);
            Forget(guid);
        }
        public void Forget(string guid)
        {
            if (guid==null) return;
            if (pending.Count!=0) pending.RemoveAll(v=>v.m_GUID==guid);
            if (!lights.Remove(guid,out var e)) return;
            if (e.Bulb) { e.Bulb.enabled=false; Object.Destroy(e.Bulb.gameObject); }
            Harvest.GroundLog("удаление "+guid);
        }
        public void Clear()
        {
            foreach(var guid in lights.Keys) Forget(guid);
            pending.Clear();
            removed.Clear();
            received=new();
            Room=null;
            retryAt=0;
            hours=latest=float.NaN;
        }
    }
}
