using System.Collections.Generic;

namespace VTuberSystemBase.RacMainOutputAdapter.Bootstrapper
{
    /// <summary>
    /// 起動時に「空スロット（プレイヤー枠）」として常設するカタログ roster の 1 件。
    /// RAC の <c>SlotManager</c> は「空スロット」を表現できない（生成=割当）ため、
    /// アダプタ側でこの roster を <c>slots/catalog</c> に空カードとして混ぜて publish し、
    /// 各 slotId の assignment / command ハンドラを起動時に事前登録する。これにより
    /// 「空枠に割り当てる」初回 assignment が SlotManager 未登録状態に届き、Remove→Add の
    /// churn なしで AddSlotAsync 一回だけ走る（UI カードも正しく「割当済み」へ遷移する）。
    /// </summary>
    public readonly struct SlotRosterEntry
    {
        public SlotRosterEntry(string slotId, string displayName)
        {
            SlotId = slotId;
            DisplayName = displayName;
        }

        public string SlotId { get; }
        public string DisplayName { get; }
    }

    /// <summary>
    /// 本アダプタの実行時設定値。<see cref="RacMainOutputAdapterBootstrapper"/> のコンストラクタで受け取る。
    /// 既定値は本 spec の design.md（Performance &amp; Scalability）と整合する保守的な値。
    /// </summary>
    public sealed class RacMainOutputAdapterConfig
    {
        /// <summary>
        /// 起動時に空カードとして常設するスロット roster。null/空のとき従来どおり（slots=0 起動・
        /// catalog は SlotManager の Active スロットのみ）。
        /// </summary>
        public IReadOnlyList<SlotRosterEntry> InitialSlotRoster { get; init; }

        /// <summary>
        /// <see cref="ExtensionPoints.IAvatarSchemaProvider.Resolve"/> の同期実行が
        /// この閾値（ms）を超えた場合に <c>SchemaProvider.Slow</c> 診断ログを残す（Requirement 5.4）。
        /// 上流タイムアウトは 5 秒のため、4 秒（4000ms）を既定値とする。
        /// </summary>
        public int SchemaProviderSlowThresholdMs { get; init; } = 4000;

        /// <summary>
        /// <c>slot/{id}/error</c> の <c>Detail</c> フィールドの最大文字数（Requirement 7.3）。
        /// 既定 512。
        /// </summary>
        public int MaxErrorDetailLength { get; init; } = 512;

        /// <summary>
        /// IPC 受信開始前の publish を保留する <c>PendingPublishQueue</c> の容量。
        /// 既定 16。容量超過時は古い順に破棄し警告ログを残す。
        /// </summary>
        public int PendingPublishQueueCapacity { get; init; } = 16;
    }
}
