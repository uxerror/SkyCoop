using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2Cpp;
using SkyCoop;
using UnityEngine;
using Object = UnityEngine.Object;
using Player = SkyCoop.Comps.NetworkPlayer;

namespace Carcass.ClientSide
{
    public static partial class Harvest
    {
        static readonly HeldLantern heldLamp = new();
        sealed class AvatarLamp
        {
            public LanternView View;
            public bool Present, Held, PosePending;
            const int QuickAttempts = 6;
            const float CooldownSeconds = 180f;
            int attempts;
            float nextAttempt;

            public bool BeginAttempt()
            {
                float now = Time.realtimeSinceStartup;
                if (now < nextAttempt) return false;
                if (attempts < QuickAttempts) attempts++;
                nextAttempt = now + (attempts < QuickAttempts ? 1f : CooldownSeconds);
                return true;
            }

            public void ResetRetry()
            {
                attempts = 0;
                nextAttempt = 0;
            }
        }
        static readonly ConditionalWeakTable<Player, AvatarLamp> lamps = new();
        static int lampWarnings = 4;

        public static bool HeldGearChanged(string previous, string current, GearItem item)
        {
            if (current != HeldLantern.Gear) return heldLamp.Changed(previous, current, false, 0);
            var lamp = item ? item.m_KeroseneLampItem : null;
            var condition = GameManager.GetConditionComponent();
            bool burning = lamp && condition && !condition.IsConsideredDead() && !item.IsUnequipInProgress() &&
                !SkyCoopClient.Minimalizer.s_LoadingFlag && lamp.IsOn() && !lamp.IsPaused() && !lamp.m_TurningOff &&
                (Il2CppTLD.Gear.KeroseneLampItem.m_InfiniteLampOn || lamp.GetPercentFuelRemaining() > 0);
            return heldLamp.Changed(previous, current, burning, Time.realtimeSinceStartup);
        }

        public static void PublishHeldGear(string name, int variant) =>
            ClientSend.SendHoldingGear(name, name == HeldLantern.Gear ? heldLamp.Variant : variant);

        internal static void LampWarning(string reason)
        {
            if (lampWarnings > 0) {
                lampWarnings--;
                SkyCoop.Logger.Log(ConsoleColor.Yellow, "Фонарь другого игрока: " + reason);
            }
        }

        public static void AddLantern(Player player, string name, Player.GearHandPose pose, bool bogus)
        {
            var state = lamps.GetOrCreateValue(player);
            if (state.View != null || !state.BeginAttempt()) return;
            GameObject root = null;
            try {
                var hand = player.m_Animator ? Player.GetBone(player.m_Animator, HumanBodyBones.RightHand) : null;
                var prefab = AssetManager.GetAssetFromGame<GameObject>(name);
                if (!hand || !prefab) { LampWarning("нет модели или кости кисти"); return; }
                root = new GameObject(name);
                root.SetActive(false);
                var view = new LanternView(root, prefab, player, hand);
                Player.AddVisualGear(name, root, pose, player);
                state.View = view;
            } catch (Exception e) {
                if (root) Object.Destroy(root);
                LampWarning(e.Message);
                return;
            }
            // A snapshot can precede registration. A failed stock hand pose
            // gets its own retry budget and keeps the registered visual.
            state.ResetRetry();
            RestoreLanternPose(player, state);
        }

        static void RestoreLanternPose(Player player, AvatarLamp state)
        {
            if (!state.BeginAttempt()) return;
            try {
                var data = player.m_VisualData;
                if (data.m_GearInHands == HeldLantern.Gear)
                    player.SetGear(HeldLantern.Gear, data.m_GearVariant);
            } catch (Exception e) {
                state.PosePending = true;
                LampWarning(e.Message);
            }
        }

        public static void PoseLantern(Player player)
        {
            if (player.m_VisualData.m_GearInHands != HeldLantern.Gear || !lamps.TryGetValue(player, out var state)) return;
            state.Held = true;
            var client = ModMain.Client;
            int self = client != null && client.m_IsReady ? client.GetMyId() : -1;
            bool remote = state.Present && self >= 0 && player.m_PlayerID >= 0 && player.m_PlayerID != self && !SkyCoopClient.Minimalizer.s_LoadingFlag;
            if (remote && state.View == null)
                AddLantern(player, HeldLantern.Gear, Player.GearHandPose.Lantern, true);
            else if (remote && state.PosePending)
                RestoreLanternPose(player, state);
            state.View?.Pose(remote && !state.PosePending, player.m_VisualData.m_GearVariant == HeldLantern.Lit);
        }

