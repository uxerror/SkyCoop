using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Il2Cpp;
using Il2CppTLD.IntBackedUnit;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        sealed class NativeBinding
        {
            public Body Snapshot;
            public Panel_BodyHarvest Panel;
            public GameObject Root;
            public BodyHarvest Target;
            public int HideSlot;
            public PlayerControlMode Mode;
            public PlayerManager Player;
            public bool Controller, Opening, Exiting, AwaitRelease=true;
            public float RetryExitAt;
            public Panel_BodyHarvest_MenuItem MeatRow;
            public ItemWeight OriginalStep;
        }
        static NativeBinding native;
        // Unity destroys at end of frame. A queued native callback can still hold
        // the old target after the selection has closed or another body has opened.
        static readonly List<BodyHarvest> retiring=new();
        static ItemWeight QuarterKg => ItemWeight.FromKilograms(1f/Species.MeatUnitsPerKg);

        static void OpenNative(Body b)
        {
            if(native!=null) throw new InvalidOperationException("previous panel is closing");
            var panel=InterfaceManager.GetPanel<Panel_BodyHarvest>() ?? InterfaceManager.LoadPanel<Panel_BodyHarvest>();
            if(!panel || panel.IsEnabled()) throw new InvalidOperationException("panel unavailable or occupied");
            var template=BodyView.HarvestTemplate(b);
            if(!template && b.Prefab!="WILDLIFE_Rabbit") throw new InvalidOperationException("no BodyHarvest metadata for "+b.Prefab);
            var stock=Species.Stock(b.Prefab);
            stock[3]=stock[4]=0;
            int hideSlot=b.Left[3]>0 ? 3 : b.Left[1]==0 && b.Left[4]>0 ? 4 : 1;
            if(hideSlot!=1) { stock[1]=0; stock[hideSlot]=1; }
            var loot=BodyView.ResolveLoot(b,stock,out _,out string error);
            if(loot==null && hideSlot!=1 && (b.Left[0]>0 || b.Left[2]>0)) {
                stock[hideSlot]=0; hideSlot=1;
                loot=BodyView.ResolveLoot(b,stock,out _,out _);
                Say(error);
            }
            if(loot==null) throw new InvalidOperationException("missing native row prefabs");

            var n=native=new NativeBinding{Panel=panel,Snapshot=b,Player=owner,HideSlot=hideSlot};
            n.Root=new GameObject("SkyCoop harvest selection "+b.Id);
            n.Root.SetActive(false);
            n.Root.transform.position=BodyView.Position(b);
            var target=n.Target=BodyView.InstantiateHarvest(b,n.Root);
            // Set identity before Awake so the instance never enters the scene-save list.
            n.Root.SetActive(true);
            target.enabled=true;
            target.RefreshInternalReferences();
            target.InitializeResourcesAndConditions();
            // A missing portable rabbit component can be the reason we are here.
            // The authored ground hierarchy supplies panel defaults. Species loot
            // and every available quantity still come from the network rabbit.
            target.m_LocalizedDisplayName=template ? template.m_LocalizedDisplayName : Views[b.Id].Interaction.m_DefaultHoverText;
            if(!template) template=target;
            target.m_MeatLabelOverride=template.m_MeatLabelOverride;
            var hide=loot[hideSlot];
            target.m_HideLabelOverride=template.m_HideLabelOverride;
            target.m_HideWeightKgPerUnit=template.m_HideWeightKgPerUnit;
            if(hideSlot!=1) {
                var part=hide.m_GearItemData;
                target.m_HideLabelOverride=(part ? part.m_LocalizedName : null) ??
                    new LocalizedString{m_LocalizationID=hideSlot==3?"Пух":"Коготь"};
                target.m_HideWeightKgPerUnit=part ? part.m_BaseWeight : hide.WeightKG;
            }
            // Some bird templates label the gut row as down. The network gut slot always pays gut.
            target.m_GutLabelOverride=Species.Group(b.Prefab)=="bird" ? BodyHarvest.s_DefaultGutLabel : template.m_GutLabelOverride;
            target.m_MeatPrefab=loot[0].gameObject;
            target.m_HidePrefab=hide ? hide.gameObject : null;
            target.m_GutPrefab=loot[2].gameObject;
            target.m_GutWeightKgPerUnit=template.m_GutWeightKgPerUnit;
            target.m_MeatAvailableMax=target.m_MeatAvailableMin=target.m_MeatAvailableKG=QuarterKg*b.Left[0];
            target.m_HideAvailableUnits=b.Left[hideSlot];
            target.m_GutAvailableUnits=b.Left[2];
            target.m_HideIsAvailable=b.Left[hideSlot]>0;
            target.m_GutIsAvailable=b.Left[2]>0;
            target.m_HasInitialized=true;
            target.m_Condition=100f;
            target.m_AllowDecay=target.m_AllowFreezing=target.m_CanQuarter=false;
            target.m_HaveBonusItemsBeenHarvested=true;

            bool canEnable=panel.CanEnable(target);
            Trace($"native/check {b.Prefab} source={template.name} target={target.name} active={target.gameObject.activeInHierarchy} enabled={target.enabled} init={target.m_HasInitialized} condition={target.GetCondition()} resources={target.AreResourcesAvailable()} stock={string.Join(",",b.Left)} CanEnable={canEnable}",owner);
            if(!canEnable) throw new InvalidOperationException("native CanEnable refused initialized ground carcass");
            n.Opening=true;
            panel.Enable(true,target,false,ComingFromScreenCategory.NotUI);
            if(panel.m_BodyHarvest!=target || !panel.IsEnabled()) throw new InvalidOperationException("Enable did not bind target");
            n.Mode=n.Player.GetControlMode();
            n.Controller=n.Player.IsCharacterControllerEnabled();
            n.Opening=false;
            var meat=panel.m_MenuItem_Meat;
            var hideRow=panel.m_MenuItem_Hide;
            var gut=panel.m_MenuItem_Gut;
            if(!meat || !hideRow || !gut) throw new InvalidOperationException("missing native harvest rows");
            if(meat.m_AmountType!=Panel_BodyHarvest_MenuItem.AmountType.Weight ||
                hideRow.m_AmountType!=Panel_BodyHarvest_MenuItem.AmountType.Unit ||
                gut.m_AmountType!=Panel_BodyHarvest_MenuItem.AmountType.Unit ||
                meat.HarvestAmountAvailable!=QuarterKg*b.Left[0] || hideRow.HarvestUnitsAvailable!=b.Left[hideSlot] ||
                gut.HarvestUnitsAvailable!=b.Left[2]) throw new InvalidOperationException(
                    $"rows={meat.m_AmountType}/{hideRow.m_AmountType}/{gut.m_AmountType} available={meat.HarvestAmountAvailable/QuarterKg},{hideRow.HarvestUnitsAvailable},{gut.HarvestUnitsAvailable} host={string.Join(",",b.Left)}");
            n.MeatRow=meat;
            n.OriginalStep=meat.m_HarvestWeightIncrements;
            meat.m_HarvestWeightIncrements=QuarterKg;
            Trace("native/bound "+b.Prefab+" v"+b.Version+" left="+string.Join(",",b.Left),owner);
            if(hideSlot==1 && b.Left[1]>0 && b.Left[4]>0) Say("После снятия шкуры откройте тушу снова, чтобы взять коготь.");
        }

        static bool Bound(Panel_BodyHarvest p) => native!=null && p && p==native.Panel &&
            native.Target && (p.m_BodyHarvest==native.Target || (native.Opening && !p.m_BodyHarvest));
        static bool Guarded(Panel_BodyHarvest p) => Bound(p) ||
            (p && (IsProxy(p.m_BodyHarvest) || ManagedAnimal.Hook(p.m_BodyHarvest)));
        static bool OtherOverlay(Panel_BodyHarvest p)
        {
            if(PopupBase.IsPopupActive()) return true;
            var cache=InterfaceManager.GetInstance()?.m_PanelCache;
            if(cache==null) return true;
            foreach(var other in cache.Values)
                if(other && other!=p && other.IsEnabled() && other.IsOverlayPanel()) return true;
            return false;
        }
        static bool NativeControl(PlayerManager pm) => pm && Bound(native.Panel) && native.Panel.IsEnabled() &&
            !GameManager.m_IsPaused && !GameManager.s_IsGameplaySuspended && !SkyCoopClient.CanvasUI.m_ChatIsOpen &&
            !uConsole.m_On && GameManager.GetConditionComponent() && !GameManager.GetConditionComponent().IsConsideredDead() &&
            !pm.IsInspectModeActive() && pm.GetControlMode()==native.Mode && pm.IsCharacterControllerEnabled()==native.Controller &&
            !OtherOverlay(native.Panel);

        static bool NativeStockCurrent()
        {
            var b=native.Snapshot;
            if(!session.Bodies.TryGetValue(b.Id,out var current)) return false;
            // Host broadcasts the reservation (same stock, version + 1) before started.
            return current==b || (work!=null && current.Version==b.Version+1 && b.Left.SequenceEqual(current.Left));
        }
        static void RestoreStep()
        {
            if(native!=null && native.MeatRow && native.MeatRow.m_HarvestWeightIncrements==QuarterKg)
                native.MeatRow.m_HarvestWeightIncrements=native.OriginalStep;
            if(native!=null) native.MeatRow=null;
        }
        static void CloseNative()
        {
            var n=native;
            if(n==null || n.Exiting || Now<n.RetryExitAt) return;
            try {
                bool bound=Bound(n.Panel);
                if(bound || (n.Panel && !n.Panel.IsEnabled())) RestoreStep();
                if(bound && n.Panel.IsEnabled()) {
                    bool replaced=!n.Player || n.Player!=GameManager.GetPlayerManagerComponent();
                    // Keep the guards alive underneath a foreign modal until safe.
                    if(OtherOverlay(n.Panel) || SkyCoopClient.CanvasUI.m_ChatIsOpen || uConsole.m_On ||
                        (!replaced && !n.Opening && (n.Player.IsInspectModeActive() ||
                        (n.Player.GetControlMode()!=n.Mode && n.Player.GetControlMode()!=PlayerControlMode.Normal)))) return;
                    n.Exiting=true;
                    bool retry=n.RetryExitAt!=0;
                    n.RetryExitAt=Now+1;
                    // The normal player exit belongs to the player who opened the panel.
                    if(replaced || retry) n.Panel.Enable(false,n.Target,false,ComingFromScreenCategory.NotUI);
                    else n.Panel.ExitBodyHarvestPanel();
                    if(Bound(n.Panel) && n.Panel.IsEnabled()) return;
                }
                if(n.Root) Object.Destroy(n.Root);
                if(n.Target) retiring.Add(n.Target);
                native=null;
            } catch(Exception e) {
                n.RetryExitAt=Now+1;
                Trace("native/exit-retry "+e.Message,owner);
            } finally { n.Exiting=false; }
        }

        static void ConfirmNative(Panel_BodyHarvest panel)
        {
            if(opened==null || work!=null || native.Opening || native.Exiting || native.AwaitRelease) return;
            if(!Playable() || !NativeControl(owner) || GameManager.GetPlayerManagerComponent()!=owner ||
                !NativeStockCurrent()) { Close("invalid-native-confirm"); return; }
            var player=GameManager.GetPlayerTransform();
            var b=native.Snapshot;
            if(!player || Vector3.Distance(origin,player.position)>MovementTolerance ||
                Vector3.Distance(BodyView.Position(b),player.position)>Reach) { Close("movement"); return; }
            var weight=panel.m_MenuItem_Meat.HarvestAmount;
            int units=(int)(weight/QuarterKg);
            if(units<0 || units>b.Left[0] || weight!=QuarterKg*units) {
                Say("Мясо выбирается точно по 0,25 кг. Измените количество.");
                Trace("native/reject meat-units="+weight/QuarterKg+" available="+b.Left[0],owner);
                return;
            }
            var selection=new[]{units,0,panel.m_MenuItem_Gut.HarvestUnits,0,0};
            selection[native.HideSlot]=panel.m_MenuItem_Hide.HarvestUnits;
            if(!Species.Fits(selection,b.Left)) { Say("Проверьте выбранное количество."); return; }
            var tool=panel.GetSelectedTool();
            if(tool is not null && (!tool || !tool.m_InPlayerInventory || tool.IsWornOut() || !tool.m_BodyHarvestItem)) {
                Say("Выбранный инструмент недоступен."); return;
            }
            if(Species.NeedsBlade(selection) && (!tool || !Tools.Contains(tool.name.Replace("(Clone)","").Trim()))) {
                Say("Выберите исправный нож или топор."); return;
            }
            Trace("native/confirm take="+string.Join(",",selection)+" tool="+(tool?tool.name:"hands"),owner);
            StartWork(b,owner,tool,selection);
        }

        [HarmonyPatch(typeof(Panel_BodyHarvest),nameof(Panel_BodyHarvest.OnHarvest))]
        static class NativeConfirm
        {
            static bool Prefix(Panel_BodyHarvest __instance)
            {
                if(!Guarded(__instance)) return true;
                try {
                    if(Bound(__instance)) {
                        if(Press(KeyCode.Return)) returnFrame=Time.frameCount;
                        ConfirmNative(__instance);
                    }
                } catch(Exception e) { Log(e); Close("native-confirm-error"); }
                return false;
            }
        }

        [HarmonyPatch]
        static class NativeCancel
        {
            static IEnumerable<MethodBase> TargetMethods() => PanelMethods(nameof(Panel_BodyHarvest.OnBack),nameof(Panel_BodyHarvest.OnCancel));
            static bool Prefix(Panel_BodyHarvest __instance)
            {
                if(!Bound(__instance) || native.Exiting) return true;
                if(native.AwaitRelease) return false;
                Close("native-cancel");
                return false;
            }
        }

        [HarmonyPatch(typeof(Panel_BodyHarvest),nameof(Panel_BodyHarvest.Enable),
            new[]{typeof(bool),typeof(BodyHarvest),typeof(bool),typeof(ComingFromScreenCategory)})]
        static class NativeEnable
        {
            static bool Prefix(Panel_BodyHarvest __instance,bool __0,BodyHarvest __1)
            {
                if(!__0) return true;
                if(__1 && session!=null) {
                    try { InventorySample("inventory-panel",__1.m_GearItem); }
                    catch(Exception e) { RabbitLog("inventory-trace-error","inventory",e.Message); }
                }
                if(ManagedAnimal.Hook(__1) || (IsProxy(__1) && !(native?.Opening==true && native.Target==__1 && native.Panel==__instance))) return false;
                if(native!=null && __instance==native.Panel && __1!=native.Target) {
                    native.Opening=false;
                    RestoreStep();
                }
                return true;
            }
        }
        static IEnumerable<MethodBase> PanelMethods(params string[] names)
        {
            return Methods(typeof(Panel_BodyHarvest),names);
        }
        static IEnumerable<MethodBase> Methods(Type type,params string[] names)
        {
            foreach(string name in names) yield return type.GetMethod(name) ?? throw new MissingMethodException(type.FullName,name);
        }

        [HarmonyPatch]
        static class NativeQuarter
        {
            static IEnumerable<MethodBase> TargetMethods() => PanelMethods(nameof(Panel_BodyHarvest.OnQuarter),
                nameof(Panel_BodyHarvest.OnTabQuarterSelected));
            static bool Prefix(Panel_BodyHarvest __instance)
            {
                if(!Guarded(__instance)) return true;
                Say("Четвертование сетевой туши недоступно.");
                return false;
            }
        }

        [HarmonyPatch]
        static class NoNativeEffects
        {
            // Independent entry points (including partial/interrupt and direct transfers).
            // Leave navigation, Refresh, tool selection and ordinary native exit running.
            static IEnumerable<MethodBase> TargetMethods() => PanelMethods(
                nameof(Panel_BodyHarvest.StartHarvest),nameof(Panel_BodyHarvest.StartQuarter),
                nameof(Panel_BodyHarvest.UpdateHarvest),nameof(Panel_BodyHarvest.UpdateQuarter),
                nameof(Panel_BodyHarvest.InterruptHarvest),nameof(Panel_BodyHarvest.InterruptQuarter),
                nameof(Panel_BodyHarvest.HarvestSuccessful),nameof(Panel_BodyHarvest.QuarterSuccessful),
                nameof(Panel_BodyHarvest.OnBodyHarvested),nameof(Panel_BodyHarvest.ApplyWearToTool),
                nameof(Panel_BodyHarvest.TransferMeatFromCarcassToInventory),nameof(Panel_BodyHarvest.TransferGearFromCarcassToInventoryByWeight),
                nameof(Panel_BodyHarvest.TransferGutFromCarcassToInventory),nameof(Panel_BodyHarvest.TransferHideFromCarcassToInventory),
                nameof(Panel_BodyHarvest.SpawnQuarters),nameof(Panel_BodyHarvest.SpawnHideAndGutsAfterQuarter),
                nameof(Panel_BodyHarvest.SpawnOrRefreshCarcassSite),nameof(Panel_BodyHarvest.MaybeGiveBonusItemsOnHarvest),
                nameof(Panel_BodyHarvest.MaybeDestroyDepletedGearItem),nameof(Panel_BodyHarvest.MaybeCollectSpentArrows),
                nameof(Panel_BodyHarvest.AccelerateTimeOfDay),nameof(Panel_BodyHarvest.RestoreTimeOfDay),
                nameof(Panel_BodyHarvest.MaybeHandleGearItemPlacement),nameof(Panel_BodyHarvest.MaybeHandleItemInHands),
                nameof(Panel_BodyHarvest.MaybeRestoreItemInHands),nameof(Panel_BodyHarvest.PlayIntroTimeline),
                nameof(Panel_BodyHarvest.PlayLoopTimeline));
            static bool Prefix(Panel_BodyHarvest __instance) => !Guarded(__instance);
        }

        internal static bool IsProxy(BodyHarvest target) => target && ((native!=null && target==native.Target) || retiring.Contains(target));
        [HarmonyPatch(typeof(Panel_BodyHarvest),nameof(Panel_BodyHarvest.Update))]
        static class DetachedNativePanel
        {
            // SkyCoop's Update stops on mod unregistration. If another modal was
            // on top, finish the deferred exit from the owned panel's next update.
            static void Postfix(Panel_BodyHarvest __instance)
            {
                if(!ready && opened==null && native!=null && __instance==native.Panel) CloseNative();
            }
        }
        [HarmonyPatch(typeof(Panel_BodyHarvest),nameof(Panel_BodyHarvest.CollectArrows))]
        static class NoArrowCollection
        {
            static bool Prefix(BodyHarvest __0) => !IsProxy(__0) && !ManagedAnimal.Hook(__0);
        }
        [HarmonyPatch(typeof(BodyHarvestManager),nameof(BodyHarvestManager.AddBodyHarvest))]
        static class SelectionRegistration
        {
            static bool Prefix(BodyHarvest __0) => !IsProxy(__0);
        }
        [HarmonyPatch(typeof(BodyHarvest),nameof(BodyHarvest.OnHarvestActionSuccess))]
        static class NoBodySuccess
        {
            static bool Prefix(BodyHarvest __instance) => !IsProxy(__instance) && !ManagedAnimal.Hook(__instance);
        }
        [HarmonyPatch]
        static class NoBodySites
        {
            static IEnumerable<MethodBase> TargetMethods() => Methods(typeof(BodyHarvest),
                nameof(BodyHarvest.MaybeSpawnOrRefreshCarcassSite),nameof(BodyHarvest.MaybeRestoreCarcassSite),
                nameof(BodyHarvest.MaybeSpawnCarcassSite),nameof(BodyHarvest.RefreshCarcassSite));
            static bool Prefix(BodyHarvest __instance) => !IsProxy(__instance) && !ManagedAnimal.Hook(__instance);
        }
    }
}
