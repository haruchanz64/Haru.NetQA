using System;
using System.Linq;
using NetQAToolkit.Attributes;
using NetQAToolkit.Editor.Audit;
using NetQAToolkit.Editor.Audit.Core;
using NetQAToolkit.Editor.Audit.Rules;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;

namespace NetQAToolkit.Tests
{
    public sealed class NetAuditTests
    {
        [AttributeUsage(AttributeTargets.Method)]
        private sealed class ServerRpcAttribute : Attribute
        {
            public bool RequireOwnership { get; set; } = true;
        }

        private sealed class NetworkVariable<T>
        {
            public T Value;
        }

        [NetAuditTracked(NetAuditRole.NetworkIdentity)]
        private sealed class MockNetIdentity : MonoBehaviour { }

        [NetAuditTracked(NetAuditRole.NetworkManager)]
        private sealed class MockNetManager : MonoBehaviour { }

        [NetAuditTracked(NetAuditRole.NetworkTransform)]
        private sealed class MockNetTransform : MonoBehaviour
        {
            public bool SyncScaleX = true;
        }

        [NetAuditTracked(NetAuditRole.NetworkBehaviour)]
        private sealed class MockFaultyBehaviour : MonoBehaviour
        {
            public static int MutableStaticState;
            public NetworkVariable<int> uninitializedVar;
            public UnityEvent onTrigger = new UnityEvent();

            [ServerRpc(RequireOwnership = false)]
            public void BadRpc(Transform illegalTransformParam) { }
        }

        [NetAuditTracked(NetAuditRole.NetworkBehaviour)]
        [NetAuditIgnore("NA001", "Suppressed for test")]
        [NetAuditIgnore("NA008", "Suppressed for test")]
        private sealed class MockSuppressedBehaviour : MonoBehaviour
        {
            public static int AllowedStatic;
        }

        [Test]
        public void Scanner_DiscoversAllNineBuiltInRules()
        {
            var rules = NetAuditScanner.DiscoverAllRules();
            string[] expectedIds = { "NA001", "NA002", "NA003", "NA004", "NA005", "NA006", "NA007", "NA008", "NA009" };
            for (int i = 0; i < expectedIds.Length; i++)
            {
                Assert.IsTrue(rules.Any(r => r.RuleId == expectedIds[i]), $"Expected built-in rule {expectedIds[i]} to be discovered.");
            }
        }

        [Test]
        public void Scanner_DetectsOrphanedNestedScaleSyncRpcAndStaticStateIssues()
        {
            var root = new GameObject("RootNetObj");
            var child = new GameObject("NestedNetObj");
            var orphan = new GameObject("OrphanObj");
            var mgr1 = new GameObject("Mgr1");
            var mgr2 = new GameObject("Mgr2");

            try
            {
                root.AddComponent<MockNetIdentity>();
                var nt = root.AddComponent<MockNetTransform>();
                root.AddComponent<MockFaultyBehaviour>();

                child.transform.SetParent(root.transform);
                child.AddComponent<MockNetIdentity>();

                orphan.AddComponent<MockFaultyBehaviour>();
                mgr1.AddComponent<MockNetManager>();
                mgr2.AddComponent<MockNetManager>();

                var ctx = AuditContext.BuildFromObjects(new[] { root, orphan, mgr1, mgr2 });
                var report = NetAuditScanner.RunAudit(ctx);

                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA001" && i.objectPath == "OrphanObj"), "Expected NA001 on OrphanObj");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA002" && i.objectPath.EndsWith("NestedNetObj")), "Expected NA002 on NestedNetObj");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA004"), "Expected NA004 for duplicate NetworkManager");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA005" && i.HasQuickFix), "Expected NA005 with QuickFix");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA006" && i.memberName == "uninitializedVar"), "Expected NA006 for null NetworkVariable");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA007" && i.category == AuditCategory.Security), "Expected NA007 security warning");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA007" && i.category == AuditCategory.Serialization), "Expected NA007 serialization error");
                Assert.IsTrue(report.issues.Any(i => i.ruleId == "NA008" && i.memberName == "MutableStaticState"), "Expected NA008 static state warning");
                Assert.Less(report.readinessScore, 100);

                var na005 = report.issues.First(i => i.ruleId == "NA005");
                na005.quickFixAction.Invoke();
                Assert.IsFalse(nt.SyncScaleX);

                string md = NetAuditReportExporter.ToMarkdown(report);
                string json = NetAuditReportExporter.ToJson(report);
                Assert.That(md, Does.Contain("NA001"));
                Assert.That(json, Does.Contain("readinessScore"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(orphan);
                UnityEngine.Object.DestroyImmediate(mgr1);
                UnityEngine.Object.DestroyImmediate(mgr2);
            }
        }

        [Test]
        public void Scanner_RespectsNetAuditIgnoreAttributes()
        {
            var go = new GameObject("SuppressedObj");
            try
            {
                go.AddComponent<MockSuppressedBehaviour>();
                var ctx = AuditContext.BuildFromObjects(new[] { go });
                var report = NetAuditScanner.RunAudit(ctx, new INetAuditRule[]
                {
                    new OrphanedNetworkBehaviourRule(),
                    new MppmStaticStateRule()
                });

                Assert.AreEqual(0, report.issues.Count);
                Assert.AreEqual(100, report.readinessScore);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void BrokenUnityEventRule_DetectsAndQuickFixesBrokenListener()
        {
            var go = new GameObject("EventObj");
            try
            {
                go.AddComponent<MockNetIdentity>();
                var behav = go.AddComponent<MockFaultyBehaviour>();

                var so = new SerializedObject(behav);
                var calls = so.FindProperty("onTrigger.m_PersistentCalls.m_Calls");
                calls.arraySize = 1;
                var elem = calls.GetArrayElementAtIndex(0);
                elem.FindPropertyRelative("m_Target").objectReferenceValue = null;
                elem.FindPropertyRelative("m_MethodName").stringValue = string.Empty;
                so.ApplyModifiedPropertiesWithoutUndo();

                var ctx = AuditContext.BuildFromObjects(new[] { go });
                var report = NetAuditScanner.RunAudit(ctx, new INetAuditRule[] { new BrokenNetworkUnityEventRule() });

                Assert.AreEqual(1, report.issues.Count);
                Assert.AreEqual("NA009", report.issues[0].ruleId);
                Assert.IsTrue(report.issues[0].HasQuickFix);

                report.issues[0].quickFixAction.Invoke();

                var verifyReport = NetAuditScanner.RunAudit(ctx, new INetAuditRule[] { new BrokenNetworkUnityEventRule() });
                Assert.AreEqual(0, verifyReport.issues.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
