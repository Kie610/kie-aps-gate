// APS が生成したアニメーションから追従用 constraint を選び、未固定中の GameObject を停止する。
// APS が m_Enabled を切り替える対象だけを選ぶ。実ボーン保持用の constraint を止めると
// 固定解除後の姿勢を壊すため、対象選別は CollectGatedPaths と IsSafeToGate で行う。
using System.Collections.Generic;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

[assembly: ExportsPlugin(typeof(Kie.ApsGate.ApsConstraintGatePlugin))]

namespace Kie.ApsGate
{
    /// <summary>APS の後、Modular Avatar の前に、追従停止用 FX レイヤーを追加する。
    /// 有効なアバターでは APS の固定対象 PhysBone の resetWhenDisabled も解除し、固定時の姿勢を保つ。</summary>
    public class ApsConstraintGatePlugin : Plugin<ApsConstraintGatePlugin>
    {
        public override string QualifiedName => "com.kie.kie-aps-gate";
        public override string DisplayName => "kieApsGate";

        private const string ApsPlugin = "ZeroFactory.AvatarPoseSystem.NDMF";
        private const string FixParam = "APS_FixBody";
        private const string PrefKey = "ApsConstraintGate.Enabled";

        private const string MenuPath = "Tools/kieApsGate/プロジェクト全体で有効化";

