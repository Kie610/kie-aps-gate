// APS が生成したアニメーションから追従用 constraint を選び、未固定中の GameObject を停止する。
// APS が m_Enabled を切り替える対象だけを選ぶ。実ボーン保持用の constraint を止めると
// 固定解除後の姿勢を壊すため、対象選別は CollectGatedPaths と IsSafeToGate で行う。
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.Dynamics;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3.Dynamics.Constraint.Components;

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

            // MA がワールド固定の階層を作った後に行う。AnimatorServicesContext が移動後のパスへ追従させる。
            InPhase(BuildPhase.Transforming)
                .AfterPlugin(ApsPlugin)
                .AfterPlugin("nadena.dev.modular-avatar")
                .BeforePlugin("com.anatawa12.avatar-optimizer")
                .WithRequiredExtension(typeof(AnimatorServicesContext), seq =>
                    seq.Run("Move APS body drivers out of the world-fixed root", UnpinBodyDrivers));
        }

        private static bool IsEnabled(GameObject root)
        {
            // コンポーネントが付いていればそれが優先。無ければプロジェクト全体の既定
            // (既定はオフ)。つまり「入れただけでは何も起きない」。
            var settings = root.GetComponentInChildren<ApsGateSettings>(true);
            return settings != null ? settings.gateEnabled : Enabled;
        }

        /// APS 6.x は体と髪の骨を MA のワールド固定の階層に置く。その下の PhysBone は、本体の移動が
        /// フレームごとに変わるたびに跳ぶ。体の Driver は未固定中も固定中も自身の constraint で
        /// ワールド上の位置に合うので、鎖の根元だけをアバター直下へ移す。固定用の骨格は残す。
        private static void UnpinBodyDrivers(BuildContext ctx)
        {
            var root = ctx.AvatarRootTransform;
            if (!IsEnabled(root.gameObject)) return;

            var bodyBones = CollectBodyBones(root.gameObject);
            foreach (var fixRoot in root.GetComponentsInChildren<Transform>(true)
                         .Where(t => t.name == "FixRoot" && t.parent != null && t.parent.name.StartsWith("APS_WorldFix"))
                         .ToList())
            {
                bool moved = false;
                foreach (var driver in fixRoot.Cast<Transform>().ToList())
                {
                    var constraint = driver.GetComponent<VRCParentConstraint>();
                    if (!driver.name.EndsWith(".Driver") || constraint == null || !HoldsBodyBones(driver, bodyBones)) continue;
                    // 3 つ目以降の source は APS MotionBlend のもの。再生中は親を基準に解くため、移すと再生位置が変わる。
                    if (constraint.Sources.Count > 2)
                    {
                        Debug.LogWarning($"[APS Gate] '{driver.name}' は MotionBlend を使うため、ワールド固定の階層から移しません。" +
                                         "移動中に髪などの揺れものがカクつくことがあります。");
                        continue;
                    }
                    driver.SetParent(root, true);
                    Debug.Log($"[APS Gate] 体の骨 '{driver.name}' をワールド固定の階層からアバター直下へ移しました" +
                              " (移動中の揺れもののカクつき対策)");
                    moved = true;
                }
                if (moved) GateHandleSkeleton(ctx, fixRoot.parent);
            }
        }

        /// 体の Driver が抜けた後の APS_WorldFix に残るのは、固定中だけ使う骨格と操作ハンドル。
        /// 未固定の間は階層ごと止める。未固定中も要るものが残っていれば止めない。
        private static void GateHandleSkeleton(BuildContext ctx, Transform worldFix)
        {
            var root = ctx.AvatarRootTransform;
            var settings = root.GetComponentInChildren<ApsGateSettings>(true);
            bool allowPb = settings != null && settings.gatePhysBoneSubtrees;

            string reason = null;
            var bones = new HashSet<Transform>(worldFix.GetComponentsInChildren<Transform>(true));
            // APS の操作ハンドル以外のメッシュが骨を使っていれば止めない。後から表示する服もあるので、非表示でも数える
            var user = root.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(r => r.bones.Any(bones.Contains) && !IsApsPart(r.transform, root));
            if (user != null) reason = $"メッシュ '{user.name}' が骨を使っています";
            else if (worldFix.GetComponentsInChildren<ContactBase>(true).Length > 0) reason = "Contact を含みます";
            else if (!IsSafeToGate(worldFix, allowPb))
                reason = allowPb ? "描画や音声などを含みます"
                    : "PhysBone を含みます (kieApsGate の「Gate Phys Bone Subtrees」で有効化できます)";

            var asc = ctx.Extension<AnimatorServicesContext>();
            var active = EditorCurveBinding.FloatCurve(
                asc.ObjectPathRemapper.GetVirtualPathForObject(worldFix), typeof(GameObject), "m_IsActive");
            if (reason == null && asc.AnimationIndex.GetClipsForBinding(active).Any())
                reason = "ほかのアニメーションが有効・無効を切り替えています";
            if (reason != null)
            {
                Debug.LogWarning($"[APS Gate] '{worldFix.name}' は止めません: {reason}");
                return;
            }

            var fx = asc.ControllerContext.Controllers[VRCAvatarDescriptor.AnimLayerType.FX];
            if (!fx.Parameters.TryGetValue(FixParam, out var fixParam) || fixParam.type != AnimatorControllerParameterType.Bool)
            {
                Debug.LogWarning($"[APS Gate] '{worldFix.name}' は止めません: FX に {FixParam} (Bool) がありません");
                return;
            }
            // shortcut: AlterBody の分身も同じ階層を使い、止めると分身の骨格の位置がずれた。AlterBody で軽量化が要るようになったら原因を調べる
            if (fx.Parameters.ContainsKey("APS_FixAlterBody"))
            {
                Debug.Log($"[APS Gate] '{worldFix.name}' は止めません: AlterBody (分身) が同じ階層を使います");
                return;
            }

            VirtualClip Clip(string name, float value)
            {
                var clip = VirtualClip.Create(name);
                clip.SetFloatCurve(active, AnimationCurve.Constant(0f, 0f, value));
                return clip;
            }
            VirtualStateTransition To(VirtualState dest, AnimatorConditionMode mode)
            {
                var t = VirtualStateTransition.Create();
                t.SetDestination(dest);
                t.ExitTime = null;
                t.Duration = 0f;
                t.Conditions = ImmutableList.Create(new AnimatorCondition { mode = mode, parameter = FixParam });
                return t;
            }

            var sm = fx.AddLayer(LayerPriority.Default, "APSGate_Handles").StateMachine;
            var off = sm.AddState("Off", Clip("APSGate_Handles_Off", 0f));
            var on = sm.AddState("On", Clip("APSGate_Handles_On", 1f));
            off.WriteDefaultValues = on.WriteDefaultValues = false;
            // 一度も有効になっていない constraint は、有効にした直後のフレームで正しい位置を返さず、
            // 最初の固定で体が 1 フレーム跳ぶ。有効な状態で読み込ませ、最初の更新で Off へ移す。
            sm.DefaultState = on;
            off.Transitions = ImmutableList.Create(To(on, AnimatorConditionMode.If));
            on.Transitions = ImmutableList.Create(To(off, AnimatorConditionMode.IfNot));

            int constraints = CountLiveConstraints(worldFix);
            ForceNoResetWhenDisabled(worldFix);
            Debug.Log($"[APS Gate] 固定中だけ使う骨格 '{active.path}' を未固定の間は止めます (constraint {constraints} 個)");
        }

        private static void Apply(BuildContext ctx)
        {
            var root = ctx.AvatarRootObject;

            if (!IsEnabled(root)) return;
            var settings = root.GetComponentInChildren<ApsGateSettings>(true);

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

        private static bool IsApsPart(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (t.name.StartsWith("APS_")) return true;
            return false;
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
