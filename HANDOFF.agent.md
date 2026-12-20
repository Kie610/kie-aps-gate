# Agent handoff v1

updated: 2026-12-21
repo: D:/GitHub_WorkSpace/VRC/kie-packages/com.kie.kie-aps-gate (origin = github.com/Kie610/kie-aps-gate)
work_branch: main
upstream: origin/main@8f1a645
base: main@d969dcc
goal: APS の追従 constraint を未固定中だけ止め、固定時は揺れものを「その場の形」で固める

## State

complete:
- A: 2026-08-23 の旧 handoff には、1.0.0 リリース済み、開発終了、0.5.0-alpha 修正済みと記録されている。現在の外部公開状態は今回再確認していない。原文は Obsidian Vault の `記録/kieApsGate/引き継ぎ履歴/` に保存した。

verified:
<!-- 過去の自由文記録は現行 evidence fields へ再検証していないため空欄 -->
- C: 2026-12-21 — evidence: status=PASS; kind=runtime; command=ApsHairProbe.RunFix (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=歩行中の固定・解除 2 回をツールなしの APS と比較 (自分側と Non Local Clone); counts=passed=81, failed=0, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=PASS; kind=runtime; command=ApsHairProbe.RunFixScale (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=同じ比較を首 0.92・頭 0.9 に縮めたアバターで実施; counts=passed=81, failed=0, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=PASS; kind=runtime; command=ApsHairProbe.RunFixDlc (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=同じ比較を PropPlacer・ExtraBone 付きで実施; counts=passed=78, failed=0, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=FAIL; kind=runtime; command=ApsHairProbe.RunFixAlter (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=AlterBody 付きの比較。不合格は分身の髪とリボンの揺れ。1.0.1 のコードでも同じ数値で出る; counts=passed=135, failed=4, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=PASS; kind=runtime; command=ApsScaleLinkProbe.RunWithGate (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=kieApsScaleLink との併用 (静的 32、Play 20); counts=passed=52, failed=0, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=PASS; kind=runtime; command=ApsGatePlayProbe.RunGate と RunControl (avatar-dev batchmode); environment=avatar-dev, APS 6.2.0, Milfy Variant 複製, Av3Emulator; scope=未固定中の体の追従 (1 実行を 1 件と数える); counts=passed=2, failed=0, skipped=0, not-run=0
- C: 2026-12-21 — evidence: status=PASS; kind=compile; command=ApsGateBuildTest.Run (avatar-dev batchmode NDMF ビルド); environment=avatar-dev, APS 6.2.0; scope=ビルド結果の形 (コンポーネント有り、全体で有効化、拡張機能付き); counts=passed=25, failed=0, skipped=0, not-run=0

not-run:
- U: U7 1.1.0 の Build Release は未実行で、利用者の承認待ち (commit・push は 2026-12-21 に承認済み)。
- U: U1 過去の runtime 検証記録は、原文に自由文の折り返しや旧 counts 表記が含まれているため、status・kind・command・environment・scope・counts をすべて機械的に確定できない。原文は履歴に保存し、今回の再検証は未実施。
- U: U8 VRChat 実機での見た目、VR トラッキング、MotionBlend 併用、フレーム時間は未確認。
- U: U2 AlterBody があるとき軽量化を止めているのは、止めた版で分身の骨格の位置がずれた部品が増えたため。原因は未調査。分身の髪の差は「固定した瞬間の形を保つ」機能によると推測しているが未確認。
- U: U3 VRChat SDK へのフィードバックは未実施。

- U: U5 バックアップ保存先が未指定のため、今回は未実施。親AGENTSの対象表に従い、保存先や外部権限を推測で追加しない。

## Decisions

- C: 2026-12-21 Driver の鎖をアバター直下へ移し、残った APS_WorldFix だけを未固定中に止める方式にした (カクつき対策の追加は利用者が承認)。止める階層は有効な状態で読み込ませる。無効で始めると、最初の固定で体が 1 フレーム跳ぶ。
- C: 2026-12-21 APS 4.3.14 での確認は、利用者が不要と判断した。
- C: 2026-12-18 修正前の kieApsGate は APS 6.2.0 で未固定中に体を止めていた。6.x では体を動かす Driver の鎖が APS_WorldFix の中にあり、階層ごと止めたため。メッシュの骨か MA BoneProxy の移動先を含む階層は止めないよう直した。
- C: APS 本体には手を加えず、NDMF の `AfterPlugin` で後段に挟まる。
- C: 既定はオフ。`ApsGateSettings` または一括メニューで指定したアバターだけをビルド時に対象とする。
- C: `APS_PB` の複製に限り `resetWhenDisabled` を扱い、他のギミックの PhysBone には触れない。
- C: 0.2.0-alpha 以降の公開契約、パッケージ ID、利用者向けフィールド名は `AGENTS.md` を正本とする。
- C: 追加機能は終了し、以降は APS 側の更新追従と不具合修正を行う。
- C: 手順パッケージの採否、適合、不採用理由は、Obsidian Vault の `記録/kieApsGate/引き継ぎ履歴/` の「2026-09-13 管理手順の適用記録」を正本とする。

## Next

- GitHub Actions の Build Release を手動で実行し、1.1.0 を公開する — blocked-by: U7
- 利用者のアバターへ導入し、VRChat で髪の動きとポーズの固定を確かめる — blocked-by: U8
- APS 側の更新追従または不具合修正が必要になった場合は、`AGENTS.md` の契約と `docs/agent-appendix.md` の該当手順を読み、avatar-dev の複製アバターで検証する — blocked-by: none
- 過去の runtime 証拠を現行 schema で再利用する必要が生じた場合は、原文と実行ログを照合して不足している fields を補う — blocked-by: U1
- AlterBody でも軽量化が要るようになったら、止めた階層を戻したときに分身がずれる原因を調べる — blocked-by: U2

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
