using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet;
using DeskPet.Import;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M5-5：动作签名/门控与外部动作列表 UI 刷新依据自检。</summary>
    public static class M5UiSelfTest
    {
        private const string PrefabPath = "Assets/Live2D/Model/DaFeiYu/大肥鱼.prefab";

        [Serializable]
        private sealed class TestCase
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
        }

        [Serializable]
        private sealed class TestReport
        {
            public string startedAt;
            public string finishedAt;
            public int passed;
            public int failed;
            public List<TestCase> cases = new List<TestCase>();
        }

        private static readonly TestReport Report = new TestReport();

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.cases.Clear();

            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            var noMotion = ResolvePackage("DESKPET_M3_MODEL",
                Path.Combine(root, "Logs", "ci", "m3-model", "import-3a786f7d"));
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null || !Directory.Exists(dafeiyu) || !Directory.Exists(weian)
                || !Directory.Exists(noMotion))
            {
                AddCase("packages", "exists", "missing", false);
                Finish(outDir);
                return;
            }

            Check("ui.signatureNull", "0", SettingsPanel.ActionSignature(null));
            Check("ui.gateNoAction", "True|False",
                SettingsPanel.ShouldShowModelFeatureRow(false, "动作控制", "动作控制", true)
                + "|" + SettingsPanel.ShouldShowModelFeatureRow(true, "动作控制", "动作控制", true));
            Check("ui.gateIdleNoAction", "True|False",
                SettingsPanel.ShouldShowModelFeatureRow(false, "待机动作", "待机动作", true)
                + "|" + SettingsPanel.ShouldShowModelFeatureRow(true, "待机动作", "待机动作", true));

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var instance = UnityEngine.Object.Instantiate(prefab);
            try
            {
                EnsureComponents(instance);
                var host = instance.GetComponent<ModelHost>();
                if (host == null) host = instance.AddComponent<ModelHost>();
                host.CaptureBuiltInControllers();
                var idle = instance.GetComponent<PetIdleMotion>();
                var clipsField = typeof(PetIdleMotion).GetField("_actionClips",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var namesField = typeof(PetIdleMotion).GetField("_actionNames",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Live2D/Model/DaFeiYu/Animation/IDLE.anim");
                clipsField.SetValue(idle, new[] { clip });
                namesField.SetValue(idle, new[] { "IDLE", "内置测试" });
                Check("ui.signatureBuiltin", "2|IDLE|内置测试", SettingsPanel.ActionSignature(idle));

                var bigModel3 = Directory.GetFiles(dafeiyu, "*.model3.json",
                    SearchOption.AllDirectories).First();
                host.LoadForTest(dafeiyu, bigModel3);
                var bigSig = SettingsPanel.ActionSignature(idle);
                Check("ui.signatureExternal", "True",
                    (bigSig.StartsWith("8|IDLE|") && bigSig != "2|IDLE|内置测试").ToString());
                Check("ui.actionRowsBig", "8|IDLE|脱捕",
                    idle.ActionCount + "|" + idle.ActionNameAt(0) + "|"
                    + (idle.ActionNameAt(idle.ActionCount - 2) == "脱捕" ? "脱捕" : "?"));
                var poolNames = new List<string>();
                for (var i = 1; i < idle.ActionCount; i++) poolNames.Add(idle.ActionNameAt(i));
                Check("ui.poolBig", "7|False",
                    poolNames.Count + "|" + poolNames.Contains("IDLE"));
                host.SwitchToBuiltIn();
                Check("ui.signatureRestored", "2|IDLE|内置测试", SettingsPanel.ActionSignature(idle));

                var weianModel3 = Directory.GetFiles(weian, "*.model3.json",
                    SearchOption.AllDirectories).First();
                host.LoadForTest(weian, weianModel3);
                Check("ui.signatureVivian", "2|IDLE|Scene1", SettingsPanel.ActionSignature(idle));
                var vivPool = new List<string>();
                for (var i = 1; i < idle.ActionCount; i++) vivPool.Add(idle.ActionNameAt(i));
                Check("ui.poolVivian", "1|Scene1|False",
                    vivPool.Count + "|" + (vivPool.Count > 0 ? vivPool[0] : "?")
                    + "|" + vivPool.Contains("IDLE"));
                host.SwitchToBuiltIn();

                var noModel3 = Directory.GetFiles(noMotion, "*.model3.json",
                    SearchOption.AllDirectories).First();
                host.LoadForTest(noMotion, noModel3);
                Check("ui.signatureNoMotion", "0", SettingsPanel.ActionSignature(idle));
                host.SwitchToBuiltIn();
            }
            catch (Exception e)
            {
                AddCase("exception", "no exception", e.GetType().Name + ": " + e.Message, false);
            }
            finally
            {
                if (instance != null) UnityEngine.Object.DestroyImmediate(instance);
            }

            Finish(outDir);
        }

        private static void Finish(string outDir)
        {
            Report.finishedAt = DateTime.UtcNow.ToString("o");
            Report.passed = 0;
            Report.failed = 0;
            foreach (var item in Report.cases)
            {
                if (item.pass) Report.passed++;
                else Report.failed++;
            }
            var jsonPath = Path.Combine(outDir, "m5-ui-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_M5UI_SELFTEST json=" + jsonPath
                + " total=" + Report.cases.Count
                + " passed=" + Report.passed + " failed=" + Report.failed);
            if (Report.failed > 0)
            {
                foreach (var item in Report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M5UI_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }
            Debug.Log("CI_M5UI_RESULT ok=True");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void EnsureComponents(GameObject root)
        {
            if (root.GetComponent<ParamBridge>() == null) root.AddComponent<ParamBridge>();
            if (root.GetComponent<MouthSync>() == null) root.AddComponent<MouthSync>();
            if (root.GetComponent<PetGaze>() == null) root.AddComponent<PetGaze>();
            if (root.GetComponent<PetExpressions>() == null) root.AddComponent<PetExpressions>();
            if (root.GetComponent<PetIdleMotion>() == null) root.AddComponent<PetIdleMotion>();
            if (root.GetComponent<PetPokeFx>() == null) root.AddComponent<PetPokeFx>();
            if (root.GetComponent<PetSleep>() == null) root.AddComponent<PetSleep>();
            if (root.GetComponent<PetShadow>() == null) root.AddComponent<PetShadow>();
            if (root.GetComponent<PetFinalApply>() == null) root.AddComponent<PetFinalApply>();
            if (root.GetComponent<PetInteract>() == null) root.AddComponent<PetInteract>();
        }

        private static void Check(string name, string expected, string actual)
        {
            AddCase(name, expected, actual, expected == actual);
        }

        private static void AddCase(string name, string expected, string actual, bool pass)
        {
            Report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
