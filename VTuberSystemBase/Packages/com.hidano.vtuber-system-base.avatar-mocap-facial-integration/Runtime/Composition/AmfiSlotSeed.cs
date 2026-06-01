using System;
using UnityEngine;

namespace VTuberSystemBase.AvatarMocapFacialIntegration.Composition
{
    /// <summary>
    /// 起動時に AMFI が seed する 1 スロット分の roster エントリ。
    /// RAC の <c>SlotManager</c> は「空スロット」概念を持たず生成=割当が不可分のため、
    /// AMFI 側で「どの slotId にどの avatarKey を初期割当するか」を宣言し、
    /// <see cref="AmfiCompositionRoot"/> が Initialize 後に <c>AddSlotAsync</c> で具現化する。
    /// seed 後は SlotManager の Created→Active 通知で既存アダプタが assignment/command ハンドラを
    /// 動的登録するため、UI からの Reset / 再割当が継続して機能する。
    /// </summary>
    [Serializable]
    public sealed class AmfiSlotSeed
    {
        [SerializeField, Tooltip("seed するスロット ID（例: slot-01）。一意であること。")]
        private string _slotId = string.Empty;

        [SerializeField, Tooltip("AvatarCatalog 上の avatarKey。CatalogAvatarKeyResolver で解決される。")]
        private string _avatarKey = string.Empty;

        [SerializeField, Tooltip("UI 表示名。空のときは slotId を使う。")]
        private string _displayName = string.Empty;

        public string SlotId => _slotId ?? string.Empty;
        public string AvatarKey => _avatarKey ?? string.Empty;
        public string DisplayName => string.IsNullOrWhiteSpace(_displayName) ? SlotId : _displayName;
    }
}
