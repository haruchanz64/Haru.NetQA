using System;
using System.Collections.Generic;
using System.IO;
using NetQAToolkit.Editor.Audit;
using NetQAToolkit.Editor.Audit.Core;
using NetQAToolkit.Editor.Export;
using NetQAToolkit.Simulation.Components;
using NetQAToolkit.Simulation.Core;
using NetQAToolkit.Simulation.Export;
using NetQAToolkit.Simulation.Proxy;
using NetQAToolkit.Simulation.Telemetry;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace NetQAToolkit.Editor.UI
{
    /// <summary>
    /// Unified 6-tab Unity 6 UI Toolkit workbench combining Static Multiplayer Auditing,
    /// Audit Rule Configuration, Localhost Network Simulation, Live Painter2D Telemetry Inspection,
    /// Chaos Timeline Execution, and Combined QA Report Exporting.
    /// </summary>
    public sealed class NetQAWorkbenchWindow : EditorWindow
    {
        private const string WorkbenchMenuPath = "Tools/HaruChanZ64/Networking/NetQAToolkit/NetQA Workbench";

        private int _activeTab;
        private Button[] _tabButtons;
        private ScrollView _body;
        private Label _statusLabel;
        private Label _proxyPill;
        private Button _headerProxyButton;

        // Static Audit state
        private readonly AuditOptions _auditOptions = new AuditOptions();
        private List<INetAuditRule> _allRules = new List<INetAuditRule>();
        private AuditReport _auditReport;
        private AuditIssue _selectedIssue;
        private string _searchQuery = string.Empty;
        private bool _showErrors = true;
        private bool _showWarnings = true;
        private bool _showInfo = true;
        private string _frameworkFilter = "All";

        // Audit tab dynamic containers
        private VisualElement _auditKpiRow;
        private VisualElement _auditListContainer;
        private VisualElement _auditDetailContainer;

        // Simulation state
        private ProxyProtocol _protocol = ProxyProtocol.Udp;
        private int _listenPort = 7778;
        private string _targetHost = "127.0.0.1";
        private int _targetPort = 7777;
        private float _budgetKBps = 64f;
        private NetworkImpairmentSettings _simSettings = NetworkImpairmentSettings.GoodWifi;
        private NetworkImpairmentProfile _profileAsset;

        private UdpImpairmentProxy _editorUdpProxy;
        private TcpImpairmentProxy _editorTcpProxy;
        private NetTelemetryCollector _editorTelemetry;
        private ChaosTimeline _chaosTimeline;

        private double _lastEditorTickTime;
        private double _sampleAccumulator;
        private double _uiRefreshAccumulator;
        private double _blackoutPulseRemaining;
        private bool _prePulseBlackout;

        private readonly List<TelemetrySample> _samplesBuffer = new List<TelemetrySample>(300);
        private readonly List<ChannelTrafficStat> _channelsBuffer = new List<ChannelTrafficStat>(32);

        // Live Inspector dynamic handles
        private Label _kpiOutVal;
        private Label _kpiInVal;
        private Label _kpiLatencyVal;
        private Label _kpiDropsVal;
        private Label _kpiMtuVal;
        private Label _kpiBudgetVal;
        private NetTelemetryGraphElement _bandwidthGraph;
        private NetTelemetryGraphElement _latencyGraph;
        private VisualElement _channelsContainer;

        // Chaos Timeline dynamic handles
        private ProgressBar _chaosProgressBar;
        private Label _chaosTimerLabel;
        private Button _chaosRunButton;
        private int _lastRenderedChaosPhaseIndex = -2;
        private bool _lastRenderedChaosRunning;

        /// <summary>
        /// Opens or focuses the unified NetQAToolkit Workbench window.
        /// </summary>
        [MenuItem(WorkbenchMenuPath, false, 140)]
        public static void ShowWindow()
        {
            var window = GetWindow<NetQAWorkbenchWindow>("NetQAToolkit");
            window.minSize = new Vector2(480f, 400f);
            window.Show();
        }

        /// <summary>
        /// Opens the NetQA Workbench, loads <paramref name="profile"/> into the Net Simulator tab,
        /// and pushes the updated settings to any active proxy.
        /// </summary>
        public static void LoadProfileIntoWorkbench(NetworkImpairmentProfile profile)
        {
            if (profile == null) return;
            var window = GetWindow<NetQAWorkbenchWindow>("NetQAToolkit");
            window._profileAsset = profile;
            window.ApplySimSettings(profile.settings);
            window.SetStatus($"Loaded impairment profile '{profile.name}' into Net Simulator.");
            if (window._tabButtons != null)
            {
                window.SelectTab(2);
            }
            window.Focus();
        }

        private bool HasRuntimeSession => Application.isPlaying && NetSimSession.Active != null;

        private NetTelemetryCollector ActiveTelemetry =>
            HasRuntimeSession ? NetSimSession.Active.Telemetry : _editorTelemetry;

        private ChaosTimeline ActiveChaosTimeline
        {
            get
            {
                if (HasRuntimeSession)
                {
                    if (NetSimSession.Active.chaosTimeline == null)
                    {
                        NetSimSession.Active.chaosTimeline = ChaosTimeline.CreateDefaultDemoTimeline();
                    }
                    return NetSimSession.Active.chaosTimeline;
                }

                if (_chaosTimeline == null)
                {
                    _chaosTimeline = ChaosTimeline.CreateDefaultDemoTimeline();
                }
                return _chaosTimeline;
            }
        }

        private bool IsAnyProxyRunning =>
            HasRuntimeSession
                ? NetSimSession.Active.IsProxyRunning
                : (_editorUdpProxy != null && _editorUdpProxy.IsRunning) ||
                  (_editorTcpProxy != null && _editorTcpProxy.IsRunning);

        private void OnEnable()
        {
            _allRules = NetAuditScanner.DiscoverAllRules();
            if (_editorTelemetry == null)
            {
                _editorTelemetry = new NetTelemetryCollector(300) { BandwidthBudgetKBps = _budgetKBps };
            }

            if (_chaosTimeline == null)
            {
                _chaosTimeline = ChaosTimeline.CreateDefaultDemoTimeline();
            }

            _lastEditorTickTime = EditorApplication.timeSinceStartup;
            EditorApplication.update += OnEditorUpdate;
            AssemblyReloadEvents.beforeAssemblyReload += StopEditorProxy;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
            AssemblyReloadEvents.beforeAssemblyReload -= StopEditorProxy;
            StopEditorProxy();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            rootVisualElement.AddToClassList("nqa-root");
            AttachStyles(rootVisualElement);

            BuildHeader();
            BuildTabs();

            _body = new ScrollView(ScrollViewMode.Vertical);
            _body.AddToClassList("nqa-body");
            rootVisualElement.Add(_body);

            _statusLabel = new Label("Ready. Run a Static Audit or start the localhost UDP/TCP Net Simulator.");
            _statusLabel.AddToClassList("nqa-status");
            rootVisualElement.Add(_statusLabel);

            UpdateHeaderStatus();
            SelectTab(_activeTab);
        }

        private void BuildHeader()
        {
            var header = new VisualElement();
            header.AddToClassList("nqa-header");

            var left = new VisualElement();
            left.AddToClassList("nqa-header-left");

            var title = new Label("NetQAToolkit — Multiplayer Audit & Network Simulation Workbench");
            title.AddToClassList("nqa-title");
            left.Add(title);

            _proxyPill = new Label("PROXY STOPPED");
            _proxyPill.AddToClassList("nqa-pill");
            _proxyPill.AddToClassList("nqa-pill--idle");
            left.Add(_proxyPill);

            var actions = new VisualElement();
            actions.AddToClassList("nqa-header-actions");

            var auditBtn = new Button(() =>
            {
                RunAuditScan();
                if (_activeTab != 0) SelectTab(0);
            }) { text = "Run Audit" };
            auditBtn.AddToClassList("nqa-btn-accent");
            actions.Add(auditBtn);

            actions.Add(new Button(() => TriggerBlackoutPulse(3f)) { text = "3s Blackout" });

            _headerProxyButton = new Button(() =>
            {
                if (IsAnyProxyRunning) StopActiveProxy();
                else StartActiveProxy();
                UpdateHeaderStatus();
                if (_activeTab == 2) SelectTab(2);
            }) { text = "Start Proxy" };
            actions.Add(_headerProxyButton);

            header.Add(left);
            header.Add(actions);
            rootVisualElement.Add(header);
        }

        private void BuildTabs()
        {
            var tabs = new VisualElement();
            tabs.AddToClassList("nqa-tabs");

            _tabButtons = new[]
            {
                CreateTabButton("Static Audit", 0),
                CreateTabButton("Audit Rules", 1),
                CreateTabButton("Net Simulator", 2),
                CreateTabButton("Live Inspector", 3),
                CreateTabButton("Chaos Timeline", 4),
                CreateTabButton("QA Export", 5)
            };

            tabs.Add(CreateTabGroup("AUDIT", _tabButtons[0], _tabButtons[1]));
            tabs.Add(CreateTabGroup("SIMULATION", _tabButtons[2], _tabButtons[3], _tabButtons[4]));
            tabs.Add(CreateTabGroup("REPORTS", _tabButtons[5]));

            rootVisualElement.Add(tabs);
        }

        private static VisualElement CreateTabGroup(string groupLabel, params Button[] buttons)
        {
            var group = new VisualElement();
            group.AddToClassList("nqa-tab-group");
            var lbl = new Label(groupLabel);
            lbl.AddToClassList("nqa-tab-group-label");
            group.Add(lbl);
            for (int i = 0; i < buttons.Length; i++)
            {
                group.Add(buttons[i]);
            }
            return group;
        }

        private Button CreateTabButton(string label, int index)
        {
            var btn = new Button(() => SelectTab(index)) { text = label };
            btn.AddToClassList("nqa-tab-btn");
            return btn;
        }

        private void SelectTab(int index)
        {
            _activeTab = Mathf.Clamp(index, 0, _tabButtons.Length - 1);
            for (int i = 0; i < _tabButtons.Length; i++)
            {
                _tabButtons[i].EnableInClassList("nqa-tab-btn--active", i == _activeTab);
            }

            // Clear live dynamic references
            _kpiOutVal = null;
            _kpiInVal = null;
            _kpiLatencyVal = null;
            _kpiDropsVal = null;
            _kpiMtuVal = null;
            _kpiBudgetVal = null;
            _bandwidthGraph = null;
            _latencyGraph = null;
            _channelsContainer = null;
            _chaosProgressBar = null;
            _chaosTimerLabel = null;
            _chaosRunButton = null;

            _body.Clear();
            switch (_activeTab)
            {
                case 0: BuildStaticAuditTab(); break;
                case 1: BuildAuditRulesTab(); break;
                case 2: BuildNetSimulatorTab(); break;
                case 3: BuildLiveInspectorTab(); break;
                case 4: BuildChaosTimelineTab(); break;
                case 5: BuildExportTab(); break;
            }
        }

        // ------------------------------------------------------------------
        // TAB 0: STATIC AUDIT
        // ------------------------------------------------------------------
        private void BuildStaticAuditTab()
        {
            var ctrlCard = new VisualElement();
            ctrlCard.AddToClassList("nqa-card");
            ctrlCard.Add(MakeSectionTitle("Static Multiplayer Scene & Prefab Audit"));

            var row1 = new VisualElement();
            row1.AddToClassList("nqa-row");

            var scopeField = new EnumField("Scan Scope", _auditOptions.scope);
            scopeField.style.minWidth = 210f;
            scopeField.style.flexGrow = 1f;
            scopeField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is AuditScanScope s) _auditOptions.scope = s;
            });
            row1.Add(scopeField);

            var runBtn = new Button(RunAuditScan) { text = "Run Audit" };
            runBtn.AddToClassList("nqa-btn-accent");
            row1.Add(runBtn);
            ctrlCard.Add(row1);

            var row2 = new VisualElement();
            row2.AddToClassList("nqa-row");

            var searchField = new TextField("Search") { value = _searchQuery };
            searchField.style.flexGrow = 2f;
            searchField.style.minWidth = 180f;
            searchField.RegisterValueChangedCallback(evt =>
            {
                _searchQuery = evt.newValue ?? string.Empty;
                RenderAuditResults();
            });
            row2.Add(searchField);

            var fwChoices = new List<string> { "All", "NGO", "Mirror", "FishNet", "Custom", "Unknown" };
            int fwIndex = Mathf.Max(0, fwChoices.IndexOf(_frameworkFilter));
            var fwDropdown = new DropdownField("Framework", fwChoices, fwIndex);
            fwDropdown.style.minWidth = 170f;
            fwDropdown.style.flexGrow = 1f;
            fwDropdown.RegisterValueChangedCallback(evt =>
            {
                _frameworkFilter = evt.newValue;
                RenderAuditResults();
            });
            row2.Add(fwDropdown);
            ctrlCard.Add(row2);

            var row3 = new VisualElement();
            row3.AddToClassList("nqa-row");

            var errToggle = new Toggle("Errors") { value = _showErrors };
            errToggle.RegisterValueChangedCallback(evt => { _showErrors = evt.newValue; RenderAuditResults(); });
            var warnToggle = new Toggle("Warnings") { value = _showWarnings };
            warnToggle.RegisterValueChangedCallback(evt => { _showWarnings = evt.newValue; RenderAuditResults(); });
            var infoToggle = new Toggle("Info") { value = _showInfo };
            infoToggle.RegisterValueChangedCallback(evt => { _showInfo = evt.newValue; RenderAuditResults(); });

            row3.Add(errToggle);
            row3.Add(warnToggle);
            row3.Add(infoToggle);
            ctrlCard.Add(row3);

            _body.Add(ctrlCard);

            _auditKpiRow = new VisualElement();
            _auditKpiRow.AddToClassList("nqa-kpi-row");
            _body.Add(_auditKpiRow);

            var split = new VisualElement();
            split.AddToClassList("nqa-split");

            _auditListContainer = new VisualElement();
            _auditListContainer.AddToClassList("nqa-split-left");

            _auditDetailContainer = new VisualElement();
            _auditDetailContainer.AddToClassList("nqa-split-right");
            _auditDetailContainer.AddToClassList("nqa-card");

            split.Add(_auditListContainer);
            split.Add(_auditDetailContainer);
            _body.Add(split);

            RenderAuditResults();
        }

        private void RenderAuditResults()
        {
            if (_auditKpiRow == null || _auditListContainer == null || _auditDetailContainer == null) return;

            _auditKpiRow.Clear();
            _auditListContainer.Clear();
            _auditDetailContainer.Clear();

            if (_auditReport == null)
            {
                var hintCard = new VisualElement();
                hintCard.AddToClassList("nqa-card");
                var hint = new Label("Click 'Run Audit' to scan open scenes or project prefabs for NGO, Mirror, FishNet, or custom [NetAuditTracked] multiplayer misconfigurations.");
                hint.AddToClassList("nqa-muted");
                hintCard.Add(hint);
                _auditListContainer.Add(hintCard);

                var detailHint = new Label("Select an audit finding to inspect diagnostics, recommendations, suppression attributes, and one-click Quick Fixes.");
                detailHint.AddToClassList("nqa-muted");
                _auditDetailContainer.Add(detailHint);
                return;
            }

            AddKpi(_auditKpiRow, "Readiness Score", $"{_auditReport.readinessScore} / 100");
            AddKpi(_auditKpiRow, "Errors", _auditReport.errorCount.ToString());
            AddKpi(_auditKpiRow, "Warnings", _auditReport.warningCount.ToString());
            AddKpi(_auditKpiRow, "Info", _auditReport.infoCount.ToString());
            AddKpi(_auditKpiRow, "NetObjects / Behaviours", $"{_auditReport.scannedNetworkObjects} / {_auditReport.scannedNetworkBehaviours}");
            AddKpi(_auditKpiRow, "Prefabs Scanned", _auditReport.scannedPrefabs.ToString());

            int visibleCount = 0;
            for (int i = 0; i < _auditReport.issues.Count; i++)
            {
                var issue = _auditReport.issues[i];
                if (!PassesAuditFilter(issue)) continue;
                visibleCount++;

                var rowCard = new VisualElement();
                rowCard.AddToClassList("nqa-issue-item");
                switch (issue.severity)
                {
                    case AuditSeverity.Error: rowCard.AddToClassList("nqa-issue-item--error"); break;
                    case AuditSeverity.Warning: rowCard.AddToClassList("nqa-issue-item--warning"); break;
                    default: rowCard.AddToClassList("nqa-issue-item--info"); break;
                }

                if (ReferenceEquals(_selectedIssue, issue))
                {
                    rowCard.AddToClassList("nqa-issue-item--selected");
                }

                var topRow = new VisualElement();
                topRow.AddToClassList("nqa-row");
                topRow.style.marginBottom = 2f;

                var titleLbl = new Label($"[{issue.ruleId}] {issue.title}");
                titleLbl.AddToClassList("nqa-mono");
                titleLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
                titleLbl.style.flexGrow = 1f;
                topRow.Add(titleLbl);

                var capturedIssue = issue;
                if (issue.HasQuickFix)
                {
                    var fixBtn = new Button(() =>
                    {
                        capturedIssue.quickFixAction.Invoke();
                        RunAuditScan();
                    }) { text = "Quick Fix" };
                    fixBtn.AddToClassList("nqa-btn-accent");
                    topRow.Add(fixBtn);
                }

                var inspectBtn = new Button(() =>
                {
                    _selectedIssue = capturedIssue;
                    if (capturedIssue.targetObject != null)
                    {
                        EditorGUIUtility.PingObject(capturedIssue.targetObject);
                    }
                    RenderAuditResults();
                }) { text = "Inspect" };
                topRow.Add(inspectBtn);

                rowCard.Add(topRow);

                string target = !string.IsNullOrEmpty(issue.objectPath) ? issue.objectPath : issue.assetPath;
                var metaLbl = new Label($"{issue.severity} · {issue.category} · {issue.framework} · {target}");
                metaLbl.AddToClassList("nqa-muted");
                rowCard.Add(metaLbl);

                _auditListContainer.Add(rowCard);
            }

            if (visibleCount == 0)
            {
                var okCard = new VisualElement();
                okCard.AddToClassList("nqa-card");
                var okLbl = new Label(_auditReport.issues.Count == 0
                    ? "All enabled multiplayer audit checks passed with zero issues."
                    : "No issues match the current filters.");
                okLbl.AddToClassList("nqa-mono");
                okCard.Add(okLbl);
                _auditListContainer.Add(okCard);
            }

            RenderAuditDetailPane();
        }

        private void RenderAuditDetailPane()
        {
            _auditDetailContainer.Clear();
            _auditDetailContainer.Add(MakeSectionTitle("Finding Details"));

            if (_selectedIssue == null)
            {
                var hint = new Label("Click 'Inspect' on any issue to view diagnostics, remediation guidance, and Quick Fixes.");
                hint.AddToClassList("nqa-muted");
                _auditDetailContainer.Add(hint);
                return;
            }

            var headerLbl = new Label($"{_selectedIssue.severity.ToString().ToUpperInvariant()} · {_selectedIssue.ruleId} · {_selectedIssue.category}");
            headerLbl.AddToClassList("nqa-mono");
            headerLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
            _auditDetailContainer.Add(headerLbl);

            var titleLbl = new Label(_selectedIssue.title);
            titleLbl.AddToClassList("nqa-section-title");
            titleLbl.style.marginTop = 4f;
            _auditDetailContainer.Add(titleLbl);

            var msgLbl = new Label(_selectedIssue.message);
            msgLbl.AddToClassList("nqa-mono");
            msgLbl.style.marginBottom = 8f;
            _auditDetailContainer.Add(msgLbl);

            _auditDetailContainer.Add(MakeSectionTitle("Recommended Fix"));
            var recLbl = new Label(_selectedIssue.recommendation);
            recLbl.AddToClassList("nqa-muted");
            recLbl.style.marginBottom = 8f;
            _auditDetailContainer.Add(recLbl);

            _auditDetailContainer.Add(MakeSectionTitle("Metadata"));
            AddMetaLine(_auditDetailContainer, "Framework", _selectedIssue.framework.ToString());
            AddMetaLine(_auditDetailContainer, "Component", _selectedIssue.componentTypeName ?? "-");
            if (!string.IsNullOrEmpty(_selectedIssue.memberName)) AddMetaLine(_auditDetailContainer, "Member", _selectedIssue.memberName);
            if (!string.IsNullOrEmpty(_selectedIssue.objectPath)) AddMetaLine(_auditDetailContainer, "Hierarchy", _selectedIssue.objectPath);
            if (!string.IsNullOrEmpty(_selectedIssue.assetPath)) AddMetaLine(_auditDetailContainer, "Asset", _selectedIssue.assetPath);

            var btnRow = new VisualElement();
            btnRow.AddToClassList("nqa-row");
            btnRow.style.marginTop = 8f;

            var pingBtn = new Button(() =>
            {
                if (_selectedIssue.targetObject != null)
                {
                    Selection.activeObject = _selectedIssue.targetObject;
                    EditorGUIUtility.PingObject(_selectedIssue.targetObject);
                }
            }) { text = "Ping & Select Target" };
            pingBtn.SetEnabled(_selectedIssue.targetObject != null);
            btnRow.Add(pingBtn);

            var suppressBtn = new Button(() =>
            {
                string snippet = $"[NetQAToolkit.Attributes.NetAuditIgnore(\"{_selectedIssue.ruleId}\", \"Intentional: explain why\")]";
                EditorGUIUtility.systemCopyBuffer = snippet;
                SetStatus($"Copied suppression attribute for {_selectedIssue.ruleId} to clipboard.");
            }) { text = "Copy [NetAuditIgnore]" };
            btnRow.Add(suppressBtn);

            if (_selectedIssue.HasQuickFix)
            {
                var captured = _selectedIssue;
                var quickFixBtn = new Button(() =>
                {
                    captured.quickFixAction.Invoke();
                    RunAuditScan();
                }) { text = $"Quick Fix: {_selectedIssue.quickFixLabel}" };
                quickFixBtn.AddToClassList("nqa-btn-accent");
                btnRow.Add(quickFixBtn);
            }

            _auditDetailContainer.Add(btnRow);
        }

        // ------------------------------------------------------------------
        // TAB 1: AUDIT RULES & SETTINGS
        // ------------------------------------------------------------------
        private void BuildAuditRulesTab()
        {
            var settingsCard = new VisualElement();
            settingsCard.AddToClassList("nqa-card");
            settingsCard.Add(MakeSectionTitle("Thresholds, Hierarchy Overlay & Build Guard"));

            var maxSyncSlider = new SliderInt("Max Sync Fields / Behaviour (NA006)", 4, 40)
            {
                value = _auditOptions.maxSyncFieldsPerBehaviour,
                showInputField = true
            };
            maxSyncSlider.RegisterValueChangedCallback(evt => _auditOptions.maxSyncFieldsPerBehaviour = evt.newValue);
            settingsCard.Add(maxSyncSlider);

            var includePkgToggle = new Toggle("Include Packages in Prefab Scans")
            {
                value = _auditOptions.includeSamplesAndPackages
            };
            includePkgToggle.RegisterValueChangedCallback(evt => _auditOptions.includeSamplesAndPackages = evt.newValue);
            settingsCard.Add(includePkgToggle);

            var badgesToggle = new Toggle("Show Hierarchy NET/ERR/WARN Badges")
            {
                value = NetAuditHierarchyOverlay.IsEnabled
            };
            badgesToggle.RegisterValueChangedCallback(evt =>
            {
                NetAuditHierarchyOverlay.IsEnabled = evt.newValue;
                SetStatus(evt.newValue ? "Hierarchy badges enabled." : "Hierarchy badges hidden.");
            });
            settingsCard.Add(badgesToggle);

            var preBuildToggle = new Toggle("Run Pre-Build Full-Project Audit")
            {
                value = NetAuditBuildGuard.Enabled
            };
            var failBuildToggle = new Toggle("Fail Build on Error-Severity Findings")
            {
                value = NetAuditBuildGuard.FailBuildOnErrors
            };
            failBuildToggle.SetEnabled(NetAuditBuildGuard.Enabled);

            preBuildToggle.RegisterValueChangedCallback(evt =>
            {
                NetAuditBuildGuard.Enabled = evt.newValue;
                failBuildToggle.SetEnabled(evt.newValue);
            });
            failBuildToggle.RegisterValueChangedCallback(evt => NetAuditBuildGuard.FailBuildOnErrors = evt.newValue);

            settingsCard.Add(preBuildToggle);
            settingsCard.Add(failBuildToggle);
            _body.Add(settingsCard);

            _allRules = NetAuditScanner.DiscoverAllRules();
            var rulesCard = new VisualElement();
            rulesCard.AddToClassList("nqa-card");
            rulesCard.Add(MakeSectionTitle($"Discovered Audit Rules ({_allRules.Count})"));

            for (int i = 0; i < _allRules.Count; i++)
            {
                var rule = _allRules[i];
                var item = new VisualElement();
                item.AddToClassList("nqa-rule-item");

                var topRow = new VisualElement();
                topRow.AddToClassList("nqa-row");
                topRow.style.marginBottom = 2f;

                var toggle = new Toggle($"{rule.RuleId} — {rule.Title}")
                {
                    value = _auditOptions.IsRuleEnabled(rule.RuleId)
                };
                toggle.style.flexGrow = 1f;
                toggle.style.unityFontStyleAndWeight = FontStyle.Bold;
                string capturedId = rule.RuleId;
                toggle.RegisterValueChangedCallback(evt =>
                {
                    if (evt.newValue) _auditOptions.disabledRuleIds.Remove(capturedId);
                    else _auditOptions.disabledRuleIds.Add(capturedId);
                });
                topRow.Add(toggle);

                var tag = new Label($"{rule.Category} · {rule.DefaultSeverity}");
                tag.AddToClassList("nqa-muted");
                topRow.Add(tag);

                item.Add(topRow);

                var desc = new Label(rule.Description);
                desc.AddToClassList("nqa-muted");
                item.Add(desc);

                rulesCard.Add(item);
            }

            _body.Add(rulesCard);
        }

        // ------------------------------------------------------------------
        // TAB 2: NET SIMULATOR
        // ------------------------------------------------------------------
        private void BuildNetSimulatorTab()
        {
            NetworkImpairmentSettings active = HasRuntimeSession ? NetSimSession.Active.settings : _simSettings;

            // Route card
            var routeCard = new VisualElement();
            routeCard.AddToClassList("nqa-card");
            routeCard.Add(MakeSectionTitle(HasRuntimeSession
                ? "Local Proxy Route (Bound to Active Play Mode NetSimSession)"
                : "Local Proxy Route (Edit Mode Proxy)"));

            var routeFields = new VisualElement();
            routeFields.SetEnabled(!HasRuntimeSession && !IsAnyProxyRunning);

            var protoField = new EnumField("Protocol", _protocol);
            protoField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is ProxyProtocol p) _protocol = p;
            });
            routeFields.Add(protoField);

            var listenField = new IntegerField("Listen Port (Clients Connect Here)") { value = _listenPort };
            listenField.RegisterValueChangedCallback(evt => _listenPort = Mathf.Clamp(evt.newValue, 0, 65535));
            routeFields.Add(listenField);

            var hostField = new TextField("Target Server Host") { value = _targetHost };
            hostField.RegisterValueChangedCallback(evt => _targetHost = evt.newValue);
            routeFields.Add(hostField);

            var targetPortField = new IntegerField("Target Server Port") { value = _targetPort };
            targetPortField.RegisterValueChangedCallback(evt => _targetPort = Mathf.Clamp(evt.newValue, 1, 65535));
            routeFields.Add(targetPortField);
            routeCard.Add(routeFields);

            var budgetField = new FloatField("Bandwidth Budget Alert (KB/s)") { value = _budgetKBps };
            budgetField.RegisterValueChangedCallback(evt =>
            {
                _budgetKBps = Mathf.Max(0f, evt.newValue);
                if (HasRuntimeSession) NetSimSession.Active.bandwidthBudgetKBps = _budgetKBps;
                else if (_editorTelemetry != null) _editorTelemetry.BandwidthBudgetKBps = _budgetKBps;
            });
            routeCard.Add(budgetField);

            var proxyActionRow = new VisualElement();
            proxyActionRow.AddToClassList("nqa-row");
            proxyActionRow.style.marginTop = 4f;

            bool running = IsAnyProxyRunning;
            var startStopBtn = new Button(() =>
            {
                if (IsAnyProxyRunning) StopActiveProxy();
                else StartActiveProxy();
                UpdateHeaderStatus();
                SelectTab(2);
            }) { text = running ? "Stop Proxy" : "Start Proxy" };
            startStopBtn.AddToClassList(running ? "nqa-btn-danger" : "nqa-btn-accent");
            proxyActionRow.Add(startStopBtn);

            var pulseBtn = new Button(() =>
            {
                TriggerBlackoutPulse(3f);
                SelectTab(2);
            }) { text = "Trigger 3s Blackout Pulse" };
            proxyActionRow.Add(pulseBtn);

            var blackoutToggleBtn = new Button(() =>
            {
                var s = HasRuntimeSession ? NetSimSession.Active.settings : _simSettings;
                s.blackoutActive = !s.blackoutActive;
                if (s.blackoutActive) s.enabled = true;
                ApplySimSettings(s);
                SetStatus(s.blackoutActive ? "Total blackout enabled (100% drop / TCP stall)." : "Blackout cleared.");
                SelectTab(2);
            }) { text = active.blackoutActive ? "BLACKOUT: ON (Click to Clear)" : "Toggle Total Blackout" };
            if (active.blackoutActive) blackoutToggleBtn.AddToClassList("nqa-btn-danger");
            proxyActionRow.Add(blackoutToggleBtn);

            routeCard.Add(proxyActionRow);
            _body.Add(routeCard);

            // Presets & Profile Asset card
            var presetCard = new VisualElement();
            presetCard.AddToClassList("nqa-card");
            presetCard.Add(MakeSectionTitle("Impairment Profile & Quick Presets"));

            var profileRow = new VisualElement();
            profileRow.AddToClassList("nqa-row");
            var profileField = new ObjectField("Profile Asset")
            {
                objectType = typeof(NetworkImpairmentProfile),
                value = _profileAsset
            };
            profileField.style.flexGrow = 1f;
            profileField.style.minWidth = 200f;
            profileField.RegisterValueChangedCallback(evt => _profileAsset = evt.newValue as NetworkImpairmentProfile);
            profileRow.Add(profileField);

            profileRow.Add(new Button(() =>
            {
                if (_profileAsset == null)
                {
                    SetStatus("Assign a NetworkImpairmentProfile asset first.");
                    return;
                }
                ApplySimSettings(_profileAsset.settings);
                SetStatus($"Loaded profile '{_profileAsset.name}'.");
                SelectTab(2);
            }) { text = "Load Profile" });

            profileRow.Add(new Button(() => SaveProfileAsset(HasRuntimeSession ? NetSimSession.Active.settings : _simSettings)) { text = "Save Asset..." });
            presetCard.Add(profileRow);

            var presetsRow = new VisualElement();
            presetsRow.AddToClassList("nqa-row");
            presetsRow.Add(MakePresetButton("Ideal LAN", NetworkImpairmentSettings.IdealLan));
            presetsRow.Add(MakePresetButton("Good Wi-Fi", NetworkImpairmentSettings.GoodWifi));
            presetsRow.Add(MakePresetButton("Cafe Wi-Fi", NetworkImpairmentSettings.CafeWifi));
            presetsRow.Add(MakePresetButton("Mobile 4G", NetworkImpairmentSettings.Mobile4G));
            presetsRow.Add(MakePresetButton("Mobile 3G", NetworkImpairmentSettings.Mobile3G));
            presetsRow.Add(MakePresetButton("SEA <-> NA", NetworkImpairmentSettings.SeaToNaHighPing));
            presetsRow.Add(MakePresetButton("16 KB/s Cap", NetworkImpairmentSettings.BandwidthStarved));
            presetsRow.Add(MakePresetButton("Blackout", NetworkImpairmentSettings.TotalBlackout));
            presetCard.Add(presetsRow);
            _body.Add(presetCard);

            // Parameters card
            var paramCard = new VisualElement();
            paramCard.AddToClassList("nqa-card");
            string presetLabel = string.IsNullOrEmpty(active.presetName) ? "Custom" : active.presetName;
            paramCard.Add(MakeSectionTitle($"Impairment Parameters (Active: {presetLabel})"));

            var enabledToggle = new Toggle("Enable Simulation") { value = active.enabled };
            enabledToggle.RegisterValueChangedCallback(evt => ModifySimSettings((ref NetworkImpairmentSettings s) => s.enabled = evt.newValue, markCustom: false));
            paramCard.Add(enabledToggle);

            var blackoutToggle = new Toggle("Total Blackout (100% Drop / TCP Stall)") { value = active.blackoutActive };
            blackoutToggle.RegisterValueChangedCallback(evt =>
            {
                ModifySimSettings((ref NetworkImpairmentSettings s) => s.blackoutActive = evt.newValue, markCustom: false);
                UpdateHeaderStatus();
            });
            paramCard.Add(blackoutToggle);

            paramCard.Add(MakeFloatSlider("One-Way Latency (ms)", active.oneWayLatencyMs, 0f, 600f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.oneWayLatencyMs = v)));
            paramCard.Add(MakeFloatSlider("Jitter (ms)", active.jitterMs, 0f, 200f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.jitterMs = v)));

            var jitterDist = new EnumField("Jitter Distribution", active.jitterDistribution);
            jitterDist.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is JitterDistribution d) ModifySimSettings((ref NetworkImpairmentSettings s) => s.jitterDistribution = d);
            });
            paramCard.Add(jitterDist);

            // Loss section (rebuilds conditional sliders cleanly when Use Burst Loss toggles)
            var burstToggle = new Toggle("Use Gilbert-Elliott Burst Loss") { value = active.useBurstLoss };
            burstToggle.RegisterValueChangedCallback(evt =>
            {
                ModifySimSettings((ref NetworkImpairmentSettings s) => s.useBurstLoss = evt.newValue);
                SelectTab(2);
            });
            paramCard.Add(burstToggle);

            if (!active.useBurstLoss)
            {
                paramCard.Add(MakeFloatSlider("Random Packet Loss (%)", active.packetLossPercent, 0f, 100f,
                    v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.packetLossPercent = v)));
            }
            else
            {
                var effLabel = new Label($"Steady-State Effective Loss: {active.GetEffectiveLossPercent():F2}%");
                effLabel.AddToClassList("nqa-mono");

                paramCard.Add(MakeFloatSlider("Good -> Bad Transition (p)", active.goodToBadProbability, 0f, 1f, v =>
                {
                    ModifySimSettings((ref NetworkImpairmentSettings s) => s.goodToBadProbability = v);
                    effLabel.text = $"Steady-State Effective Loss: {(HasRuntimeSession ? NetSimSession.Active.settings : _simSettings).GetEffectiveLossPercent():F2}%";
                }));
                paramCard.Add(MakeFloatSlider("Bad -> Good Transition (r)", active.badToGoodProbability, 0f, 1f, v =>
                {
                    ModifySimSettings((ref NetworkImpairmentSettings s) => s.badToGoodProbability = v);
                    effLabel.text = $"Steady-State Effective Loss: {(HasRuntimeSession ? NetSimSession.Active.settings : _simSettings).GetEffectiveLossPercent():F2}%";
                }));
                paramCard.Add(MakeFloatSlider("Loss in Good State", active.lossInGoodState, 0f, 1f, v =>
                {
                    ModifySimSettings((ref NetworkImpairmentSettings s) => s.lossInGoodState = v);
                    effLabel.text = $"Steady-State Effective Loss: {(HasRuntimeSession ? NetSimSession.Active.settings : _simSettings).GetEffectiveLossPercent():F2}%";
                }));
                paramCard.Add(MakeFloatSlider("Loss in Bad State", active.lossInBadState, 0f, 1f, v =>
                {
                    ModifySimSettings((ref NetworkImpairmentSettings s) => s.lossInBadState = v);
                    effLabel.text = $"Steady-State Effective Loss: {(HasRuntimeSession ? NetSimSession.Active.settings : _simSettings).GetEffectiveLossPercent():F2}%";
                }));
                paramCard.Add(effLabel);
            }

            paramCard.Add(MakeFloatSlider("Reorder Chance (%)", active.reorderPercent, 0f, 50f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.reorderPercent = v)));
            paramCard.Add(MakeFloatSlider("Reorder Extra Delay (ms)", active.reorderExtraDelayMs, 0f, 250f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.reorderExtraDelayMs = v)));
            paramCard.Add(MakeFloatSlider("Duplicate Chance (%)", active.duplicatePercent, 0f, 25f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.duplicatePercent = v)));

            paramCard.Add(MakeFloatSlider("Max Bandwidth Cap (KB/s, 0=Off)", active.maxBandwidthKBps, 0f, 512f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.maxBandwidthKBps = v)));

            var overflowField = new EnumField("Overflow Policy", active.overflowPolicy);
            overflowField.RegisterValueChangedCallback(evt =>
            {
                if (evt.newValue is BandwidthOverflowPolicy pol) ModifySimSettings((ref NetworkImpairmentSettings s) => s.overflowPolicy = pol);
            });
            paramCard.Add(overflowField);

            var mtuSlider = new SliderInt("MTU Warning Threshold (Bytes)", 256, 1500)
            {
                value = Mathf.Clamp(active.mtuWarningBytes, 256, 1500),
                showInputField = true
            };
            mtuSlider.RegisterValueChangedCallback(evt => ModifySimSettings((ref NetworkImpairmentSettings s) => s.mtuWarningBytes = evt.newValue));
            paramCard.Add(mtuSlider);

            var outToggle = new Toggle("Apply Outbound (Client -> Server)") { value = active.applyOutbound };
            outToggle.RegisterValueChangedCallback(evt => ModifySimSettings((ref NetworkImpairmentSettings s) => s.applyOutbound = evt.newValue));
            paramCard.Add(outToggle);

            var inToggle = new Toggle("Apply Inbound (Server -> Client)") { value = active.applyInbound };
            inToggle.RegisterValueChangedCallback(evt => ModifySimSettings((ref NetworkImpairmentSettings s) => s.applyInbound = evt.newValue));
            paramCard.Add(inToggle);

            paramCard.Add(MakeFloatSlider("Inbound Latency Multiplier", active.inboundLatencyMultiplier, 0f, 3f,
                v => ModifySimSettings((ref NetworkImpairmentSettings s) => s.inboundLatencyMultiplier = v)));

            _body.Add(paramCard);
        }

        private Button MakePresetButton(string label, NetworkImpairmentSettings preset)
        {
            return new Button(() =>
            {
                ApplySimSettings(preset);
                SetStatus($"Applied preset '{preset.presetName}'.");
                SelectTab(2);
            }) { text = label };
        }

        private static Slider MakeFloatSlider(string label, float value, float min, float max, Action<float> onChanged)
        {
            var slider = new Slider(label, min, max)
            {
                value = Mathf.Clamp(value, min, max),
                showInputField = true
            };
            slider.RegisterValueChangedCallback(evt => onChanged(evt.newValue));
            return slider;
        }

        private delegate void SimSettingsMutator(ref NetworkImpairmentSettings settings);

        private void ModifySimSettings(SimSettingsMutator mutator, bool markCustom = true)
        {
            var current = HasRuntimeSession ? NetSimSession.Active.settings : _simSettings;
            mutator(ref current);
            if (markCustom)
            {
                current.presetName = "Custom";
            }
            ApplySimSettings(current);
        }

        // ------------------------------------------------------------------
        // TAB 3: LIVE INSPECTOR
        // ------------------------------------------------------------------
        private void BuildLiveInspectorTab()
        {
            var ctrlCard = new VisualElement();
            ctrlCard.AddToClassList("nqa-card");
            ctrlCard.Add(MakeSectionTitle("Live Bandwidth, Latency & Packet Telemetry"));

            var row = new VisualElement();
            row.AddToClassList("nqa-row");

            var budgetField = new FloatField("Bandwidth Budget (KB/s)") { value = _budgetKBps };
            budgetField.style.flexGrow = 1f;
            budgetField.style.minWidth = 200f;
            budgetField.RegisterValueChangedCallback(evt =>
            {
                _budgetKBps = Mathf.Max(0f, evt.newValue);
                if (HasRuntimeSession) NetSimSession.Active.bandwidthBudgetKBps = _budgetKBps;
                else if (_editorTelemetry != null) _editorTelemetry.BandwidthBudgetKBps = _budgetKBps;
                RefreshLiveInspector();
            });
            row.Add(budgetField);

            row.Add(new Button(() =>
            {
                ActiveTelemetry?.Reset();
                SetStatus("Telemetry counters and graph history reset.");
                RefreshLiveInspector();
            }) { text = "Reset Stats" });

            ctrlCard.Add(row);
            _body.Add(ctrlCard);

            // Live KPI cards
            var kpiRow = new VisualElement();
            kpiRow.AddToClassList("nqa-kpi-row");
            _kpiOutVal = AddKpi(kpiRow, "Outbound", "0.00 KB/s");
            _kpiInVal = AddKpi(kpiRow, "Inbound", "0.00 KB/s");
            _kpiLatencyVal = AddKpi(kpiRow, "Avg Latency", "0.0 ms");
            _kpiDropsVal = AddKpi(kpiRow, "Drop / Dup / Reord", "0 / 0 / 0");
            _kpiMtuVal = AddKpi(kpiRow, "MTU Warnings", "0");
            _kpiBudgetVal = AddKpi(kpiRow, "Budget Status", "OK");
            _body.Add(kpiRow);

            // Painter2D Sparklines
            var graphCard = new VisualElement();
            graphCard.AddToClassList("nqa-card");
            graphCard.Add(MakeSectionTitle("Live Bandwidth Sparkline (Painter2D)"));
            _bandwidthGraph = new NetTelemetryGraphElement(NetTelemetryGraphElement.GraphMode.Bandwidth);
            graphCard.Add(_bandwidthGraph);

            graphCard.Add(MakeSectionTitle("Applied Latency & Packet Drop / Burst Timeline (Painter2D)"));
            _latencyGraph = new NetTelemetryGraphElement(NetTelemetryGraphElement.GraphMode.LatencyAndLoss);
            graphCard.Add(_latencyGraph);
            _body.Add(graphCard);

            // Per-channel traffic breakdown
            var chCard = new VisualElement();
            chCard.AddToClassList("nqa-card");
            chCard.Add(MakeSectionTitle("Per-Channel Traffic Breakdown"));
            _channelsContainer = new VisualElement();
            chCard.Add(_channelsContainer);
            _body.Add(chCard);

            RefreshLiveInspector();
        }

        private void RefreshLiveInspector()
        {
            if (_bandwidthGraph == null || _latencyGraph == null) return;

            var telemetry = ActiveTelemetry;
            if (telemetry == null) return;

            telemetry.CopyHistory(_samplesBuffer);
            _bandwidthGraph.SetData(_samplesBuffer, _budgetKBps);
            _latencyGraph.SetData(_samplesBuffer, _budgetKBps);

            if (telemetry.TryGetLatestSample(out TelemetrySample latest))
            {
                _kpiOutVal.text = $"{latest.outboundKBps:F2} KB/s ({latest.outboundPacketsPerSec:F0} pps)";
                _kpiInVal.text = $"{latest.inboundKBps:F2} KB/s ({latest.inboundPacketsPerSec:F0} pps)";
                _kpiLatencyVal.text = $"{latest.avgAppliedLatencyMs:F1} ms";
                _kpiDropsVal.text = $"{latest.droppedPackets} / {latest.duplicatedPackets} / {latest.reorderedPackets}";
                _kpiMtuVal.text = latest.mtuWarnings.ToString();
                _kpiBudgetVal.text = latest.budgetExceeded ? "EXCEEDED" : "OK";
                _kpiBudgetVal.style.color = latest.budgetExceeded
                    ? new Color(1f, 0.38f, 0.36f)
                    : new Color(0.38f, 0.88f, 0.56f);
            }
            else
            {
                _kpiOutVal.text = "0.00 KB/s";
                _kpiInVal.text = "0.00 KB/s";
                _kpiLatencyVal.text = "0.0 ms";
                _kpiDropsVal.text = "0 / 0 / 0";
                _kpiMtuVal.text = "0";
                _kpiBudgetVal.text = "IDLE";
                _kpiBudgetVal.style.color = StyleKeyword.Null;
            }

            if (_channelsContainer != null)
            {
                _channelsContainer.Clear();
                telemetry.CopyChannelsSortedByBytes(_channelsBuffer);
                if (_channelsBuffer.Count == 0)
                {
                    var empty = new Label("No channel traffic recorded yet. Start the proxy and send packets or bind an INetworkTrafficTap.");
                    empty.AddToClassList("nqa-muted");
                    _channelsContainer.Add(empty);
                }
                else
                {
                    for (int i = 0; i < _channelsBuffer.Count; i++)
                    {
                        var ch = _channelsBuffer[i];
                        var row = new VisualElement();
                        row.AddToClassList("nqa-channel-row");

                        var nameLbl = new Label(ch.channelName);
                        nameLbl.AddToClassList("nqa-mono");
                        nameLbl.style.unityFontStyleAndWeight = FontStyle.Bold;

                        var statsLbl = new Label(
                            $"Out: {ch.outboundBytes / 1024f:F2} KB ({ch.outboundPackets} pkts)  |  " +
                            $"In: {ch.inboundBytes / 1024f:F2} KB ({ch.inboundPackets} pkts)  |  Max: {ch.maxPacketBytes} B");
                        statsLbl.AddToClassList("nqa-muted");

                        row.Add(nameLbl);
                        row.Add(statsLbl);
                        _channelsContainer.Add(row);
                    }
                }
            }
        }

        // ------------------------------------------------------------------
        // TAB 4: CHAOS TIMELINE
        // ------------------------------------------------------------------
        private void BuildChaosTimelineTab()
        {
            var timeline = ActiveChaosTimeline;
            _lastRenderedChaosPhaseIndex = timeline.CurrentPhaseIndex;
            _lastRenderedChaosRunning = timeline.IsRunning;

            var ctrlCard = new VisualElement();
            ctrlCard.AddToClassList("nqa-card");
            ctrlCard.Add(MakeSectionTitle("Automated Chaos Timeline Runner"));

            var btnRow = new VisualElement();
            btnRow.AddToClassList("nqa-row");

            _chaosRunButton = new Button(() =>
            {
                if (timeline.IsRunning)
                {
                    timeline.Stop();
                    SetStatus("Chaos timeline stopped.");
                }
                else
                {
                    timeline.Start();
                    if (timeline.CurrentPhase != null)
                    {
                        ApplySimSettings(timeline.CurrentPhase.settings);
                    }
                    SetStatus("Chaos timeline started.");
                }
                SelectTab(4);
            }) { text = timeline.IsRunning ? "Stop Timeline" : "Start Timeline" };
            _chaosRunButton.AddToClassList(timeline.IsRunning ? "nqa-btn-danger" : "nqa-btn-accent");
            btnRow.Add(_chaosRunButton);

            btnRow.Add(new Button(() =>
            {
                timeline.Reset();
                SetStatus("Chaos timeline reset.");
                SelectTab(4);
            }) { text = "Reset" });

            btnRow.Add(new Button(() =>
            {
                var demo = ChaosTimeline.CreateDefaultDemoTimeline();
                timeline.Stop();
                timeline.phases = demo.phases;
                timeline.loop = true;
                SetStatus("Loaded default 4-phase chaos demo timeline.");
                SelectTab(4);
            }) { text = "Load Default Demo" });

            btnRow.Add(new Button(() =>
            {
                timeline.phases.Add(new ChaosPhase
                {
                    phaseName = $"Phase {timeline.phases.Count + 1}",
                    durationSeconds = 5f,
                    settings = NetworkImpairmentSettings.GoodWifi
                });
                SelectTab(4);
            }) { text = "+ Add Phase" });

            ctrlCard.Add(btnRow);

            var loopToggle = new Toggle("Loop Timeline") { value = timeline.loop };
            loopToggle.RegisterValueChangedCallback(evt => timeline.loop = evt.newValue);
            ctrlCard.Add(loopToggle);

            _chaosProgressBar = new ProgressBar
            {
                lowValue = 0f,
                highValue = 1f,
                value = 0f,
                title = "Idle"
            };
            _chaosProgressBar.style.marginTop = 6f;
            ctrlCard.Add(_chaosProgressBar);

            _chaosTimerLabel = new Label("Total Elapsed: 0.0s");
            _chaosTimerLabel.AddToClassList("nqa-muted");
            _chaosTimerLabel.style.marginTop = 4f;
            ctrlCard.Add(_chaosTimerLabel);

            _body.Add(ctrlCard);

            // Phase list
            var phasesCard = new VisualElement();
            phasesCard.AddToClassList("nqa-card");
            phasesCard.Add(MakeSectionTitle($"Timeline Phases ({timeline.phases.Count})"));

            for (int i = 0; i < timeline.phases.Count; i++)
            {
                int index = i;
                var phase = timeline.phases[i];
                bool isCurrent = timeline.IsRunning && timeline.CurrentPhaseIndex == i;

                var pCard = new VisualElement();
                pCard.AddToClassList("nqa-phase-card");
                if (isCurrent) pCard.AddToClassList("nqa-phase-card--active");

                var topRow = new VisualElement();
                topRow.AddToClassList("nqa-row");

                var nameField = new TextField($"Phase {i + 1} Name") { value = phase.phaseName };
                nameField.style.flexGrow = 1f;
                nameField.style.minWidth = 180f;
                nameField.RegisterValueChangedCallback(evt => phase.phaseName = evt.newValue);
                topRow.Add(nameField);

                var removeBtn = new Button(() =>
                {
                    if (index >= 0 && index < timeline.phases.Count)
                    {
                        timeline.phases.RemoveAt(index);
                        SelectTab(4);
                    }
                }) { text = "Remove" };
                topRow.Add(removeBtn);
                pCard.Add(topRow);

                var durField = new FloatField("Duration (s)") { value = phase.durationSeconds };
                durField.RegisterValueChangedCallback(evt => phase.durationSeconds = Mathf.Max(0.5f, evt.newValue));
                pCard.Add(durField);

                var latSlider = MakeFloatSlider("One-Way Latency (ms)", phase.settings.oneWayLatencyMs, 0f, 500f,
                    v => phase.settings.oneWayLatencyMs = v);
                pCard.Add(latSlider);

                var lossSlider = MakeFloatSlider("Packet Loss (%)", phase.settings.packetLossPercent, 0f, 100f,
                    v =>
                    {
                        phase.settings.packetLossPercent = v;
                        phase.settings.useBurstLoss = false;
                    });
                pCard.Add(lossSlider);

                var boToggle = new Toggle("Blackout") { value = phase.settings.blackoutActive };
                boToggle.RegisterValueChangedCallback(evt => phase.settings.blackoutActive = evt.newValue);
                pCard.Add(boToggle);

                phasesCard.Add(pCard);
            }

            _body.Add(phasesCard);
            RefreshChaosProgress();
        }

        private void RefreshChaosProgress()
        {
            if (_chaosProgressBar == null || _chaosTimerLabel == null) return;
            var timeline = ActiveChaosTimeline;

            if (timeline.IsRunning && timeline.CurrentPhase != null)
            {
                float dur = Mathf.Max(0.1f, timeline.CurrentPhase.durationSeconds);
                float progress = Mathf.Clamp01(timeline.PhaseElapsedSeconds / dur);
                _chaosProgressBar.value = progress;
                _chaosProgressBar.title = $"Active [{timeline.CurrentPhaseIndex + 1}/{timeline.phases.Count}]: {timeline.CurrentPhase.phaseName} ({timeline.PhaseElapsedSeconds:F1}s / {dur:F1}s)";
                _chaosTimerLabel.text = $"Total Elapsed: {timeline.TotalElapsedSeconds:F1}s  |  Loop: {(timeline.loop ? "On" : "Off")}";
            }
            else
            {
                _chaosProgressBar.value = 0f;
                _chaosProgressBar.title = "Timeline Stopped";
                _chaosTimerLabel.text = $"Total Elapsed: {timeline.TotalElapsedSeconds:F1}s  |  {timeline.phases.Count} phase(s) configured";
            }

            if (timeline.CurrentPhaseIndex != _lastRenderedChaosPhaseIndex || timeline.IsRunning != _lastRenderedChaosRunning)
            {
                SelectTab(4);
            }
        }

        // ------------------------------------------------------------------
        // TAB 5: QA EXPORT (COMBINED + STANDALONE)
        // ------------------------------------------------------------------
        private void BuildExportTab()
        {
            // Combined NetQA Report Card
            var combinedCard = new VisualElement();
            combinedCard.AddToClassList("nqa-card");
            combinedCard.Add(MakeSectionTitle("Combined NetQA Report (Static Audit + Live Simulation + Chaos State)"));

            var readinessRow = new VisualElement();
            readinessRow.AddToClassList("nqa-kpi-row");
            AddKpi(readinessRow, "Static Audit Snapshot",
                _auditReport != null
                    ? $"Ready (Score {_auditReport.readinessScore}/100, {_auditReport.issues.Count} issues)"
                    : "Not run yet");
            AddKpi(readinessRow, "Live Simulation Telemetry",
                ActiveTelemetry != null && ActiveTelemetry.TryGetLatestSample(out _)
                    ? "Active Samples Captured"
                    : "Ready (0 samples)");
            var ct = ActiveChaosTimeline;
            AddKpi(readinessRow, "Chaos Timeline",
                ct.IsRunning && ct.CurrentPhase != null ? $"Running ({ct.CurrentPhase.phaseName})" : "Stopped");
            combinedCard.Add(readinessRow);

            var combinedBtns = new VisualElement();
            combinedBtns.AddToClassList("nqa-row");

            if (_auditReport == null)
            {
                var runFirstBtn = new Button(() =>
                {
                    RunAuditScan();
                    SelectTab(5);
                }) { text = "Run Static Audit Now" };
                combinedBtns.Add(runFirstBtn);
            }

            var copyCombinedMd = new Button(() =>
            {
                var combined = BuildCombinedReport();
                EditorGUIUtility.systemCopyBuffer = NetQACombinedExporter.ToMarkdown(combined);
                SetStatus("Copied Combined NetQA Markdown report to clipboard.");
            }) { text = "Copy Combined Markdown" };
            copyCombinedMd.AddToClassList("nqa-btn-accent");
            combinedBtns.Add(copyCombinedMd);

            combinedBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel(
                    "Export Combined NetQA Markdown",
                    Application.dataPath,
                    $"netqa_combined_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
                    "md");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetQACombinedExporter.ToMarkdown(BuildCombinedReport()));
                SetStatus($"Exported Combined NetQA Markdown to {path}");
            }) { text = "Export Combined .md..." });

            combinedBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel(
                    "Export Combined NetQA JSON",
                    Application.dataPath,
                    $"netqa_combined_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
                    "json");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetQACombinedExporter.ToJson(BuildCombinedReport(), true));
                SetStatus($"Exported Combined NetQA JSON to {path}");
            }) { text = "Export Combined .json..." });

            combinedBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel(
                    "Export Combined NetQA Bundle (.zip)",
                    Application.dataPath,
                    $"netqa_bundle_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
                    "zip");
                if (string.IsNullOrEmpty(path)) return;
                NetQACombinedExporter.WriteZipBundle(BuildCombinedReport(), path);
                SetStatus($"Exported Combined NetQA ZIP bundle to {path}");
            }) { text = "Export Combined .zip..." });

            combinedCard.Add(combinedBtns);
            _body.Add(combinedCard);

            // Standalone Static Audit Export
            var auditCard = new VisualElement();
            auditCard.AddToClassList("nqa-card");
            auditCard.Add(MakeSectionTitle("Standalone Static Audit Export"));

            var auditBtns = new VisualElement();
            auditBtns.AddToClassList("nqa-row");

            var copyAuditMd = new Button(() =>
            {
                if (_auditReport == null) return;
                EditorGUIUtility.systemCopyBuffer = NetAuditReportExporter.ToMarkdown(_auditReport);
                SetStatus("Copied Static Audit Markdown report to clipboard.");
            }) { text = "Copy Audit Markdown" };
            copyAuditMd.SetEnabled(_auditReport != null);
            auditBtns.Add(copyAuditMd);

            var exportAuditMd = new Button(() =>
            {
                if (_auditReport == null) return;
                string path = EditorUtility.SaveFilePanel("Export Static Audit Markdown", Application.dataPath, "netqa_audit_report", "md");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetAuditReportExporter.ToMarkdown(_auditReport));
                SetStatus($"Exported Static Audit Markdown to {path}");
            }) { text = "Export Audit .md..." };
            exportAuditMd.SetEnabled(_auditReport != null);
            auditBtns.Add(exportAuditMd);

            var exportAuditJson = new Button(() =>
            {
                if (_auditReport == null) return;
                string path = EditorUtility.SaveFilePanel("Export Static Audit JSON", Application.dataPath, "netqa_audit_report", "json");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetAuditReportExporter.ToJson(_auditReport, true));
                SetStatus($"Exported Static Audit JSON to {path}");
            }) { text = "Export Audit .json..." };
            exportAuditJson.SetEnabled(_auditReport != null);
            auditBtns.Add(exportAuditJson);

            auditCard.Add(auditBtns);
            _body.Add(auditCard);

            // Standalone Live Simulation Export
            var simCard = new VisualElement();
            simCard.AddToClassList("nqa-card");
            simCard.Add(MakeSectionTitle("Standalone Live Simulation Export"));

            var simBtns = new VisualElement();
            simBtns.AddToClassList("nqa-row");

            simBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel(
                    "Export Live Simulation ZIP Bundle",
                    Application.dataPath,
                    $"netqa_sim_{DateTime.UtcNow:yyyyMMdd_HHmmss}",
                    "zip");
                if (string.IsNullOrEmpty(path)) return;
                NetSimExporter.WriteZipBundle(BuildCurrentSimSummary(), path);
                SetStatus($"Exported Live Simulation ZIP bundle to {path}");
            }) { text = "Export Sim .zip..." });

            simBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel("Export Live Simulation JSON", Application.dataPath, "netqa_sim_summary", "json");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetSimExporter.ToJson(BuildCurrentSimSummary(), true));
                SetStatus($"Exported Live Simulation JSON to {path}");
            }) { text = "Export Sim .json..." });

            simBtns.Add(new Button(() =>
            {
                string path = EditorUtility.SaveFilePanel("Export Simulation Timeline CSV", Application.dataPath, "netqa_sim_timeline", "csv");
                if (string.IsNullOrEmpty(path)) return;
                File.WriteAllText(path, NetSimExporter.ToCsv(BuildCurrentSimSummary()));
                SetStatus($"Exported Simulation CSV to {path}");
            }) { text = "Export Timeline .csv..." });

            simBtns.Add(new Button(() =>
            {
                EditorGUIUtility.systemCopyBuffer = NetSimExporter.ToMarkdown(BuildCurrentSimSummary());
                SetStatus("Copied Live Simulation Markdown summary to clipboard.");
            }) { text = "Copy Sim Markdown" });

            simCard.Add(simBtns);
            _body.Add(simCard);
        }

        // ------------------------------------------------------------------
        // EDITOR UPDATE LOOP & PROXY / AUDIT OPERATIONS
        // ------------------------------------------------------------------
        private void OnEditorUpdate()
        {
            double now = EditorApplication.timeSinceStartup;
            double dt = Math.Max(0d, Math.Min(0.25d, now - _lastEditorTickTime));
            _lastEditorTickTime = now;

            if (!HasRuntimeSession)
            {
                if (_blackoutPulseRemaining > 0d)
                {
                    _blackoutPulseRemaining -= dt;
                    if (_blackoutPulseRemaining <= 0d)
                    {
                        _simSettings.blackoutActive = _prePulseBlackout;
                        PushSimSettingsToEditorProxy();
                        UpdateHeaderStatus();
                    }
                }

                if (_chaosTimeline != null && _chaosTimeline.IsRunning)
                {
                    if (_chaosTimeline.Tick((float)dt, out NetworkImpairmentSettings phaseSettings))
                    {
                        _simSettings = phaseSettings;
                        PushSimSettingsToEditorProxy();
                        UpdateHeaderStatus();
                    }
                }

                if (IsAnyProxyRunning)
                {
                    _sampleAccumulator += dt;
                    if (_sampleAccumulator >= 0.5d)
                    {
                        _editorTelemetry.BandwidthBudgetKBps = _budgetKBps;
                        _editorTelemetry.CommitWindow(_sampleAccumulator);
                        _sampleAccumulator = 0d;
                    }
                }
            }

            _uiRefreshAccumulator += dt;
            if (_uiRefreshAccumulator >= 0.25d)
            {
                _uiRefreshAccumulator = 0d;
                UpdateHeaderStatus();

                if (_activeTab == 3)
                {
                    RefreshLiveInspector();
                }
                else if (_activeTab == 4)
                {
                    RefreshChaosProgress();
                }
            }
        }

        private void RunAuditScan()
        {
            _allRules = NetAuditScanner.DiscoverAllRules();
            _auditReport = NetAuditScanner.RunAudit(_auditOptions);
            _selectedIssue = _auditReport.issues.Count > 0 ? _auditReport.issues[0] : null;
            NetAuditHierarchyOverlay.ApplyReport(_auditReport);
            SetStatus($"Audit complete: Readiness {_auditReport.readinessScore}/100 ({_auditReport.errorCount} errors, {_auditReport.warningCount} warnings, {_auditReport.infoCount} info).");
            if (_activeTab == 0)
            {
                RenderAuditResults();
            }
        }

        private bool PassesAuditFilter(AuditIssue issue)
        {
            if (issue.severity == AuditSeverity.Error && !_showErrors) return false;
            if (issue.severity == AuditSeverity.Warning && !_showWarnings) return false;
            if (issue.severity == AuditSeverity.Info && !_showInfo) return false;

            if (!string.Equals(_frameworkFilter, "All", StringComparison.Ordinal) &&
                !string.Equals(issue.framework.ToString(), _frameworkFilter, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(_searchQuery))
            {
                bool match =
                    (issue.ruleId?.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (issue.title?.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (issue.message?.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (issue.objectPath?.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                    (issue.componentTypeName?.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
                if (!match) return false;
            }

            return true;
        }

        private void ApplySimSettings(NetworkImpairmentSettings newSettings)
        {
            newSettings.Clamp();
            if (HasRuntimeSession)
            {
                NetSimSession.Active.ApplySettings(newSettings);
            }
            else
            {
                _simSettings = newSettings;
                PushSimSettingsToEditorProxy();
            }
            UpdateHeaderStatus();
        }

        private void PushSimSettingsToEditorProxy()
        {
            _simSettings.Clamp();
            _editorUdpProxy?.UpdateSettings(_simSettings);
            _editorTcpProxy?.UpdateSettings(_simSettings);
        }

        private void TriggerBlackoutPulse(float seconds)
        {
            if (HasRuntimeSession)
            {
                NetSimSession.Active.TriggerBlackoutPulse(seconds);
            }
            else
            {
                if (_blackoutPulseRemaining <= 0d)
                {
                    _prePulseBlackout = _simSettings.blackoutActive;
                }
                _blackoutPulseRemaining = seconds;
                _simSettings.enabled = true;
                _simSettings.blackoutActive = true;
                PushSimSettingsToEditorProxy();
            }

            UpdateHeaderStatus();
            SetStatus($"Triggered {seconds:F0}s blackout pulse.");
        }

        private void StartActiveProxy()
        {
            if (HasRuntimeSession)
            {
                NetSimSession.Active.StartProxy();
                SetStatus($"Started runtime proxy on port {NetSimSession.Active.ActiveListenPort}.");
                return;
            }

            StopEditorProxy();
            try
            {
                _editorTelemetry.BandwidthBudgetKBps = _budgetKBps;
                if (_protocol == ProxyProtocol.Udp)
                {
                    _editorUdpProxy = new UdpImpairmentProxy(_editorTelemetry);
                    _editorUdpProxy.OnError += msg => Debug.LogWarning($"[NetQAToolkit] {msg}");
                    _editorUdpProxy.UpdateSettings(_simSettings);
                    _editorUdpProxy.Start(_listenPort, _targetHost, _targetPort);
                    SetStatus($"UDP proxy listening on 127.0.0.1:{_editorUdpProxy.BoundListenPort} -> {_targetHost}:{_targetPort}");
                }
                else
                {
                    _editorTcpProxy = new TcpImpairmentProxy(_editorTelemetry);
                    _editorTcpProxy.OnError += msg => Debug.LogWarning($"[NetQAToolkit] {msg}");
                    _editorTcpProxy.UpdateSettings(_simSettings);
                    _editorTcpProxy.Start(_listenPort, _targetHost, _targetPort);
                    SetStatus($"TCP proxy listening on 127.0.0.1:{_editorTcpProxy.BoundListenPort} -> {_targetHost}:{_targetPort}");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Failed to start proxy: {ex.Message}");
                Debug.LogError($"[NetQAToolkit] Failed to start proxy: {ex.Message}");
            }
        }

        private void StopActiveProxy()
        {
            if (HasRuntimeSession)
            {
                NetSimSession.Active.StopProxy();
            }
            else
            {
                StopEditorProxy();
            }

            SetStatus("Proxy stopped.");
        }

        private void StopEditorProxy()
        {
            if (_editorUdpProxy != null)
            {
                _editorUdpProxy.Dispose();
                _editorUdpProxy = null;
            }

            if (_editorTcpProxy != null)
            {
                _editorTcpProxy.Dispose();
                _editorTcpProxy = null;
            }
        }

        private int GetEditorBoundPort()
        {
            if (_editorUdpProxy != null && _editorUdpProxy.IsRunning) return _editorUdpProxy.BoundListenPort;
            if (_editorTcpProxy != null && _editorTcpProxy.IsRunning) return _editorTcpProxy.BoundListenPort;
            return _listenPort;
        }

        private NetSimSessionSummary BuildCurrentSimSummary()
        {
            if (HasRuntimeSession)
            {
                return NetSimSession.Active.BuildSummary();
            }

            return _editorTelemetry.BuildSummary(
                _protocol.ToString().ToUpperInvariant(),
                GetEditorBoundPort(),
                $"{_targetHost}:{_targetPort}",
                _simSettings);
        }

        private NetQACombinedReport BuildCombinedReport()
        {
            return NetQACombinedExporter.BuildCombinedReport(
                _auditReport,
                BuildCurrentSimSummary(),
                ActiveChaosTimeline);
        }

        private void SaveProfileAsset(NetworkImpairmentSettings current)
        {
            string path = EditorUtility.SaveFilePanelInProject(
                "Save Network Impairment Profile",
                "NetQAProfile",
                "asset",
                "Choose a location inside Assets to save the NetworkImpairmentProfile.");
            if (string.IsNullOrEmpty(path)) return;

            var asset = CreateInstance<NetworkImpairmentProfile>();
            asset.settings = current;
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            _profileAsset = asset;
            EditorGUIUtility.PingObject(asset);
            SetStatus($"Saved profile asset to {path}");
            SelectTab(2);
        }

        private void UpdateHeaderStatus()
        {
            if (_proxyPill == null || _headerProxyButton == null) return;

            bool running = IsAnyProxyRunning;
            var activeSettings = HasRuntimeSession ? NetSimSession.Active.settings : _simSettings;
            bool blackout = running && activeSettings.enabled && activeSettings.blackoutActive;

            if (blackout)
            {
                _proxyPill.text = "BLACKOUT ACTIVE";
            }
            else if (HasRuntimeSession)
            {
                _proxyPill.text = running
                    ? $"RUNTIME PROXY :{NetSimSession.Active.ActiveListenPort}"
                    : "RUNTIME IDLE";
            }
            else
            {
                _proxyPill.text = running
                    ? $"EDITOR PROXY :{GetEditorBoundPort()}"
                    : "PROXY STOPPED";
            }

            _proxyPill.EnableInClassList("nqa-pill--danger", blackout);
            _proxyPill.EnableInClassList("nqa-pill--live", running && !blackout);
            _proxyPill.EnableInClassList("nqa-pill--idle", !running);

            _headerProxyButton.text = running ? "Stop Proxy" : "Start Proxy";
        }

        private void SetStatus(string message)
        {
            if (_statusLabel != null) _statusLabel.text = message;
        }

        private static Label MakeSectionTitle(string text)
        {
            var lbl = new Label(text);
            lbl.AddToClassList("nqa-section-title");
            return lbl;
        }

        private static Label AddKpi(VisualElement parent, string label, string value)
        {
            var box = new VisualElement();
            box.AddToClassList("nqa-kpi");
            var l = new Label(label);
            l.AddToClassList("nqa-kpi-label");
            var v = new Label(value);
            v.AddToClassList("nqa-kpi-value");
            box.Add(l);
            box.Add(v);
            parent.Add(box);
            return v;
        }

        private static void AddMetaLine(VisualElement parent, string key, string value)
        {
            var lbl = new Label($"{key}: {value}");
            lbl.AddToClassList("nqa-muted");
            parent.Add(lbl);
        }

        private static void AttachStyles(VisualElement target)
        {
            const string pkgPath = "Packages/com.haruchanz64.netqa-toolkit/Editor/UI/NetQAWorkbenchStyles.uss";
            var sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(pkgPath);
            if (sheet == null)
            {
                string[] guids = AssetDatabase.FindAssets("NetQAWorkbenchStyles t:StyleSheet");
                if (guids.Length > 0)
                {
                    sheet = AssetDatabase.LoadAssetAtPath<StyleSheet>(AssetDatabase.GUIDToAssetPath(guids[0]));
                }
            }
            if (sheet != null) target.styleSheets.Add(sheet);
        }
    }
}
