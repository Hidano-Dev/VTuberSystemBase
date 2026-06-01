using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RealtimeAvatarController.Avatar.Builtin;
using RealtimeAvatarController.Core;
using UnityEngine;
using UnityEngine.TestTools;
using VTuberSystemBase.CharacterSelectionTab.Contracts;
using VTuberSystemBase.CoreIpc.Abstractions;
using VTuberSystemBase.RacMainOutputAdapter.Bootstrapper;
using VTuberSystemBase.RacMainOutputAdapter.Tests.Doubles;

namespace VTuberSystemBase.RacMainOutputAdapter.Tests.Integration
{
    /// <summary>
    /// <see cref="RacMainOutputAdapterConfig.InitialSlotRoster"/>（空スロット roster）の挙動を検証する。
    /// RAC の <see cref="SlotManager"/> は「空スロット」を持てない（生成=割当）ため、roster は
    /// アダプタ層で①空カードとして <c>slots/catalog</c> に publish ②各 slotId の assignment/command
    /// ハンドラを事前登録、の 2 点を担う。これにより「空枠への初回 assignment」が SlotManager 未登録状態に
    /// 届き、applier が Remove→Add の churn なしで AddSlotAsync を一回だけ実行する。
    /// </summary>
    public sealed class RosterSeedingTests
    {
        private RacRegistryFixture _fixture;
        private InMemoryDispatcher _dispatcher;
        private RecordingMessageSink _sink;
        private InMemoryAvatarKeyResolver _keyResolver;
        private InMemoryAvatarSchemaProvider _schemaProvider;
        private RecordingAvatarSettingsAdapter _settingsAdapter;
        private RacMainOutputAdapterBootstrapper _boot;

        [SetUp]
        public void SetUp()
        {
            _fixture = new RacRegistryFixture();
            _fixture.SetUp(providerTypeId: BuiltinAvatarProviderFactory.BuiltinProviderTypeId, moCapTypeId: "Stub");

            _dispatcher = new InMemoryDispatcher();
            _sink = new RecordingMessageSink(_dispatcher);
            _keyResolver = new InMemoryAvatarKeyResolver();
            _schemaProvider = new InMemoryAvatarSchemaProvider();
            _settingsAdapter = new RecordingAvatarSettingsAdapter();

            var mikuConfig = ScriptableObject.CreateInstance<BuiltinAvatarProviderConfig>();
            mikuConfig.name = "miku";
            mikuConfig.avatarPrefab = null; // StubAvatarProvider は config を見ないので null OK
            _keyResolver.SetEntries(new Dictionary<string, AvatarProviderDescriptor>
            {
                ["miku"] = new AvatarProviderDescriptor
                {
                    ProviderTypeId = BuiltinAvatarProviderFactory.BuiltinProviderTypeId,
                    Config = mikuConfig,
                },
            });

            var config = new RacMainOutputAdapterConfig
            {
                InitialSlotRoster = new[]
                {
                    new SlotRosterEntry("slot-01", "Player 1"),
                    new SlotRosterEntry("slot-02", "Player 2"),
                },
            };

            _boot = new RacMainOutputAdapterBootstrapper(config);
            _boot.OverrideServices(
                dispatcher: _dispatcher,
                messageSink: _sink,
                keyResolver: _keyResolver,
                schemaProvider: _schemaProvider,
                settingsAdapter: _settingsAdapter,
                mocapFactory: new VTuberSystemBase.RacMainOutputAdapter.Defaults.StubMoCapSourceConfigFactory(),
                logger: new FakeDiagnosticsLogger());
            _boot.Initialize();
        }

        [TearDown]
        public void TearDown()
        {
            _boot?.Dispose();
            _dispatcher?.Dispose();
            _fixture?.TearDown();
        }

