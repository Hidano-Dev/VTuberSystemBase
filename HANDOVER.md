# セッション引き継ぎノート — avatar-mocap-facial-integration

avatar-mocap-facial-integration の **Phase 2（FacialControl 演者自走表情）を InputSystem 経路で実機完了**させたセッション。VRM での表情が出ない真因（UniVRM10 の上書き）を特定し非破壊修正した。次は **uLipSync を実マイクで確認 + VMC 全身 mocap の再確認**。

## ◯ 今回やったこと（2026-06-02）

- **VRM 切り分け（HANDOVER 最優先項目）に決着**: FacialControl は BlendShape 名駆動で **VRM でも計算は完全に正しい**（FBX 専用ではない）。表情が出なかった真因は **UniVRM10 `Vrm10Instance` が LateUpdate で expression を BlendShape に適用し、FacialController の出力を毎フレーム 0 上書き**していたこと。
- **非破壊修正を実装**: `FacialControllerAttacher.RelaxVrmExpressionOverwrite`（reflection で `Vrm10Instance.UpdateType=Update`）。VRM の springBone(髪揺れ)/lookAt は Update で維持しつつ FacialController の LateUpdate 書込みを最後に勝たせる。UniVRM へ hard 依存しない（FBX には no-op）。
- **`_enableFacial` 配線を実装**: `IntegratedDemoBootstrap` に `_amfiEnableFacial` SerializeField 追加 + `ConfigureDependencies(enableFacial:)` 配線。
- **タスク 11.1 完了**: `Assets/AMFI/KizunaAI_FacialProfile.asset` 作成。**Expression は KizunaAI 同梱の AnimationClip 方式（クリップ方式）に再構築済**（`Assets/KizunaAI/Kizuna_AI_KAMATTE_VRM0.x/Kizuna_AI_KAMATTE_VRM0.x.Animations/BlendShape.*.anim` を使用、ReferenceModel=KizunaAI prefab 設定済、cachedSnapshot はクリップのカーブ値÷100 でベイク）。emotion=LastWins: neutral/joy/angry/sorrow/fun/surprised、lipsync=Blend: lip_a/i/u/e/o。`Assets/AMFI/KizunaAI_FacialInput.inputactions`（Expression ActionMap、**表情6個 → N/J/K/L/I/U キー**: neutral=N joy=J angry=K sorrow=L fun=I surprised=U）。catalog `_facialProfile` に割当済。aiueo は uLipSync 専用（キー無し）、blink/look はキー化せず（gaze/auto 向けに将来対応）。
- **タスク 11.2 を InputSystem 経路で実機検証完了**: `_amfiEnableFacial` ON で Play → FacialController が KizunaAI VRM に attach・IsInitialized=True。キーボード **J=joy / K=anger** で表情が LastWins 切替（joy: 閉じ目+口角上げ+笑い眉=100、K で joy→0・anger→100）を Scene ビューで視覚確認。
- tasks.md の 11/11.1/11.2 を `[x]` に更新。`uloop compile` エラー 0。

## ◯ 決定事項・ハマりどころ

- **FacialCharacterProfileSO の罠**: SO の `_expressions[].cachedSnapshot` は Unity が null 保存できず空インスタンス化する → `FacialCharacterProfileConverter` が `cachedSnapshot != null` で空 snapshot を優先し `blendShapeValues` を無視 → 全 expression bsCount=0。**`cachedSnapshot.blendShapes` を `blendShapeValues`（0〜1 スケール、内部で×100）から populate して回避**（実施済）。
- **実行順での解決は不可**: `MonoImporter.SetExecutionOrder` は package スクリプト（読取専用 meta）に永続しない（set 後も 0）。→ UpdateType 方式を採用。
- **レジストリ登録キー**: `Register(slug, sub)` → `{slug}:{sub}`、`Register(slug)` → `{slug}`。InputSystem trigger sink は slug `input`（emotion 層の inputSource `input` と一致）、uLipSync の phoneme overlay は `ulipsync:a..o`（lipsync 層の inputSource と一致）。
- SO/InputActions 作成・wiring は `uloop execute-dynamic-code` で実施（型は dynamic-code から参照可、SerializeReference も `AssetDatabase.CreateAsset` で正しくシリアライズ）。**InputActionAsset は必ず `.inputactions` 拡張子で作る**こと（`.asset` で `CreateAsset` するとデータは有効でも Inspector に Input Actions エディタが出ず空表示になる）。`.inputactions` は JSON テキスト=`asset.ToJson()` の内容を書き出して `ImportAsset`。`AssetDatabase.DeleteAsset` は execute-dynamic-code で禁止 → 旧ファイルは PowerShell `Remove-Item` で `.asset`+`.meta` を削除。
- アバター実体は **Scene ビュー**で確認（Game ビュー=オペレータ UI、メイン出力は RT→Spout）。`uloop screenshot --capture-mode rendering` は空配列が出るので `--window-name Scene` を使用。Scene カメラは `SceneView.lastActiveSceneView.LookAt(headPos, ...)` で頭部にフレーミング。

