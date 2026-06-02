using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using VTuberSystemBase.AvatarMocapFacialIntegration.Catalog;
using VTuberSystemBase.CharacterSelectionTab.Contracts;
using VTuberSystemBase.AvatarMocapFacialIntegration.Mocap;
using VTuberSystemBase.AvatarMocapFacialIntegration.Resolution;
using VTuberSystemBase.CoreIpc.Abstractions;
using VTuberSystemBase.OutputRendererShell.Abstractions;
using VTuberSystemBase.OutputRendererShell.Scene;
using VTuberSystemBase.RacMainOutputAdapter.Bootstrapper;
using VTuberSystemBase.RacMainOutputAdapter.Diagnostics;
using VTuberSystemBase.RacMainOutputAdapter.Drivers;
using VTuberSystemBase.RacMainOutputAdapter.Internal;
using RealtimeAvatarController.Core;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace VTuberSystemBase.AvatarMocapFacialIntegration.Composition
{
    /// <summary>
    /// AMFI runtime composition root for avatar catalog resolution, VMC source configuration,
    /// RAC adapter startup, and SlotMotionDriver wiring.
    /// </summary>
    [DefaultExecutionOrder(110)]
    [DisallowMultipleComponent]
    public sealed class AmfiCompositionRoot : MonoBehaviour
    {
        [Header("AMFI")]
        [SerializeField] private AvatarCatalog _avatarCatalog;
        [SerializeField] private SlotMotionDriver _slotMotionDriver;

        [Header("Slot Seeding")]
        [SerializeField, Tooltip("起動時に AddSlotAsync で初期割当するスロット roster。RAC は空スロット概念を持たないため、ここで slotId→avatarKey を宣言して具現化する。空のときは何も seed しない（従来どおり slots=0 で起動）。")]
        private List<AmfiSlotSeed> _seedSlots = new();

        [Header("Output Renderer Shell")]
        [SerializeField] private OutputSceneBootstrapper _outputSceneBootstrapper;

        [Header("IPC Bus Provider")]
        [SerializeField] private MonoBehaviour _coreIpcBusProviderBehaviour;

        [Header("Lifecycle")]
        [SerializeField] private bool _autoStart = true;
        [SerializeField] private bool _enableFacial;

        [SerializeField, Tooltip("ON にすると MoCap(VMC) が送る目線(LeftEye/RightEye)ボーンの適用を打ち消し、目線を FacialControl の gaze など別系統に委ねる。VMC の目線と FacialControl の目線が競合する場合に使う。")]
        private bool _suppressMocapEyeControl;

        [Header("Diagnostics")]
        [SerializeField] private AdapterLogLevel _minLogLevel = AdapterLogLevel.Info;

        private IOutputCommandDispatcher _injectedDispatcher;
        private IOutputSceneRoots _injectedSceneRoots;
        private IAdapterMessageSink _injectedMessageSink;
        private IDiagnosticsLogger _injectedLogger;
        private SlotMotionDriver _injectedDriver;

        private RacMainOutputAdapterBootstrapper _bootstrapper;
        private IFacialAttacherBridge _facialAttacher;
        private bool _started;

        public RacMainOutputAdapterBootstrapper Bootstrapper => _bootstrapper;
        public SlotMotionDriver Driver => _slotMotionDriver;
        public bool IsRunning => _bootstrapper?.IsRunning == true;
        public bool HasAvatarCatalog => _avatarCatalog != null;

        public void ConfigureDependencies(
            AvatarCatalog avatarCatalog = null,
            OutputSceneBootstrapper outputSceneBootstrapper = null,
            MonoBehaviour coreIpcBusProviderBehaviour = null,
            bool? autoStart = null,
            bool? enableFacial = null,
            bool? suppressMocapEyeControl = null,
            IReadOnlyList<AmfiSlotSeed> seedSlots = null)
        {
            _avatarCatalog = avatarCatalog ?? _avatarCatalog;
            _outputSceneBootstrapper = outputSceneBootstrapper ?? _outputSceneBootstrapper;
            _coreIpcBusProviderBehaviour = coreIpcBusProviderBehaviour ?? _coreIpcBusProviderBehaviour;
            if (autoStart.HasValue)
            {
                _autoStart = autoStart.Value;
            }

            if (enableFacial.HasValue)
            {
                _enableFacial = enableFacial.Value;
            }

            if (suppressMocapEyeControl.HasValue)
            {
                _suppressMocapEyeControl = suppressMocapEyeControl.Value;
            }

            if (seedSlots != null)
            {
                _seedSlots = new List<AmfiSlotSeed>(seedSlots);
            }
        }

        public void OverrideServices(
            IOutputCommandDispatcher dispatcher = null,
            IOutputSceneRoots sceneRoots = null,
            IAdapterMessageSink messageSink = null,
            IDiagnosticsLogger logger = null,
            SlotMotionDriver slotMotionDriver = null)
        {
            _injectedDispatcher = dispatcher ?? _injectedDispatcher;
            _injectedSceneRoots = sceneRoots ?? _injectedSceneRoots;
            _injectedMessageSink = messageSink ?? _injectedMessageSink;
            _injectedLogger = logger ?? _injectedLogger;
            _injectedDriver = slotMotionDriver ?? _injectedDriver;
        }

        private void OnEnable()
        {
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
#endif
        }

        private void OnDisable()
        {
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
#endif
        }

        private void Start()
        {
            if (!_autoStart) return;
            if (!Application.isPlaying) return;

            Initialize();
        }

        public void Initialize()
        {
            if (_started && IsRunning) return;

            var logger = _injectedLogger ?? new UnityConsoleDiagnosticsLogger { MinimumLevel = _minLogLevel };
            var dispatcher = _injectedDispatcher ?? ResolveDispatcher();
            var messageSink = _injectedMessageSink ?? ResolveMessageSink();

            if (dispatcher == null)
            {
                logger.Log(
                    AdapterLogLevel.Warning,
                    AdapterLogCategories.Bootstrap,
                    "AmfiCompositionRoot Initialize aborted because no IOutputCommandDispatcher is available.");
                return;
            }

            if (messageSink == null)
            {
                logger.Log(
                    AdapterLogLevel.Warning,
                    AdapterLogCategories.Bootstrap,
                    "AmfiCompositionRoot Initialize aborted because no IAdapterMessageSink is available.");
                return;
            }

            var keyResolver = new CatalogAvatarKeyResolver(_avatarCatalog, logger);
            var schemaProvider = new InMemoryAvatarSchemaProvider(_avatarCatalog);
            var mocapFactory = new VmcMoCapSourceConfigFactory();

            _bootstrapper = new RacMainOutputAdapterBootstrapper(BuildAdapterConfig());
            _bootstrapper.OverrideServices(
                dispatcher: dispatcher,
                sceneRoots: _injectedSceneRoots ?? ResolveSceneRoots(),
                messageSink: messageSink,
                keyResolver: keyResolver,
                schemaProvider: schemaProvider,
                mocapFactory: mocapFactory,
                logger: logger);
            _bootstrapper.Initialize();

            var slotManager = _bootstrapper.SlotManager;
            if (slotManager == null)
            {
                logger.Log(
                    AdapterLogLevel.Warning,
                    AdapterLogCategories.Bootstrap,
                    "AmfiCompositionRoot initialized RAC adapter but SlotManager was null; SlotMotionDriver was not attached.");
                return;
            }

            var driver = EnsureDriver();
            driver.ExcludeEyeBonesFromMotion = _suppressMocapEyeControl;
            driver.Attach(slotManager);
            AttachFacialIfEnabled(slotManager);
            EnsureAudioListenerForFacial();
            // roster の空枠は BuildAdapterConfig → SlotCatalogPublisher が空カードとして publish 済み。
            // avatarKey を持つ seed のみ、起動後に assignment を publish して自動割当する（churn なし）。
            if (Application.isPlaying)
            {
                StartCoroutine(PublishSeedAssignments(messageSink, logger));
            }
            _started = true;
        }

        /// <summary>
        /// <see cref="_seedSlots"/> を RAC アダプタの roster（常設の空カード）に変換した config を組む。
        /// roster slotId は <see cref="SlotCatalogPublisher"/> が空カードとして publish し、Bootstrapper が
        /// assignment/command ハンドラを事前登録するため、空枠への割当が churn なしで成立する。
        /// </summary>
        private RacMainOutputAdapterConfig BuildAdapterConfig()
        {
            if (_seedSlots == null || _seedSlots.Count == 0)
            {
                return new RacMainOutputAdapterConfig();
            }

            var roster = new List<SlotRosterEntry>(_seedSlots.Count);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var seed in _seedSlots)
            {
                if (seed == null) continue;
                var slotId = seed.SlotId;
                if (string.IsNullOrWhiteSpace(slotId)) continue;
                if (!seen.Add(slotId)) continue;
                roster.Add(new SlotRosterEntry(slotId, seed.DisplayName));
            }

            return new RacMainOutputAdapterConfig { InitialSlotRoster = roster };
        }

        /// <summary>
        /// avatarKey を持つ seed について、起動後に <c>slot/{id}/assignment</c> を publish して既定アバターを
        /// 自動割当する。roster slot は SlotManager 未登録のため applier は AddSlotAsync を 1 回だけ実行し
        /// （Remove→Add の churn なし）、UI カードも assignment echo で「割当済み」へ正しく遷移する。
        /// catalog（roster の空カード）が UI へ届いてから assignment が処理されるよう数フレーム待つ。
        /// avatarKey 未設定の seed は空枠のまま（オペレーターが手動割当する）。
        /// </summary>
        private IEnumerator PublishSeedAssignments(IAdapterMessageSink messageSink, IDiagnosticsLogger logger)
        {
            if (_seedSlots == null || _seedSlots.Count == 0 || messageSink == null) yield break;

            // IPC inbound bridge / UI 購読 / 初回 catalog flush が立ち上がるのを待つ。
            yield return null;
            yield return null;

            foreach (var seed in _seedSlots)
            {
                if (seed == null) continue;
                var slotId = seed.SlotId;
                var avatarKey = seed.AvatarKey;
                if (string.IsNullOrWhiteSpace(slotId) || string.IsNullOrWhiteSpace(avatarKey)) continue;

                try
                {
                    messageSink.PublishState(
                        CharacterTopics.SlotAssignment(slotId),
                        new SlotAssignmentPayload { AvatarKey = avatarKey });
                    logger.Log(
                        AdapterLogLevel.Info,
                        AdapterLogCategories.Bootstrap,
                        $"AmfiCompositionRoot published seed assignment slot '{slotId}' avatar '{avatarKey}'.");
                }
                catch (Exception ex)
                {
                    logger.Log(
                        AdapterLogLevel.Warning,
                        AdapterLogCategories.Bootstrap,
                        $"AmfiCompositionRoot seed assignment publish for slot '{slotId}' threw: {ex.Message}");
                }
            }
        }

        public void Shutdown()
        {
            DetachFacial();

            try
            {
                _slotMotionDriver?.Detach();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AmfiCompositionRoot] SlotMotionDriver.Detach threw: {ex}");
            }

            try
            {
                _bootstrapper?.Shutdown();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AmfiCompositionRoot] Bootstrapper.Shutdown threw: {ex}");
            }
            finally
            {
                _bootstrapper = null;
                _started = false;
            }
        }

        private void OnDestroy()
        {
            Shutdown();
        }

        private IOutputCommandDispatcher ResolveDispatcher()
        {
            if (_outputSceneBootstrapper == null)
            {
                _outputSceneBootstrapper = FindAnyObjectByType<OutputSceneBootstrapper>();
            }

            return _outputSceneBootstrapper?.Dispatcher;
        }

        private IOutputSceneRoots ResolveSceneRoots()
        {
            if (_outputSceneBootstrapper == null)
            {
                _outputSceneBootstrapper = FindAnyObjectByType<OutputSceneBootstrapper>();
            }

            return _outputSceneBootstrapper?.Roots;
        }

        private IAdapterMessageSink ResolveMessageSink()
        {
            var bus = ResolveBus();
            return bus == null ? null : new CoreIpcBusMessageSink(bus);
        }

        private ICoreIpcBus ResolveBus()
        {
            if (_coreIpcBusProviderBehaviour is ICoreIpcBusProvider provider)
            {
                return provider.CoreIpcBus;
            }

            return null;
        }

        private SlotMotionDriver EnsureDriver()
        {
            if (_injectedDriver != null)
            {
                _slotMotionDriver = _injectedDriver;
                return _slotMotionDriver;
            }

            if (_slotMotionDriver != null) return _slotMotionDriver;

            _slotMotionDriver = GetComponent<SlotMotionDriver>();
            if (_slotMotionDriver == null)
            {
                _slotMotionDriver = gameObject.AddComponent<SlotMotionDriver>();
            }

            return _slotMotionDriver;
        }

        /// <summary>
        /// uLipSync は AudioSource の <c>OnAudioFilterRead</c> でマイク入力を解析するが、これはシーンに
        /// AudioListener が 1 つも無いと発火しない（マイクは録れているのに解析へサンプルが渡らず volume=0 になる）。
        /// メイン出力が RT/Spout 中心のシーンには AudioListener が無いことがあるため、facial 有効かつ
        /// 既存 AudioListener が無い場合のみ 1 つ追加する（複数 AudioListener 警告を避けるため存在時は何もしない）。
        /// </summary>
        private void EnsureAudioListenerForFacial()
        {
            if (!_enableFacial) return;

            var listeners = FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
            if (listeners != null && listeners.Length > 0) return;

            gameObject.AddComponent<AudioListener>();
            Debug.Log(
                "[AmfiCompositionRoot] No AudioListener in scene; added one on AmfiCompositionRoot so uLipSync "
                + "(OnAudioFilterRead) receives microphone audio. NOTE: with a listener the mic AudioSource is audible; "
                + "use headphones or route the uLipSync AudioSource to a muted AudioMixerGroup to avoid feedback.");
        }

        private void AttachFacialIfEnabled(SlotManager slotManager)
        {
            if (!_enableFacial) return;

            _facialAttacher ??= ReflectionFacialAttacherBridge.Create();
            if (_facialAttacher == null)
            {
                Debug.LogWarning("[AmfiCompositionRoot] Facial is enabled, but FacialControllerAttacher is not available.");
                return;
            }

            try
            {
                _facialAttacher.Attach(slotManager, _avatarCatalog);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AmfiCompositionRoot] FacialControllerAttacher.Attach threw: {ex}");
            }
        }

        private void DetachFacial()
        {
            try
            {
                _facialAttacher?.Detach();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AmfiCompositionRoot] FacialControllerAttacher.Detach threw: {ex}");
            }
            finally
            {
                _facialAttacher = null;
            }
        }

        private interface IFacialAttacherBridge
        {
            void Attach(SlotManager slotManager, AvatarCatalog catalog);
            void Detach();
        }

        private sealed class ReflectionFacialAttacherBridge : IFacialAttacherBridge
        {
            private const string AttacherTypeName =
                "VTuberSystemBase.AvatarMocapFacialIntegration.Facial.FacialControllerAttacher, VTuberSystemBase.AvatarMocapFacialIntegration.Facial";

            private readonly object _instance;
            private readonly System.Reflection.MethodInfo _attachMethod;
            private readonly System.Reflection.MethodInfo _detachMethod;

            private ReflectionFacialAttacherBridge(
                object instance,
                System.Reflection.MethodInfo attachMethod,
                System.Reflection.MethodInfo detachMethod)
            {
                _instance = instance;
                _attachMethod = attachMethod;
                _detachMethod = detachMethod;
            }

            public static ReflectionFacialAttacherBridge Create()
            {
                var type = Type.GetType(AttacherTypeName);
                if (type == null) return null;

                var attachMethod = type.GetMethod(
                    "Attach",
                    new[] { typeof(SlotManager), typeof(AvatarCatalog) });
                var detachMethod = type.GetMethod("Detach", Type.EmptyTypes);
                if (attachMethod == null || detachMethod == null) return null;

                return new ReflectionFacialAttacherBridge(
                    Activator.CreateInstance(type),
                    attachMethod,
                    detachMethod);
            }

            public void Attach(SlotManager slotManager, AvatarCatalog catalog)
            {
                _attachMethod.Invoke(_instance, new object[] { slotManager, catalog });
            }

            public void Detach()
            {
                _detachMethod.Invoke(_instance, Array.Empty<object>());
            }
        }

#if UNITY_EDITOR
        private void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode)
            {
                Shutdown();
            }
        }
#endif
    }
}
