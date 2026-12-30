using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DeskPet;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Rendering.Masking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// P1：无内置模型 ModelHost 空态自检。
    /// 在临时空场景里组一个无 CubismModel 的宿主根（模拟 Release 无内置），
    /// 覆盖 active 空、active 失败、外部加载（常量七项基线）、SwitchToBuiltIn 回空态与清理、删除 active 回空态。
    /// 不改任何已保存场景/UI。
    /// </summary>
    public static class ModelHostEmptySelfTest
    {
        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "p1-empty-host");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);

            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            GameObject hostGo = null;
            SettingsStore.SetFilePathForTest(Path.Combine(workDir, "settings.json"));
            try
            {
                RunCases(report, workDir, ref hostGo);
            }
            catch (Exception e)
            {
                Check(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                if (hostGo != null) UnityEngine.Object.DestroyImmediate(hostGo);
                foreach (var model in UnityEngine.Object.FindObjectsOfType<CubismModel>())
                {
                    if (model != null) UnityEngine.Object.DestroyImmediate(model.gameObject);
                }

                SettingsStore.ClearFilePathForTest();
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = 0;
            report.failed = 0;
            foreach (var item in report.cases)
            {
                if (item.pass) report.passed++;
                else report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "p1-empty-host.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_P1_RESULT ok=" + (report.failed == 0)
                + " total=" + report.cases.Count
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);

            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass)
                    {
                        Debug.LogError("CI_P1_FAIL " + item.name + " detail=" + item.detail);
                    }
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunCases(Report report, string workDir, ref GameObject hostGo)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var settings = SettingsStore.Current;
            settings.activeModelId = string.Empty;

            hostGo = new GameObject("P1ModelHostRoot");
            EnsureComponents(hostGo);
            var host = hostGo.GetComponent<ModelHost>();
            var changed = 0;
            host.ModelChanged += () => changed++;

            // 1) 无内置模型：没有 CubismModel，CaptureBuiltInControllers 用常量七项返回 true
            host.EnsureBuiltInModel();
            var hasBuiltIn = host.HasBuiltInModel;
            var captured = host.CaptureBuiltInControllers();
            Check(report, "baseline.constant", !hasBuiltIn && captured && host.BuiltInModel == null,
                "hasBuiltIn=" + hasBuiltIn + " captured=" + captured);

            // 2) active 为空 → EmptyState
            changed = 0;
            var tryEmpty = host.TryLoadActive();
            var activeEmptyOk = !tryEmpty && host.CurrentModel == null && !host.IsExternalLoaded
                && host.IsEmptyState && host.CurrentDisplayName == "无模型"
                && string.IsNullOrEmpty(host.LastError) && changed == 1;
            Check(report, "active.empty", activeEmptyOk,
                "ret=" + tryEmpty + " currentNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " lastError=[" + host.LastError + "] changed=" + changed);

            // 3) active 指向不存在的包 → EmptyState(reason) + ModelChanged
            settings.activeModelId = "p1-missing-pack";
            changed = 0;
            var tryMissing = host.TryLoadActive();
            var missingReason = host.LastError;
            var activeMissingOk = !tryMissing && host.CurrentModel == null && !host.IsExternalLoaded
                && host.IsEmptyState && host.CurrentDisplayName == "无模型"
                && !string.IsNullOrEmpty(missingReason) && missingReason.Contains("p1-missing-pack")
                && string.IsNullOrEmpty(settings.activeModelId) && changed > 0;
            Check(report, "active.invalid", activeMissingOk,
                "ret=" + tryMissing + " currentNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " lastError=[" + missingReason + "] activeCleared="
                + string.IsNullOrEmpty(settings.activeModelId) + " changed=" + changed);

            // 4) LoadForTest 加载失败（目录不存在）→ EmptyState(reason)
            changed = 0;
            var missingDir = Path.Combine(workDir, "missing-dir");
            var loadMissing = host.LoadForTest(missingDir, Path.Combine(missingDir, "x.model3.json"),
                "p1-fail", "P1Fail");
            var loadMissingReason = host.LastError;
            var loadMissingOk = !loadMissing && host.CurrentModel == null
                && !host.IsExternalLoaded && host.IsEmptyState
                && host.CurrentDisplayName == "无模型"
                && !string.IsNullOrEmpty(loadMissingReason) && changed > 0;
            Check(report, "load.fail", loadMissingOk,
                "ret=" + loadMissing + " currentNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " lastError=[" + loadMissingReason + "] changed=" + changed);

            // 5) 无内置 + 外部有效包：常量基线通过七控制器校验并成功加载
            var package = ResolvePackage();
            var model3 = Directory.Exists(package)
                ? Directory.GetFiles(package, "*.model3.json", SearchOption.AllDirectories).FirstOrDefault()
                : null;
            if (string.IsNullOrEmpty(package) || string.IsNullOrEmpty(model3))
            {
                Check(report, "external.fixture", false, "missing package/model3=" + package);
                return;
            }

            var texturesBefore = Resources.FindObjectsOfTypeAll<Texture2D>().Length;
            var masksBefore = CountModelMasks();
            changed = 0;
            var loadExternal = host.LoadForTest(package, model3, "p1-external", "P1External");
            var modelAfterLoad = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
            var externalOk = loadExternal && host.CurrentModel != null && host.IsExternalLoaded
                && !host.HasBuiltInModel && host.BuiltInModel == null
                && host.CurrentId == "p1-external" && host.CurrentDisplayName == "P1External"
                && host.LastBindOk && changed == 1 && modelAfterLoad == 1;
            Check(report, "external.load", externalOk,
                "ok=" + loadExternal + " id=" + host.CurrentId
                + " display=" + host.CurrentDisplayName
                + " changed=" + changed + " cubismModels=" + modelAfterLoad);

            // 6) 无内置时 SwitchToBuiltIn → 空态 + 清理模型/纹理
            changed = 0;
            var switchEmpty = host.SwitchToBuiltIn();
            var texturesAfter = Resources.FindObjectsOfTypeAll<Texture2D>().Length;
            var masksAfter = CountModelMasks();
            var modelsAfterEmpty = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
            var switchEmptyOk = switchEmpty && host.CurrentModel == null
                && !host.IsExternalLoaded && host.IsEmptyState
                && host.CurrentId == string.Empty && host.CurrentDisplayName == "无模型"
                && string.IsNullOrEmpty(host.LastError) && changed == 1
                && modelsAfterEmpty == 0 && texturesAfter <= texturesBefore
                && masksAfter <= masksBefore;
            Check(report, "switch.builtin.empty", switchEmptyOk,
                "ret=" + switchEmpty + " modelNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " cubismModels=" + modelsAfterEmpty
                + " textures=" + texturesBefore + "->" + texturesAfter
                + " masks=" + masksBefore + "->" + masksAfter
                + " changed=" + changed);

            // 7) 空态切无效 id → 保持空态并刷新原因
            changed = 0;
            var switchInvalid = host.SwitchTo("p1-invalid-missing");
            var invalidOk = !switchInvalid && host.CurrentModel == null
                && host.IsEmptyState && host.CurrentDisplayName == "无模型"
                && !string.IsNullOrEmpty(host.LastError) && host.LastError.Contains("皮套无效")
                && changed > 0;
            Check(report, "switch.invalid.fromEmpty", invalidOk,
                "ret=" + switchInvalid + " display=" + host.CurrentDisplayName
                + " lastError=[" + host.LastError + "] changed=" + changed);

            // 8) 空态切坏包（staging 失败）→ 保持空态并刷新原因
            changed = 0;
            var switchBad = host.SwitchToForTest(Path.Combine(workDir, "bad-dir"),
                Path.Combine(workDir, "bad-dir", "x.model3.json"), "p1-bad", "P1Bad");
            var badSwitchOk = !switchBad && host.CurrentModel == null
                && host.IsEmptyState && host.CurrentDisplayName == "无模型"
                && !string.IsNullOrEmpty(host.LastError) && changed > 0;
            Check(report, "switch.loadFail.fromEmpty", badSwitchOk,
                "ret=" + switchBad + " display=" + host.CurrentDisplayName
                + " lastError=[" + host.LastError + "] changed=" + changed);

            // 9) 删除 active：宿主先 SwitchToBuiltIn（无内置→空态成功），再删目录/清 active
            var deleteId = "p1-delete-pack";
            var loadDelete = host.LoadForTest(package, model3, deleteId, "P1Delete");
            Check(report, "delete.prepareExternal", loadDelete && host.CurrentId == deleteId,
                "loaded=" + loadDelete + " currentId=" + host.CurrentId);

            var deleteRoot = Path.Combine(workDir, "delete-models");
            var deleteDir = Path.Combine(deleteRoot, deleteId);
            Directory.CreateDirectory(deleteDir);
            File.WriteAllText(Path.Combine(deleteDir, "x.model3.json"), "{}");
            ModelPackageMeta.Write(deleteDir, new PackageMeta
            {
                id = deleteId,
                displayName = "P1Delete",
                model3 = "x.model3.json",
                thumbnail = string.Empty,
                importedAt = DateTime.UtcNow.ToString("o"),
                sourceZip = "p1.zip",
                fileCount = 2,
                totalBytes = 2
            });

            settings.activeModelId = deleteId;
            SettingsStore.Save();
            var deleteLibrary = new ModelLibrary(deleteRoot, settings, () => SettingsStore.Save());
            changed = 0;
            var deleteSwitchOk = host.CurrentId == deleteId && host.SwitchToBuiltIn();
            var deleteDirectoryOk = deleteLibrary.Delete(deleteId);
            var deleteOk = deleteSwitchOk && deleteDirectoryOk
                && !Directory.Exists(deleteDir)
                && deleteLibrary.ActiveId == string.Empty
                && settings.activeModelId == string.Empty
                && host.CurrentModel == null && host.IsEmptyState
                && host.CurrentDisplayName == "无模型" && !host.IsExternalLoaded
                && string.IsNullOrEmpty(host.LastError) && changed > 0;
            Check(report, "delete.active.empty", deleteOk,
                "switchOk=" + deleteSwitchOk + " deleteOk=" + deleteDirectoryOk
                + " dirGone=" + !Directory.Exists(deleteDir)
                + " active=[" + settings.activeModelId + "]"
                + " modelNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName
                + " lastError=[" + host.LastError + "] changed=" + changed);

            // 10) 清理：外部根已全部销毁，空态再切内置仍成功
            var modelsFinal = UnityEngine.Object.FindObjectsOfType<CubismModel>().Length;
            var finalSwitch = host.SwitchToBuiltIn();
            var finalOk = modelsFinal == 0 && finalSwitch && host.CurrentModel == null
                && host.IsEmptyState && host.CurrentDisplayName == "无模型";
            Check(report, "cleanup.empty", finalOk,
                "cubismModels=" + modelsFinal + " switchOk=" + finalSwitch
                + " modelNull=" + (host.CurrentModel == null)
                + " display=" + host.CurrentDisplayName);
        }

        private static int CountModelMasks()
        {
            return Resources.FindObjectsOfTypeAll<CubismMaskTexture>()
                .Count(mask => mask != null && mask.name != "GlobalMaskTexture");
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
            if (root.GetComponent<ModelHost>() == null) root.AddComponent<ModelHost>();
        }

        private static string ResolvePackage()
        {
            var package = Environment.GetEnvironmentVariable("DESKPET_M3_MODEL");
            if (!string.IsNullOrEmpty(package)) return package;
            return Path.GetFullPath(Path.Combine(Application.dataPath, "..",
                "Logs", "ci", "m3-model", "import-3a786f7d"));
        }

        private static void Check(Report report, string name, bool ok, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = ok, detail = detail });
            Debug.Log("CI_P1_CASE " + name + " ok=" + ok + " " + detail);
        }

        [Serializable]
        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public string workDir;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
        }
    }
}