        /// プロジェクト全体の既定。**既定はオフ**。
        /// アバターに kieApsGate コンポーネントが付いていればそちらが優先される。
        public static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefKey, false);
            set => EditorPrefs.SetBool(PrefKey, value);
        }

        [MenuItem(MenuPath)]
        private static void Toggle() => Enabled = !Enabled;

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }

        private static readonly HashSet<string> ConstraintTypes = new HashSet<string>
        {
            "VRCParentConstraint", "VRCRotationConstraint",
            "VRCPositionConstraint", "VRCScaleConstraint",
            "ParentConstraint", "RotationConstraint", "PositionConstraint", "ScaleConstraint",
        };

        protected override void Configure()
        {
            InPhase(BuildPhase.Generating)
                .AfterPlugin(ApsPlugin)
                .BeforePlugin("nadena.dev.modular-avatar")
                .Run("Gate APS tracking constraints", Apply);
        }

        private static void Apply(BuildContext ctx)
        {
            var root = ctx.AvatarRootObject;

            // コンポーネントが付いていればそれが優先。無ければプロジェクト全体の既定
            // (既定はオフ)。つまり「入れただけでは何も起きない」。
            var settings = root.GetComponentInChildren<ApsGateSettings>(true);
            if (!(settings != null ? settings.gateEnabled : Enabled)) return;

            bool allowPb = settings != null && settings.gatePhysBoneSubtrees;

            // APS が固定時に切り替える PhysBone 複製だけ、無効化時の姿勢リセットを解除する。
            // constraint の停止候補がなくても実行するが、プラグインの有効設定には従う。
            var pbPaths = CollectApsFixedPbPaths(root);
            if (pbPaths.Count == 0)
            {
                Debug.LogWarning("[APS Gate] APS が固定時に切り替える PhysBone 複製 (APS_PB) が" +
                                 "見つかりません。APS の版が想定と違う可能性があります" +
                                 " (PB 固定品質の強制はスキップ。ゲートは続行)");
            }
            else
            {
                int frozen = 0;
                foreach (var p in pbPaths)
                {
                    var t = root.transform.Find(p);
                    if (t != null) frozen += ForceNoResetWhenDisabled(t);
                }
                Debug.Log($"[APS Gate] PB 固定品質: APS が切り替える複製 {pbPaths.Count} 箇所のうち " +
                          $"{frozen} 個を resetWhenDisabled=false に強制" +
                          " (固定した瞬間の形で固まり、解除時はその姿勢から再開)");
            }

            // APS のコンポーネントはこの時点で既に消費済みなので存在チェックはしない。
            var paths = CollectGatedPaths(root);

            // APS 自身が m_IsActive を握っているパスには触らない。
            // 触ると2レイヤーが同じプロパティを取り合い、後勝ちで APS の意図が潰れる。
            var apsOwned = CollectApsIsActivePaths(root);
            int clash = paths.Count(apsOwned.Contains);
            if (clash > 0) paths = paths.Where(p => !apsOwned.Contains(p)).ToList();

            Debug.Log($"[APS Gate] 候補 {paths.Count} 件" +
                      (clash > 0 ? $" (APS が m_IsActive を持つ {clash} 件を除外)" : ""));
            if (paths.Count == 0) return;

            // メッシュの骨と、MA BoneProxy の移動先 (APS 6.x は実ボーンを Driver の下へ移す)。
            // これを含む階層を止めると、未固定中に体がアニメーションへ追従しなくなる。
            var bodyBones = CollectBodyBones(root);

            var gated = new List<string>();
            var gatedRoots = new List<Transform>();
            foreach (var path in paths)
            {
                var t = root.transform.Find(path);
                if (t == null || !IsSafeToGate(t, allowPb) || HoldsBodyBones(t, bodyBones)) continue;
                gatedRoots.Add(t);
                gated.Add(path);
            }

            // クローン骨格そのもの。constraint を持たない中間オブジェクトも
            // まとめて落としたいのでサブツリーごと。
            // APS 自身が `ap.transform.Find("WorldFix/FixRoot")` と決め打ちしている名前。
            var worldFix = FindWorldFix(root.transform);
            if (worldFix == null)
            {
                Debug.LogWarning("[APS Gate] WorldFix/FixRoot が見つかりません。" +
                                 "クローン骨格側はゲートせず続行します。");
            }
            else if (HoldsBodyBones(worldFix, bodyBones))
            {
                Debug.Log($"[APS Gate] '{PathOf(worldFix, root.transform)}' は体を動かす骨を含むためゲートしません" +
                          " (APS 6.x の構成)");
            }
            else if (!allowPb && CountPhysBones(worldFix) is var pb && pb > 0)
            {
                // PhysBone を含むサブツリーは、無効化時の姿勢リセットを解除してから停止する必要がある。
                // その変更を許可していない場合は、クローン階層全体を停止対象から外す。
                Debug.LogWarning(
                    $"[APS Gate] クローン骨格 '{PathOf(worldFix, root.transform)}' に PhysBone が "
                    + $"{pb} 個あるためゲートしません。"
                    + "非アクティブにすると固定時に揺れものがレスト位置で固まります。"
                    + "(kieApsGate の「PhysBone を含むサブツリーもゲートする」で有効化できます)");
            }
            else
            {
                gatedRoots.Add(worldFix);
                gated.Add(PathOf(worldFix, root.transform));
                Debug.Log($"[APS Gate] クローン骨格 '{PathOf(worldFix, root.transform)}' もゲート");
            }

            // 本体移動に伴う PhysBone の慣性は変更しない。検討結果は CHANGELOG の「調査記録」を参照。

            // ゲート対象に PhysBone が入るなら、復帰時に姿勢を捨てないよう
            // resetWhenDisabled を倒しておく。SetActive の前に行うこと。
            if (allowPb)
            {
                int forced = gatedRoots.Sum(ForceNoResetWhenDisabled);
                if (forced > 0)
                    Debug.Log($"[APS Gate] ゲート対象内の PhysBone {forced} 個を resetWhenDisabled=false に強制");
            }

            foreach (var t in gatedRoots) t.gameObject.SetActive(false);

            // 明示設定がある場合だけ、姿勢リセットの解除をアバター全体へ広げる。
            if (settings != null && settings.freezePbAtCurrentPose)
            {
                int n = ForceNoResetWhenDisabled(root.transform);
                Debug.Log($"[APS Gate] 揺れ物固定: アバター全体の PhysBone {n} 個を resetWhenDisabled=false に強制");
            }

            if (gated.Count == 0)
            {
                Debug.LogWarning("[APS Gate] ゲートできる対象がありませんでした。");
                return;
            }

            BuildGateLayer(ctx, root, gated);
            // 停止対象を利用者が確認できるよう、件数と各オブジェクトのパスを記録する。
            Debug.Log($"[APS Gate] {gated.Count} 個のトラッキング constraint を {FixParam} でゲートしました:\n  "
                      + string.Join("\n  ", gated));
        }

        /// APS が固定時に m_IsActive で切り替える PhysBone 複製 (`APS_PB`) のパス。
        /// constraint と同じく「1 にも 0 にもされている」ことを条件にする —
        /// 片側しか無いものは切り替えではない。名前 `APS_PB` は APS が
        /// `pb.transform.Find("APS_PB")` と決め打ちしている側の定数。
        private static List<string> CollectApsFixedPbPaths(GameObject root)
        {
            var on = new HashSet<string>();
            var off = new HashSet<string>();
            foreach (var clip in AllClips(root))
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (b.propertyName != "m_IsActive" || b.type != typeof(GameObject)) continue;
                    if (b.path != "APS_PB" && !b.path.EndsWith("/APS_PB")) continue;
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;
                    (curve.keys[0].value > 0.5f ? on : off).Add(b.path);
                }
            }
            on.IntersectWith(off);
            return on.ToList();
        }

        /// APS の生成クリップから「m_Enabled を 1 にも 0 にもされている constraint」のパスを引く。
        /// これが「クローン追従専用＝静止時に止めてよい」ものの定義。
        private static List<string> CollectGatedPaths(GameObject root)
        {
            var on = new HashSet<string>();
            var off = new HashSet<string>();
            foreach (var clip in AllClips(root))
            {
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                {
                    if (b.propertyName != "m_Enabled") continue;
                    if (b.type == null || !ConstraintTypes.Contains(b.type.Name)) continue;
                    var curve = AnimationUtility.GetEditorCurve(clip, b);
                    if (curve == null || curve.length == 0) continue;
                    (curve.keys[0].value > 0.5f ? on : off).Add(b.path);
                }
            }
            on.IntersectWith(off);
            return on.ToList();
        }

        /// APS(や他ギミック)が m_IsActive をアニメーションしているパス
        private static HashSet<string> CollectApsIsActivePaths(GameObject root)
        {
            var set = new HashSet<string>();
            foreach (var clip in AllClips(root))
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    if (b.propertyName == "m_IsActive" && b.type == typeof(GameObject))
                        set.Add(b.path);
            return set;
        }

        private static IEnumerable<AnimationClip> AllClips(GameObject root)
        {
            var seen = new HashSet<RuntimeAnimatorController>();
            var controllers = new List<RuntimeAnimatorController>();

            foreach (var ma in root.GetComponentsInChildren<ModularAvatarMergeAnimator>(true))
                if (ma != null && ma.animator != null) controllers.Add(ma.animator);

            var desc = root.GetComponent<VRCAvatarDescriptor>();
            if (desc != null && desc.baseAnimationLayers != null)
                foreach (var l in desc.baseAnimationLayers)
                    if (!l.isDefault && l.animatorController != null) controllers.Add(l.animatorController);

            foreach (var c in controllers)
            {
                if (c == null || !seen.Add(c)) continue;
                foreach (var clip in c.animationClips)
                    if (clip != null) yield return clip;
            }
        }

        /// クローン骨格の根を探す。
        /// 自身の名前では引かない — APS のバージョンで `WorldFix` / `APS_WorldFix` と揺れる。
        /// 子の `FixRoot` で引く(APS が `Find("WorldFix/FixRoot")` と決め打ちしている側)。
        /// MA が (MA WorldFixedRoot) 配下へ移動させるため元と移動先が同時に存在しうるので、
        /// 中身が多い方を選ぶ。
        private static Transform FindWorldFix(Transform root)
        {
            return root.GetComponentsInChildren<Transform>(true)
                .Where(t => t != null && t.Find("FixRoot") != null)
                .OrderByDescending(CountLiveConstraints)
                .FirstOrDefault(t => CountLiveConstraints(t) > 0);
        }

        private static int CountLiveConstraints(Transform t)
        {
            return t.GetComponentsInChildren<Behaviour>(true)
                .Count(b => b != null && b.enabled && ConstraintTypes.Contains(b.GetType().Name));
        }

        /// サブツリー内の PhysBone / Collider の数。
        /// **enabled は見ない。** 編集時に無効でも、APS がアニメーションで有効化する
        /// ことがあるため、1 個でもあれば落とさない判断にする。
        private static int CountPhysBones(Transform t)
        {
            return t.GetComponentsInChildren<Component>(true)
                .Count(c => c != null
                            && (c.GetType().Name == "VRCPhysBone"
                                || c.GetType().Name == "VRCPhysBoneCollider"));
        }

        private static HashSet<Transform> CollectBodyBones(GameObject root)
        {
            var set = new HashSet<Transform>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr.rootBone != null) set.Add(smr.rootBone);
                foreach (var b in smr.bones) if (b != null) set.Add(b);
            }
            foreach (var bp in root.GetComponentsInChildren<ModularAvatarBoneProxy>(true))
                if (bp != null && bp.target != null) set.Add(bp.target);
            return set;
        }

        private static bool HoldsBodyBones(Transform t, HashSet<Transform> bodyBones) =>
            t.GetComponentsInChildren<Transform>(true).Any(bodyBones.Contains);

        /// 描画・音声・Animator 等を含む階層を除外し、PhysBone は allowPb の指定に従う。
        private static bool IsSafeToGate(Transform t, bool allowPb)
        {
            foreach (var c in t.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                var n = c.GetType().Name;
                if (n == "SkinnedMeshRenderer" || n == "MeshRenderer" ||
                    n == "ParticleSystem" || n == "Light" || n == "Camera" ||
                    n == "Animator" || n == "AudioSource")
                    return false;
                // 編集時に無効でも APS が有効化するため、enabled に関係なく調べる。
                // allowPb の場合は呼び出し側が resetWhenDisabled を解除してから停止する。
                if (!allowPb && (n == "VRCPhysBone" || n == "VRCPhysBoneCollider"))
                    return false;
            }
            return true;
        }

        /// サブツリー内の全 VRCPhysBone の resetWhenDisabled を false にする。戻り値は変更数。
        private static int ForceNoResetWhenDisabled(Transform t)
        {
            int changed = 0;
            foreach (var b in t.GetComponentsInChildren<Behaviour>(true))
            {
                if (b == null || b.GetType().Name != "VRCPhysBone") continue;
                var f = b.GetType().GetField("resetWhenDisabled");
                if (f == null) continue;
                if ((bool)f.GetValue(b)) { f.SetValue(b, false); changed++; }
            }
            return changed;
        }

        private static string PathOf(Transform t, Transform root)
        {
            var parts = new List<string>();
            while (t != null && t != root) { parts.Insert(0, t.name); t = t.parent; }
            return string.Join("/", parts);
        }

        /// m_IsActive を APS_FixBody で 0/1 する 1 レイヤーを FX へ合流させる
        private static void BuildGateLayer(BuildContext ctx, GameObject root, List<string> paths)
        {
            var off = new AnimationClip { name = "APSGate_Off" };
            var on = new AnimationClip { name = "APSGate_On" };
            foreach (var p in paths)
            {
                off.SetCurve(p, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 0f, 0f));
                on.SetCurve(p, typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 0f, 1f));
            }

            var ac = new AnimatorController { name = "APSGate" };
            ac.AddParameter(FixParam, AnimatorControllerParameterType.Bool);
            ac.AddLayer("APSGate");
            var sm = ac.layers[0].stateMachine;

            var sOff = sm.AddState("Off", new Vector2(300, 0));
            sOff.motion = off;
            sOff.writeDefaultValues = false;
            var sOn = sm.AddState("On", new Vector2(300, 80));
            sOn.motion = on;
            sOn.writeDefaultValues = false;
            sm.defaultState = sOff;

            AddTransition(sOff, sOn, true);
            AddTransition(sOn, sOff, false);

            var layers = ac.layers;
            layers[0].defaultWeight = 1f;
            ac.layers = layers;

            ctx.AssetSaver.SaveAsset(off);
            ctx.AssetSaver.SaveAsset(on);
            ctx.AssetSaver.SaveAsset(ac);
            foreach (var l in ac.layers) ctx.AssetSaver.SaveAsset(l.stateMachine);

            var holder = new GameObject("APSGate");
            holder.transform.SetParent(root.transform, false);
            var merge = holder.AddComponent<ModularAvatarMergeAnimator>();
            merge.animator = ac;
            merge.layerType = VRCAvatarDescriptor.AnimLayerType.FX;
            merge.deleteAttachedAnimator = true;
            merge.pathMode = MergeAnimatorPathMode.Absolute;
            merge.matchAvatarWriteDefaults = false;
        }

        private static void AddTransition(AnimatorState from, AnimatorState to, bool wanted)
        {
            var tr = from.AddTransition(to);
            tr.hasExitTime = false;
            tr.duration = 0f;
            tr.AddCondition(wanted ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0, FixParam);
        }
    }
}
