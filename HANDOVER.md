# セッション引き継ぎノート — avatar-mocap-facial-integration

avatar-mocap-facial-integration の **Phase 1（avatar 表示 + VMC 全身 mocap）を実機で完了**させたセッション。次は **Phase 2（FacialControl 演者自走表情 / タスク 11.x）** に着手する。

## ◯ 今回やったこと

- `/kiro:validate-impl avatar-mocap-facial-integration` → **GO（条件付き・Critical ゼロ）**
- tasks.md を実態同期（コード実装タスク + タスク 8/8.1/8.2 を `[x]`）
- 自動テスト全緑: adapter EditMode 2 / PlayMode 52、AMFI EditMode 14 / PlayMode 7
- KizunaAI VRM（`Assets/KizunaAI/KizunaAI_KAMATTE/KizunaAI_KAMATTE.prefab`、isHuman=True/SMR16/BlendShape105）で **表示 + VMagicMirror VMC 全身追従**を実機確認（タスク 8 完了）
- **空スロット問題をアダプタの roster 機構で根治**（後述）+ roster 専用テスト 3 件追加
- VMC 不達を切り分け → 原因は **VMagicMirror の送信先 IP 誤り**。127.0.0.1 修正で全身追従成立

## ◯ 決定事項

- 構成は Option C（新規 AMFI パッケージ + 既存 rac-main-output-adapter に最小追加）継続
- **roster 機構**: RAC `SlotManager` は「空スロット」を持てない（生成=割当）ため、アダプタ層に空 roster を追加。`RacMainOutputAdapterConfig.InitialSlotRoster`(`SlotRosterEntry`) → `SlotCatalogPublisher` が「空カード ∪ Active」をマージ publish + Bootstrapper が roster slotId に assignment/command ハンドラ事前登録。空枠への割当が **churn なし単一 AddSlotAsync** で成立
- AMFI 起動条件: `IntegratedDemoBootstrap._amfiAvatarCatalog`(SerializeField) に AvatarCatalog を割当てると `UseAmfiRacPath=true` で AMFI 経路（空なら従来 Host にデグレード）
- seed: `IntegratedDemoBootstrap._amfiSeedSlots`(`AmfiSlotSeed{slotId,avatarKey,displayName}`) → AMFI が roster 化。avatarKey 付きは起動後 `PublishSeedAssignments` で自動割当（Play 即表示）、空は手動割当用の空枠
- MainDemo シーンの `IntegratedDemoRoot` に catalog + seed `slot-01→kizuna-ai-kamatte("Player 1")` 設定・保存済み
- 検証用作成アセット: `Assets/AMFI/KizunaAI_AvatarCatalog.asset`
- メイン出力は RT→Spout（前セッション確定）。アバター実体確認は **Scene ビュー**（Game ビュー=オペレータ UI のみ）

## ◯ 捨てた選択肢と理由

- **Option A（AMFI が `SlotManager.AddSlotAsync` を直接駆動して seed）**: applier が既存 Active スロットへの assignment で Remove→Add churn → その瞬間 catalog から slot が消え UI の `AssignedAvatarKey` が prune される → カードが「(empty)」のまま。UI の AssignedAvatarKey は `slot/{id}/assignment`→`ApplyAssignment` のみで埋まる（status echo/catalog では埋まらない）ため却下
- **option A ハイブリッド（seed 後に assignment publish）**: 同じ churn で UI が壊れ却下 → roster 機構に決定
- **VMC 受信側の IPv4/IPv6 を疑う**: uOSC は `IPv6Any + IPv6Only=0` dual-stack で IPv4 も受信可、受信スレッドも継続ポーリング = 受信側は正常。原因は送信側 IP 誤りだった

## ◯ ハマりどころ

- **uloop run-tests はファイル編集直後だと旧アセンブリで走る**ことがある → 編集後は必ず `uloop compile` を挟む（roster テストが一度これで誤 fail）
- `execute-dynamic-code` は `Type.GetType` が Restricted で禁止 → 型は直接参照。`-ExecutionPolicy Bypass` も拒否 → スクリプトは `& script.ps1` で直呼び
- Editor は `D:\UnityEditors\6000.3.10f1`（Hub 既定パスに無い）。起動は `scripts/launch-unity.ps1`
- `uloop screenshot --capture-mode rendering` は稀に空配列 → リトライ
- Addressables 未設定エラー（thumbnail / RuntimeData null）は既知の非致命（AMFI は Addressables 非依存で無関係）

## ◯ 学び