        public static void RefreshLantern(Player player)
        {
            if (!lamps.TryGetValue(player, out var state)) return;
            // This hook runs at successful SetGear return, including a new
            // snapshot or our own restoration reentering through stock code.
            state.PosePending = false;
            if (player.m_VisualData.m_GearInHands == HeldLantern.Gear) PoseLantern(player);
            else {
                if (state.Held) state.ResetRetry();
                state.Held = false;
                state.View?.Pose(false, false);
            }
        }

        public static void LanternVisibility(Player player, bool present)
        {
            var state = lamps.GetOrCreateValue(player);
            state.Present = present;
            if (present) {
                PoseLantern(player);
                return;
            }
            // Departure ends this occupancy. A later ordered gear snapshot
            // belongs to the next appearance, even if it precedes the show.
            state.ResetRetry();
            state.Held = state.PosePending = false;
            state.View?.Pose(false, false);
            if (player.m_VisualData.m_GearInHands == HeldLantern.Gear) {
                try { player.SetGear("", 0); }
                catch (Exception e) {
                    player.m_VisualData.m_GearInHands = "";
                    player.m_VisualData.m_GearVariant = 0;
                    LampWarning(e.Message);
                }
            }
        }

        static partial void ResetLanterns()
        {
            heldLamp.Reset();
            foreach (var entry in lamps) {
                try { if (entry.Key) LanternVisibility(entry.Key, false); }
                catch (Exception e) { LampWarning(e.Message); }
            }
        }
    }

    internal sealed class LanternView
    {
        readonly GameObject root;
        readonly Transform modelTransform;
        readonly Transform hand, avatar, knuckle, fingertip, index, ring;
        readonly Light light;
        readonly List<MeshRenderer> litGlass = new(), coldGlass = new();
        readonly Vector3 grip;
        readonly bool barAlongZ;
        bool burning;
        static Mesh carryingBail;

