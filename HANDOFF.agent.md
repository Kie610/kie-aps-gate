# Agent handoff v1

updated: 2026-12-18
repo: D:/GitHub_WorkSpace/VRC/kie-packages/com.kie.kie-aps-gate (origin = github.com/Kie610/kie-aps-gate)
work_branch: main
upstream: origin/main@a44fcd3
base: main@d969dcc
goal: APS の追従 constraint を未固定中だけ止め、固定時は揺れものを「その場の形」で固める

## State

complete:
- A: 2026-08-23 の旧 handoff には、1.0.0 リリース済み、開発終了、0.5.0-alpha 修正済みと記録されている。現在の外部公開状態は今回再確認していない。原文は Obsidian Vault の `記録/kieApsGate/引き継ぎ履歴/` に保存した。

verified:
<!-- 過去の自由文記録は現行 evidence fields へ再検証していないため空欄 -->
- C: 2026-12-18 — evidence: status=PASS; kind=runtime; command=ApsGatePlayProbe.RunGate と RunControl (avatar-dev batchmode, Av3Emulator Non Local Clone); environment=avatar-dev, APS 6.2.0, MA 1.19.5, NDMF 1.15.3, Milfy Variant 複製; scope=修正後のゲートありで未固定中の元ボーンが Animator 骨格へ追従し emote で動く (差 0.00°、右上腕 98.84°、対照と一致); counts=passed=2, failed=0, skipped=0, not-run=0
- C: 2026-12-18 — evidence: status=FAIL; kind=compile; command=ApsGateBuildTest.Run (avatar-dev batchmode NDMF ビルド); environment=avatar-dev, APS 6.2.0; scope=修正後の既存ビルド検査。不合格は A のゲート層の合流 (6.x では安全に止められる対象が 0 件); counts=passed=22, failed=1, skipped=0, not-run=0

not-run:
- U: U6 修正の APS 4.3.14 での回帰確認は未実施 (avatar-dev の APS は 6.2.0。4.3.14 の退避は avatar-dev/Backups/ZeroFactory_APS4.3.14_2026-12-18.zip)。
- U: U7 1.0.1 の Build Release は未実行で、利用者の承認待ち (commit・push は 2026-12-20 に承認済み)。6.x ではゲートの軽量化がほぼ効かないことは CHANGELOG と README に記載した。
- U: U1 過去の runtime 検証記録は、原文に自由文の折り返しや旧 counts 表記が含まれているため、status・kind・command・environment・scope・counts をすべて機械的に確定できない。原文は履歴に保存し、今回の再検証は未実施。
- U: U2 AlterBody の併用検証は別のアバターが必要なため保留。
- U: U3 VRChat SDK へのフィードバックは未実施。
- U: U4 今回は管理文書のみの更新であり、Unity・compile・runtime・hardware の検証は未実行。

- U: U5 バックアップ保存先が未指定のため、今回は未実施。親AGENTSの対象表に従い、保存先や外部権限を推測で追加しない。

## Decisions

- C: 2026-12-18 修正前の kieApsGate は APS 6.2.0 で未固定中に体を止めていた (Non Local Clone で元ボーンと Animator 骨格の差が最大 91.07°、emote で右上腕 0.00°)。6.x では体を動かす Driver の鎖が APS_WorldFix の中にあり、APS が固定時に切る constraint も Driver 自身に付くため。メッシュの骨か MA BoneProxy の移動先を含む階層はゲートしないよう直した。2026-12-18 利用者が 1.0.1 として公開準備に進めることを決定。
- C: APS 本体には手を加えず、NDMF の `AfterPlugin` で後段に挟まる。
- C: 既定はオフ。`ApsGateSettings` または一括メニューで指定したアバターだけをビルド時に対象とする。
- C: `APS_PB` の複製に限り `resetWhenDisabled` を扱い、他のギミックの PhysBone には触れない。
- C: 0.2.0-alpha 以降の公開契約、パッケージ ID、利用者向けフィールド名は `AGENTS.md` を正本とする。
- C: 追加機能は終了し、以降は APS 側の更新追従と不具合修正を行う。
- C: 手順パッケージの採否、適合、不採用理由は、Obsidian Vault の `記録/kieApsGate/引き継ぎ履歴/` の「2026-09-13 管理手順の適用記録」を正本とする。

## Next

- GitHub Actions の Build Release を手動で実行し、1.0.1 を公開する — blocked-by: U7
- APS 4.3.14 で修正の回帰を確認する — blocked-by: U6
- APS 側の更新追従または不具合修正が必要になった場合は、`AGENTS.md` の契約と `docs/agent-appendix.md` の該当手順を読み、avatar-dev の複製アバターで検証する — blocked-by: none
- 過去の runtime 証拠を現行 schema で再利用する必要が生じた場合は、原文と実行ログを照合して不足している fields を補う — blocked-by: U1
- AlterBody との併用検証を行う場合は、別アバターを用意してから実施する — blocked-by: U2

## Paths

- C: `AGENTS.md` — 常時守る規則、公開契約、検証境界、handoff の正本と更新責任。
- C: `HANDOFF.md` — handoff 文書へのリンクだけを掲載する index。
- C: `docs/agent-appendix.md` — 作業別の参照条件、検証、統合および更新手順。
- C: `CHANGELOG.md` — リリース履歴と慣性問題の調査記録。
- C: `Editor/ApsConstraintGate.cs` — 判定・停止・PB 固定品質の実装。
- C: `Runtime/ApsGateSettings.cs` — 利用者が置くコンポーネント。
- C: `../../avatar-dev/Assets/kieApsGateDebug/` — 検証ハーネス。

## Resume protocol

1. `AGENTS.md` を読み、実装・仕様・検証の変更対象に応じて `docs/agent-appendix.md` の該当節だけを読む。
2. 現在の仕様・操作・契約は `AGENTS.md` と `README.md`、リリース経緯は `CHANGELOG.md`、現在の進捗・判断・未解決事項はこの handoff、過去の状態は Obsidian Vault の `記録/kieApsGate/引き継ぎ履歴/` から直接確認する。
3. `git status -sb` と live の HEAD/upstream を確認し、既存の dirty を保全する。アバターの実装を変更した場合だけ、`../../avatar-dev` の複製を用いて compile・runtime・hardware の証拠を分けて記録する。
4. 子担当は割り当て範囲だけを変更し、共有状態・検証結果・未解決事項を親へ返す。親が差分と証拠を検品して統合し、handoff の State/Decisions/Next と schema を維持する。
5. push・公開・Release・外部書込みは、別途明示的な許可がある場合だけ行う。