        [Test]
        public void Roster_PublishesEmptyCardsInCatalog_WithRosterDisplayNames()
        {
            var payload = LatestSlotCatalog();
            Assert.That(payload, Is.Not.Null, "slots/catalog should be published during Initialize.");

            var byId = new Dictionary<string, SlotCatalogEntry>();
            foreach (var e in payload.Slots) byId[e.SlotId] = e;

            Assert.That(byId.ContainsKey("slot-01"), Is.True, "roster slot-01 should appear as a card.");
            Assert.That(byId.ContainsKey("slot-02"), Is.True, "roster slot-02 should appear as a card.");
            Assert.That(byId["slot-01"].DisplayName, Is.EqualTo("Player 1"));
            Assert.That(byId["slot-02"].DisplayName, Is.EqualTo("Player 2"));
        }

        [Test]
        public void Roster_PreRegistersAssignmentHandlers_WithoutCreatingSlotManagerSlots()
        {
            // 空枠の assignment/command ハンドラは事前登録される。
            Assert.That(_dispatcher.HasHandler(CharacterTopics.SlotAssignment("slot-01"), MessageKind.State), Is.True);
            // SlotCommand（Reset/Reload）は Event ハンドラとして登録される。
            Assert.That(_dispatcher.HasHandler(CharacterTopics.SlotCommand("slot-01"), MessageKind.Event), Is.True);

            // ただし SlotManager には未登録（空スロットは具現化しない）。
            var sm = GetSlotManager();
            Assert.That(sm.GetSlot("slot-01"), Is.Null, "roster slot must NOT exist in SlotManager until assigned.");
        }

        [UnityTest]
        public IEnumerator Assignment_ToRosterSlot_CreatesSlotFresh_NoChurn() => UniTask.ToCoroutine(async () =>
        {
            var sm = GetSlotManager();

            // 割当前: roster slot は SlotManager 未登録（= Remove→Add churn の起点が存在しない）。
            Assert.That(sm.GetSlot("slot-01"), Is.Null);

            int before = _sink.Entries.Count;
            _dispatcher.EmitState(
                CharacterTopics.SlotAssignment("slot-01"),
                new SlotAssignmentPayload { AvatarKey = "miku" });

            // HandleStateAsync は Forget() で非同期実行されるので status が出るまで待つ。
            for (int i = 0; i < 60 && _sink.Entries.Count - before < 2; i++)
            {
                await UniTask.Yield();
            }

            // 空枠への初回割当は AddSlotAsync 一回で Active に到達する。
            var handle = sm.GetSlot("slot-01");
            Assert.That(handle, Is.Not.Null, "assignment to a roster slot should create the slot.");
            Assert.That(handle.State, Is.EqualTo(SlotState.Active));

            // 終端 status は Assigned。
            var statusTopic = CharacterTopics.SlotStatus("slot-01");
            string lastStatus = null;
            foreach (var e in _sink.Entries)
            {
                if (e.Topic == statusTopic && e.Payload is SlotStatusPayload sp)
                {
                    lastStatus = sp.Status;
                }
            }
            Assert.That(lastStatus, Is.EqualTo("Assigned"));

            // roster slot は割当後もカタログに残り続ける（roster の安定 DisplayName を維持）。
            var payload = LatestSlotCatalog();
            var found = false;
            foreach (var e in payload.Slots)
            {
                if (e.SlotId == "slot-01") { found = true; Assert.That(e.DisplayName, Is.EqualTo("Player 1")); }
            }
            Assert.That(found, Is.True);
        });

        private SlotCatalogPayload LatestSlotCatalog()
        {
            SlotCatalogPayload latest = null;
            foreach (var e in _sink.Entries)
            {
                if (e.Topic == CharacterTopics.SlotsCatalog && e.Payload is SlotCatalogPayload p)
                {
                    latest = p;
                }
            }
            return latest;
        }

        private SlotManager GetSlotManager()
        {
            var field = typeof(RacMainOutputAdapterBootstrapper).GetField("_slotManager",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            return (SlotManager)field!.GetValue(_boot);
        }
    }
}