        // Copy only the visible model and authored glass pair. The stock
        // CreateBogusGear instantiates live gear and strips only root components.
        // Mirroring each local TRS preserves nested rotated, scaled mesh bounds.
        internal LanternView(GameObject root, GameObject prefab, Player player, Transform hand)
        {
            this.root = root;
            modelTransform = root.transform;
            this.hand = hand;
            avatar = player.transform;
            Transform Bone(HumanBodyBones bone, string path) {
                var t = player.m_Animator.GetBoneTransform(bone);
                return t ? t : hand.Find(path);
            }
            knuckle = Bone(HumanBodyBones.RightMiddleProximal, "middle_r_1");
            fingertip = Bone(HumanBodyBones.RightMiddleDistal, "middle_r_1/middle_r_2/middle_r_3");
            index = Bone(HumanBodyBones.RightIndexProximal, "index_r_1");
            ring = Bone(HumanBodyBones.RightRingProximal, "ring_r_1");

            var component = prefab.GetComponentInChildren<KeroseneLampIntensity>(true);
            var hot = component && component.m_LitGlass != prefab ? component.m_LitGlass : null;
            var cold = component && component.m_Glass != prefab ? component.m_Glass : null;
            var radial = component ? component.m_RadialGradient : null;
            var flame = component ? component.m_FlameParticles : null;
            var transforms = new Dictionary<int,Transform>();
            Transform Mirror(Transform source) {
                int id = source.GetInstanceID();
                if (transforms.TryGetValue(id, out var found)) return found;
                var parent = source == prefab.transform ? root.transform : Mirror(source.parent);
                var t = new GameObject(source.name).transform;
                t.SetParent(parent, false);
                t.localPosition = source == prefab.transform ? Vector3.zero : source.localPosition;
                t.localRotation = source.localRotation;
                t.localScale = source.localScale;
                transforms.Add(id, t);
                return t;
            }
            var skip = new HashSet<int>();
            foreach (var group in prefab.GetComponentsInChildren<LODGroup>(true)) {
                var levels = group.GetLODs();
                for (int i = 1; i < levels.Length; ++i)
                    foreach (var r in levels[i].renderers) if (r) skip.Add(r.GetInstanceID());
                if (levels.Length > 0)
                    foreach (var r in levels[0].renderers) if (r) skip.Remove(r.GetInstanceID());
            }
            Bounds model = default, glass = default;
            bool hasModel = false, hasGlass = false;
            var filters = new List<MeshFilter>();
            var handles = new List<MeshFilter>();
            MeshFilter staticBody = null;
            foreach (var src in prefab.GetComponentsInChildren<MeshRenderer>(true)) {
                if (skip.Contains(src.GetInstanceID()) || Within(src.transform, radial) || Within(src.transform, flame)) continue;
                bool isHot = Within(src.transform, hot), isCold = Within(src.transform, cold);
                if (!isHot && !isCold && (!src.enabled || !ActivePath(src.transform, prefab.transform))) continue;
                var f = src.GetComponent<MeshFilter>();
                if (!f || !f.sharedMesh || f.sharedMesh.vertexCount == 0) continue;
                var part = Mirror(src.transform).gameObject;
                var filter = part.AddComponent<MeshFilter>();
                filter.sharedMesh = f.sharedMesh;
                var copy = part.AddComponent<MeshRenderer>();
                copy.sharedMaterials = src.sharedMaterials;
                copy.enabled = !isHot;
                if (isHot) litGlass.Add(copy);
                else if (isCold) coldGlass.Add(copy);
                // root is still at the world origin with identity rotation/scale.
                var bounds = ModelBounds(part.transform, f.sharedMesh.bounds);
                if (hasModel) model.Encapsulate(bounds); else model = bounds;
                hasModel = true;
                if (isCold || isHot || f.sharedMesh.name == "KeroseneLampBGlassMesh") {
                    if (hasGlass) glass.Encapsulate(bounds); else glass = bounds;
                    hasGlass = true;
                }
                filters.Add(filter);
                if (IsHandle(src.transform, prefab.transform, f.sharedMesh)) handles.Add(filter);
                if (f.sharedMesh.name == "KeroseneLampBStaticMesh") staticBody = filter;
            }
            if (!hasModel) throw new InvalidOperationException("нет геометрии модели");
            if (staticBody && handles.Count == 0) {
                // This specific world mesh ends at a knob. Keep the bail in the
                // copied shell's coordinates so both inherit its 1.25 scale.
                var bail = new GameObject("Carrying bail");
                bail.transform.SetParent(staticBody.transform, false);
                if (!carryingBail) carryingBail = CreateCarryingBail();
                bail.AddComponent<MeshFilter>().sharedMesh = carryingBail;
                bail.AddComponent<MeshRenderer>().sharedMaterial = staticBody.GetComponent<MeshRenderer>().sharedMaterial;
                grip = bail.transform.TransformPoint(new Vector3(0, BailHeight, 0));
                barAlongZ = true;
            } else {
                var top = HandleBounds(handles.Count == 0 ? filters : handles, model);
                grip = new Vector3(top.center.x, top.max.y, top.center.z);
                barAlongZ = top.size.z > top.size.x;
            }

            var bulb = new GameObject("Lamp light");
            bulb.transform.SetParent(root.transform, false);
            var lamp = prefab.GetComponent<GearItem>()?.m_KeroseneLampItem;
            var core = lamp ? lamp.m_LightIndoorCore : null;
            bulb.transform.localPosition = hasGlass ? glass.center :
                core && Within(core.transform, prefab) ? Mirror(core.transform).position : model.center;
            light = bulb.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.73f, 0.43f);
            light.range = 9f;
            light.intensity = 1.65f;
            light.renderMode = LightRenderMode.ForcePixel;
            light.cullingMask = -1;
            light.enabled = false;
            root.transform.SetParent(hand, true);
            root.transform.localPosition = Vector3.zero;
        }

        const float BailHeight = .40145f;