## ◯ 次にやること（優先度順）

1. **【ユーザー必須】uLipSync を実マイクで確認**: 配線・デバイス選択（AG06/AG03、PlayerPrefs 保存済）・AudioListener 不在問題まで解決済。**残るは発話で口形 a/i/u/e/o が動くかの最終確認のみ**。`uLipSync.result.rawVolume` はフル音量で 1e-3（ノイズフロア）まで来ているので、発話で volume/phoneme が上がるはず。⚠フィードバック注意: AudioListener 追加で mic 音がスピーカーに出る（uLipSync は出力をゼロ化しない）。mute/volume/AudioListener.volume は**解析も殺す**ので不可。ヘッドホン運用 or ミュート AudioMixerGroup を uLipSync の AudioSource.outputAudioMixerGroup に割当 or uLipSync 後段に出力ゼロ化 MonoBehaviour を足す（未実装、要望あれば対応）。
2. **【ユーザー必須】VMC 全身 mocap の再確認**: 本セッションは VMagicMirror 未送信のため body 追従は未確認。`UpdateType=Update` 変更は body pipeline（SlotMotionDriver/HumanoidMotionApplier、LateUpdate）と独立で neutral 想定だが、127.0.0.1:39539 送信で表情と全身が同時に動くこと + 髪 springBone が動くことを実機確認。
3. **`/kiro:validate-impl avatar-mocap-facial-integration` 再実行**（任意）: Phase 2 完了の最終検証。uLipSync/VMC のユーザー確認待ちは既知の残として扱う。
4. （任意）他経路: ARKit/PerfectSync OSC は KizunaAI の ARKit 52 種 BlendShape（index 53-104、`facial_bs.eyeBlinkLeft` 等）に直結可能。README 手順に沿って AdapterBinding を追加。

## ◯ 関連ファイル

### 仕様
- `.kiro/specs/avatar-mocap-facial-integration/{requirements,design,tasks}.md`, `spec.json`

### AMFI パッケージ（今回変更）
- `Packages/com.hidano.vtuber-system-base.avatar-mocap-facial-integration/Facial/FacialControllerAttacher.cs`（**`RelaxVrmExpressionOverwrite` 追加** = Phase 2 の VRM 修正本体）
- `.../Runtime/Composition/AmfiCompositionRoot.cs`（`_enableFacial` 既存）

### 統合（今回変更）
- `Packages/com.hidano.vtuber-system-base.integrated-demo/Runtime/IntegratedDemoBootstrap.cs`（**`_amfiEnableFacial` SerializeField + ConfigureDependencies 配線**追加）

### 検証用アセット（今回作成）
- `Assets/AMFI/KizunaAI_FacialProfile.asset`（FacialCharacterProfileSO）
- `Assets/AMFI/KizunaAI_FacialInput.inputactions`（InputActionAsset。`.asset` ではなく `.inputactions` で作ること=Inspector に Action エディタを出すため）
- `Assets/AMFI/KizunaAI_AvatarCatalog.asset`（`_facialProfile` に上記 Profile 割当済）
- MainDemo シーン `IntegratedDemoRoot`: `_amfiEnableFacial=true`、`_amfiAvatarCatalog`/seed `slot-01→kizuna-ai-kamatte` 設定・保存済

### 環境
- Unity `6000.3.10f1`（Editor 実体 `D:\UnityEditors\6000.3.10f1`、起動 `scripts/launch-unity.ps1`）/ URP 17.3.0。`AMFI_FACIAL` は Standalone に定義済。
- 実 prefab は VRM `Assets/KizunaAI/Kizuna_AI_KAMATTE_VRM0.x/Kizuna_AI_KAMATTE_VRM0.x.vrm`（isHuman=True、face_geo に BlendShape 105: 0-52 オリジナル表情 / 53-104 ARKit52 種）。
- VMC: VMagicMirror → `127.0.0.1:39539`（送信先 IP は 127.0.0.1 必須）。