- **VMC が動かないときの切り分け**: 稼働中の `uOSC.uOscServer.onDataReceived` に listener を足して `VMC_RX` をログ観測すれば、「未到達=送信側」か「到達したが適用不可=受信側」を即判定できる
- ボーン駆動確認は `Animator.GetBoneTransform(RightUpperArm 等).localRotation` を t0/t1/t2 サンプルし差分を見る
- 「空スロット↔割当」のような UI/ドメイン間モデル不一致は、コア（RAC）を触らずアダプタ層の roster で吸収できた

## ◯ 次にやること（Phase 2 / 優先度順）

1. **【最優先・切り分け】KizunaAI VRM で FacialControl が動くか確認**: FacialControl は現状 **FBX 前提（VRM 今後）**。VRM(BlendShape 105 あり)で `FacialController` が動くか、`FacialCharacterProfileSO` の BlendShape マッピングが要るか先に検証。動かない場合は Phase 2 の対象アバターを再検討
2. **Facial 有効化の配線**: 現状 `IntegratedDemoBootstrap` は `enableFacial` 未指定（=false）。**`_enableFacial` を ON にする配線（SerializeField 追加 + ConfigureDependencies 受け渡し）が未実装**。seed と同パターンで追加要。ON にすると `AmfiCompositionRoot._enableFacial` → `ReflectionFacialAttacherBridge` 経由で `FacialControllerAttacher.Attach(slotManager, catalog)` が呼ばれる
3. **タスク 11.1**: `FacialCharacterProfileSO` 作成（AdapterBindings = OSC ポート/ARKit/uLipSync 既定値）→ `Assets/AMFI/KizunaAI_AvatarCatalog.asset` の該当エントリの弱型 `_facialProfile` に割当（`as FacialCharacterProfileSO` で解決）
4. **タスク 11.2**: 演者入力（OSC/ARKit・uLipSync・InputSystem）で表情が切り替わることを Scene/Spout(OBS) で実機確認
5. 完了後 tasks.md の 9〜11 系チェック更新 + `/kiro:validate-impl` 再実行

## ◯ 関連ファイル

### 仕様
- `.kiro/specs/avatar-mocap-facial-integration/{requirements,design,tasks}.md`, `spec.json`

### AMFI パッケージ（今回変更）
- `Packages/com.hidano.vtuber-system-base.avatar-mocap-facial-integration/Runtime/Composition/AmfiCompositionRoot.cs`（roster→config の `BuildAdapterConfig`、`PublishSeedAssignments`、`_enableFacial`、`ReflectionFacialAttacherBridge`）
- `.../Runtime/Composition/AmfiSlotSeed.cs`（今回追加）
- `.../Facial/FacialControllerAttacher.cs`（**Phase 2 本体**、`AMFI_FACIAL` defineConstraints・既に有効）
- `.../Runtime/Catalog/AvatarCatalog.cs` / `AvatarCatalogEntryAsset.cs`（`_facialProfile` 弱型 = Phase 2 で使用）

### アダプタ roster（今回変更）
- `Packages/com.hidano.vtuber-system-base.rac-main-output-adapter/Runtime/Bootstrapper/RacMainOutputAdapterConfig.cs`（`SlotRosterEntry`/`InitialSlotRoster`）
- `.../Runtime/Bootstrapper/RacMainOutputAdapterBootstrapper.cs`（roster ハンドラ事前登録）
- `.../Runtime/Senders/SlotCatalogPublisher.cs`（roster マージ publish）
- `.../Tests/Runtime/Integration/RosterSeedingTests.cs`（今回追加・PlayMode 3 件）

### 統合・シーン・アセット
- `Packages/com.hidano.vtuber-system-base.integrated-demo/Runtime/IntegratedDemoBootstrap.cs`（`_amfiAvatarCatalog` / `_amfiSeedSlots` / `EnsureAmfiRootAfterBusReady`）
- `Assets/Samples/VTuberSystemBase Integrated Demo/0.1.0/Integrated Demo Scene Walkthrough/MainDemo.unity`
- `Assets/AMFI/KizunaAI_AvatarCatalog.asset`, `Assets/KizunaAI/KizunaAI_KAMATTE/KizunaAI_KAMATTE.prefab`

### 環境
- Unity `6000.3.10f1` / URP 17.3.0。Editor 実体 `D:\UnityEditors\6000.3.10f1`、起動 `scripts/launch-unity.ps1`
- VMC: VMagicMirror → `127.0.0.1:39539`（送信先 IP は 127.0.0.1 必須）。受信は AMFI 経路で無改修 OK