        static Mesh CreateCarryingBail()
        {
            // Original bent metal strip in the YZ plane. Its feet intersect
            // the cap and the straight grip spans the measured FPS crest.
            Vector3[] path = {
                new(0,.258f,-.055f), new(0,.335f,-.068f), new(0,.365f,-.055f), new(0,BailHeight,-.024f),
                new(0,BailHeight,.024f), new(0,.365f,.055f), new(0,.335f,.068f), new(0,.258f,.055f)
            };
            var vertices = new Vector3[path.Length * 4];
            var indices = new List<int>();
            var halfWidth = new Vector3(.002f,0,0);
            for (int i = 0; i < path.Length; ++i) {
                var tangent = (path[Math.Min(i+1,path.Length-1)] - path[Math.Max(i-1,0)]).normalized;
                var edge = new Vector3(0,-tangent.z,tangent.y) * .002f;
                int start = 4*i;
                vertices[start]   = path[i] - halfWidth - edge;
                vertices[start+1] = path[i] + halfWidth - edge;
                vertices[start+2] = path[i] + halfWidth + edge;
                vertices[start+3] = path[i] - halfWidth + edge;
                if (i == 0) continue;
                for (int side = 0; side < 4; ++side) {
                    int a = start-4+side, b = start-4+(side+1)%4;
                    indices.AddRange(new[]{a,a+4,b+4, a,b+4,b});
                }
            }
            int end = vertices.Length-4;
            indices.AddRange(new[]{0,1,2, 0,2,3, end,end+2,end+1, end,end+3,end+2});
            var mesh = new Mesh { name = "Carrying bail", vertices = vertices, triangles = indices.ToArray() };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        static bool IsHandle(Transform part, Transform root, Mesh mesh)
        {
            static bool Named(string name) => name != null &&
                (name.Contains("handle", StringComparison.OrdinalIgnoreCase) || name.Contains("bail", StringComparison.OrdinalIgnoreCase));
            if (Named(mesh.name)) return true;
            while (part != root) {
                if (Named(part.name)) return true;
                part = part.parent;
            }
            return false;
        }

        static bool Within(Transform part, GameObject group) => group && part.IsChildOf(group.transform);
        static bool ActivePath(Transform part, Transform root)
        {
            while (part != root) {
                if (!part.gameObject.activeSelf) return false;
                part = part.parent;
            }
            return true;
        }

        // All eight mesh-local corners are transformed before union. Renderer.bounds
        // on a rotated hand would instead measure a changing world-axis box.
        internal static Bounds ModelBounds(Transform part, Bounds local)
        {
            var low = local.min;
            var high = local.max;
            var result = new Bounds(part.TransformPoint(low), Vector3.zero);
            for (int i = 1; i < 8; ++i)
                result.Encapsulate(part.TransformPoint(new Vector3((i & 1) == 0 ? low.x : high.x,
                    (i & 2) == 0 ? low.y : high.y, (i & 4) == 0 ? low.z : high.z)));
            return result;
        }

        static Bounds HandleBounds(List<MeshFilter> filters, Bounds model)
        {
            // Use the crest of the bail, even on a single off-centre mesh. If
            // its CPU vertices are stripped, use the uppermost mesh's bounds.
            float crest = float.NegativeInfinity;
            var vertices = new List<Vector3>();
            var unreadable = new List<Bounds>();
            foreach (var f in filters) {
                var mesh = f.sharedMesh;
                if (!mesh.isReadable) {
                    var bounds = ModelBounds(f.transform, mesh.bounds);
                    unreadable.Add(bounds);
                    crest = Mathf.Max(crest, bounds.max.y);
                    continue;
                }
                var matrix = f.transform.localToWorldMatrix;
                foreach (var vertex in mesh.vertices) {
                    var p = matrix.MultiplyPoint3x4(vertex);
                    vertices.Add(p);
                    crest = Mathf.Max(crest, p.y);
                }
            }
            float threshold = crest - model.size.y * 0.04f;
            Bounds top = default;
            bool any = false;
            void Include(Vector3 p) {
                if (any) top.Encapsulate(p); else top = new Bounds(p, Vector3.zero);
                any = true;
            }
            foreach (var p in vertices) if (p.y >= threshold) Include(p);
            foreach (var b in unreadable) {
                if (b.max.y < threshold) continue;
                Include(new Vector3(b.min.x, b.max.y, b.min.z));
                Include(b.max);
            }
            return any ? top : model;
        }

        internal void Pose(bool visible, bool lit)
        {
            if (root.activeSelf != visible) root.SetActive(visible);
            if (!visible) lit = false;
            if (burning != lit) {
                burning = lit;
                light.enabled = lit;
                foreach (var r in litGlass) r.enabled = lit;
                if (litGlass.Count != 0) foreach (var r in coldGlass) r.enabled = !lit;
            }
            if (!visible) return;
            var target = knuckle && fingertip ? (knuckle.position + fingertip.position) * 0.5f :
                knuckle ? knuckle.position : index ? index.position : hand.position;
            var across = index && ring ? Vector3.ProjectOnPlane(index.position - ring.position, Vector3.up) : Vector3.zero;
            var forward = across.sqrMagnitude < 0.000001f ? avatar.forward :
                barAlongZ ? across : Vector3.Cross(across, Vector3.up);
            Place(modelTransform, hand, grip, target, forward);
        }

        internal static void Place(Transform model, Transform hand, Vector3 grip, Vector3 target, Vector3 forward)
        {
            var up = hand.InverseTransformVector(Vector3.up).normalized;
            forward = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (forward.sqrMagnitude < 0.000001f) forward = Vector3.forward;
            var heading = Vector3.ProjectOnPlane(hand.InverseTransformVector(forward), up);
            var rotation = Quaternion.LookRotation(heading, up);
            model.localRotation = rotation;
            model.localPosition = hand.InverseTransformPoint(target) - rotation * Vector3.Scale(model.localScale, grip);
        }
    }
}
