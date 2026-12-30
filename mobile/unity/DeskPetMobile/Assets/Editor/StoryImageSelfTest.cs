using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using DeskPet.Story;

namespace DeskPet.EditorTools
{
    /// <summary>剧情 v2 阶段2 图片库纯逻辑/存储回归（临时图片全部在 Logs/ci 下，测试结束清理）。</summary>
    public static class StoryImageSelfTest
    {
        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public bool pass;
            public string detail;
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

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "story-image-selftest");
            if (Directory.Exists(workDir)) Directory.Delete(workDir, true);
            Directory.CreateDirectory(workDir);
            var report = new Report { startedAt = DateTime.UtcNow.ToString("o"), workDir = workDir };
            var srcDir = Path.Combine(workDir, "sources");
            Directory.CreateDirectory(srcDir);
            try
            {
                StoryStorage.SetDataRootForTest(Path.Combine(workDir, "story"));
                StoryProgressStore.SetFilePathForTest(Path.Combine(workDir, "progress.json"));
                StoryImageLibrary.SetRootForTest(Path.Combine(workDir, "story-img"));

                RunNameCases(report, workDir, srcDir);
                RunImportCases(report, workDir, srcDir);
                RunRenameSyncCases(report, workDir, srcDir);
                RunDeleteCases(report, workDir, srcDir);
                RunIndexRecoveryCases(report, workDir, srcDir);
                RunLimitAndCacheCases(report, workDir, srcDir);
                RunRemainingP2Cases(report, workDir, srcDir);
            }
            catch (Exception e)
            {
                Add(report, "exception", false, e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
            }
            finally
            {
                StoryImageLibrary.ResetRootForTest();
                StoryImageLibrary.ClearCaches();
                StoryStorage.ResetDataRootForTest();
                StoryStorage.ResetTestHooks();
                StoryProgressStore.ResetFilePathForTest();
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.total = report.cases.Count;
            report.passed = report.cases.Count(c => c.pass);
            report.failed = report.cases.Count(c => !c.pass);
            var jsonPath = Path.Combine(outDir, "story-image-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_STORY_IMAGE_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total + " passed=" + report.passed
                + " failed=" + report.failed + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass) Debug.LogError("CI_STORY_IMAGE_FAIL " + item.name + " detail=" + item.detail);
                }
                if (Application.isBatchMode) UnityEditor.EditorApplication.Exit(2);
            }
        }

        private static void RunNameCases(Report report, string workDir, string srcDir)
        {
            var cleaned = StoryImageLibrary.CleanName("  a|b\\c/d:e*f?g\"h<i>j\nk  ");
            var empty = StoryImageLibrary.CleanName(" |\\/:*?\"<> \n");
            var cut = StoryImageLibrary.CleanName(new string('长', 60));
            Add(report, "name.cleanInvalidEmptyLimit",
                cleaned == "abcdefghijk" && empty == "未命名" && cut.Length == 40,
                "cleaned=" + cleaned + " empty=" + empty + " len=" + cut.Length);
        }

        private static void RunImportCases(Report report, string workDir, string srcDir)
        {
            var lib = StoryImageLibrary.DataDir;
            var alphaPath = Path.Combine(srcDir, "透明星.png");
            CreatePng(alphaPath, 64, 32, true);
            var largePath = Path.Combine(srcDir, "大图.png");
            CreatePatternPng(largePath, 2400, 1200);
            var dupDir = Path.Combine(srcDir, "dup");
            Directory.CreateDirectory(dupDir);
            var dup1 = Path.Combine(srcDir, "雨夜.png");
            var dup2 = Path.Combine(dupDir, "雨夜.png");
            CreatePng(dup1, 40, 40, false);
            CreatePng(dup2, 40, 40, false);
            var emptyName = Path.Combine(srcDir, ".png");
            CreatePng(emptyName, 8, 8, false);

            var outcome = StoryImageLibrary.Import(new[] { alphaPath, largePath, dup1, dup2, emptyName });
            var list = StoryImageLibrary.List();
            var alpha = list.FirstOrDefault(e => e.name == "透明星");
            var large = list.FirstOrDefault(e => e.name == "大图");
            var dupA = list.FirstOrDefault(e => e.name == "雨夜");
            var dupB = list.FirstOrDefault(e => e.name == "雨夜 (2)");
            var unnamed = list.FirstOrDefault(e => e.name == "未命名");
            var alphaOk = alpha != null && alpha.w == 64 && alpha.h == 32 && File.Exists(StoryImageLibrary.ResolveFilePath("透明星"));
            var thumbPath = alpha != null ? StoryImageLibrary.ResolveThumbPathById(alpha.id) : string.Empty;
            var thumbOk = !string.IsNullOrEmpty(thumbPath) && File.Exists(thumbPath);
            if (thumbOk)
            {
                Texture2D thumb;
                thumbOk = TryLoadFileTexture(thumbPath, out thumb) && thumb.width <= 320 && thumb.height <= 320;
                if (thumb != null) UnityEngine.Object.DestroyImmediate(thumb);
            }

            var sizeOk = false;
            var transparentOk = false;
            if (alpha != null)
            {
                var path = StoryImageLibrary.ResolveFilePath("透明星");
                Texture2D decoded;
                if (TryLoadFileTexture(path, out decoded))
                {
                    sizeOk = decoded.width == 64 && decoded.height == 32;
                    transparentOk = decoded.GetPixels32().Any(p => p.a < 10);
                    UnityEngine.Object.DestroyImmediate(decoded);
                }
            }

            Add(report, "import.alphaThumbLargeSize",
                outcome.imported.Count == 5 && outcome.rejected == 0 && alphaOk && thumbOk && sizeOk
                && transparentOk && large != null && large.w == 1920 && large.h == 960
                && dupA != null && dupB != null && unnamed != null,
                "imported=" + outcome.imported.Count + " rejected=" + outcome.rejected
                + " alpha=" + alphaOk + " thumb=" + thumbOk + " size=" + sizeOk
                + " alphaPx=" + transparentOk + " large=" + (large != null ? large.w + "x" + large.h : "null")
                + " names=" + string.Join(",", list.Select(e => e.name).ToArray()));

            // 原图 >30MB 拒绝
            var huge = Path.Combine(srcDir, "big30.png");
            File.WriteAllBytes(huge, new byte[31 * 1024 * 1024]);
            var hugeOut = StoryImageLibrary.Import(new[] { huge });
            Add(report, "import.original30MBRejected",
                hugeOut.rejected == 1 && hugeOut.imported.Count == 0 && !string.IsNullOrEmpty(hugeOut.errors.FirstOrDefault() ?? string.Empty),
                "rejected=" + hugeOut.rejected + " errors=" + string.Join("|", hugeOut.errors.ToArray()));

            // 处理后 >12MB 拒绝（1920 随机噪声 PNG）
            var noise = Path.Combine(srcDir, "noise.png");
            CreateNoisePng(noise, 1920, 1920);
            var before = StoryImageLibrary.List().Count;
            var filesBefore = Directory.GetFiles(lib).Length;
            var noiseOut = StoryImageLibrary.Import(new[] { noise });
            var filesAfter = Directory.Exists(lib) ? Directory.GetFiles(lib).Length : 0;
            Add(report, "import.processed12MBRejected",
                noiseOut.rejected == 1 && noiseOut.imported.Count == 0 && StoryImageLibrary.List().Count == before
                && filesAfter == filesBefore,
                "rejected=" + noiseOut.rejected + " errors=" + string.Join("|", noiseOut.errors.ToArray())
                + " before=" + before + " afterFiles=" + filesAfter + "/" + filesBefore);

            // 失败清理：注入索引替换失败，不能留下新文件或条目
            var failPath = Path.Combine(srcDir, "失败清理.png");
            CreatePng(failPath, 16, 16, false);
            var countBefore = StoryImageLibrary.List().Count;
            var filesBeforeFail = Directory.GetFiles(lib).Length;
            var indexBackup = File.ReadAllBytes(StoryImageLibrary.IndexPath);
            File.Delete(StoryImageLibrary.IndexPath);
            Directory.CreateDirectory(StoryImageLibrary.IndexPath);
            var failOut = StoryImageLibrary.Import(new[] { failPath });
            Directory.Delete(StoryImageLibrary.IndexPath);
            File.WriteAllBytes(StoryImageLibrary.IndexPath, indexBackup);
            var filesAfterFail = Directory.GetFiles(lib).Length;
            Add(report, "import.failureCleanup",
                failOut.imported.Count == 0 && failOut.rejected == 1
                && StoryImageLibrary.List().Count == countBefore && filesAfterFail == filesBeforeFail,
                "imported=" + failOut.imported.Count + " rejected=" + failOut.rejected
                + " count=" + countBefore + "/" + StoryImageLibrary.List().Count
                + " files=" + filesBeforeFail + "/" + filesAfterFail);
        }

        private static void RunIndexRecoveryCases(Report report, string workDir, string srcDir)
        {
            var mainRoot = StoryImageLibrary.DataDir;
            var iso = Path.Combine(workDir, "story-img-recovery");
            StoryImageLibrary.SetRootForTest(iso);
            var srcA = Path.Combine(srcDir, "索引一.png");
            var srcB = Path.Combine(srcDir, "索引二.png");
            CreatePng(srcA, 12, 12, false);
            CreatePng(srcB, 12, 12, false);
            StoryImageLibrary.Import(new[] { srcA, srcB });
            var filesBefore = Directory.GetFiles(iso).Length;
            var main = StoryImageLibrary.IndexPath;
            var backup = main + ".bak";
            File.WriteAllText(main, "{broken json", Encoding.UTF8);
            var recovered = StoryImageLibrary.List();
            var recoveredOk = recovered.Count == 2 && File.Exists(main)
                && !File.ReadAllText(main, Encoding.UTF8).StartsWith("{broken", StringComparison.Ordinal);
            File.WriteAllText(main, "{broken json", Encoding.UTF8);
            File.WriteAllText(backup, "also broken", Encoding.UTF8);
            var bothBrokenOk = false;
            var orphanCount = 0;
            try
            {
                var orphan = StoryImageLibrary.List();
                orphanCount = orphan != null ? orphan.Count : 0;
                bothBrokenOk = orphan != null && orphan.Count == 2;
            }
            catch (Exception)
            {
                bothBrokenOk = false;
            }

            var filesKept = Directory.GetFiles(iso).Length >= 4;
            var srcC = Path.Combine(srcDir, "恢复后.png");
            CreatePng(srcC, 12, 12, false);
            var outcome = StoryImageLibrary.Import(new[] { srcC });
            var afterImport = StoryImageLibrary.List().Count;
            StoryImageLibrary.SetRootForTest(mainRoot);
            Add(report, "index.corruptBakRecoveryAndTolerant",
                recoveredOk && bothBrokenOk && filesKept && outcome.imported.Count == 1
                && afterImport == 3,
                "recovered=" + recovered.Count + "/" + recoveredOk + " bothBroken=" + bothBrokenOk
                + " orphans=" + orphanCount + " filesKept=" + filesKept
                + " import=" + outcome.imported.Count + " after=" + afterImport
                + " filesBefore=" + filesBefore);
        }

        private static void RunRenameSyncCases(Report report, string workDir, string srcDir)
        {
            // 先做一张被用户故事与进度引用的图
            var src = Path.Combine(srcDir, "旧名.png");
            CreatePng(src, 32, 32, false);
            var imported = StoryImageLibrary.Import(new[] { src });
            if (imported.imported.Count != 1)
            {
                Add(report, "rename.fixture", false, "import failed");
                return;
            }

            var id = imported.imported[0].id;
            const string storyJson = "{\"id\":\"u_img\",\"title\":\"图测试\",\"chapters\":{\"ch1\":{\"title\":\"章\",\"start\":\"a\",\"goodAt\":3,\"nodes\":{\"a\":{\"text\":\"A\",\"bg\":\"旧名\"},\"b\":{\"text\":\"B\",\"bg\":\"旧名\"}},\"endings\":{\"good\":{\"title\":\"好\",\"text\":\"G\"},\"normal\":{\"title\":\"普通\",\"text\":\"N\"}}}}}";
            var audit = StoryImportValidator.Audit(storyJson);
            var commit = StoryUserStore.CommitImport(audit);
            var refsBefore = StoryImageLibrary.References("旧名");
            var usageBefore = StoryImageLibrary.UsageCount("旧名");
            var progress = new StoryProgressEntry { storyId = "u_img", chapter = "ch1", node = "a", bg = "旧名", hasBg = true };
            StoryProgressStore.Save(progress);

            string error, oldName;
            string dupError, dupOld;
            var otherName = "大图";
            var dupRejected = !StoryImageLibrary.Rename(id, otherName, out dupError, out dupOld)
                && dupError != null && dupError.Contains("已")
                && StoryImageLibrary.Get(id).name == "旧名";
            var renamed = StoryImageLibrary.Rename(id, " 新|名 ", out error, out oldName);
            var entry = StoryImageLibrary.Get(id);
            var user = StoryUserStore.Find("u_img");
            var nodeA = user != null && user.Book != null ? user.Book.GetChapter("ch1").GetNode("a") : null;
            var nodeB = user != null && user.Book != null ? user.Book.GetChapter("ch1").GetNode("b") : null;
            var synced = nodeA != null && nodeA.Bg == "新名" && nodeB != null && nodeB.Bg == "新名";
            var progressSynced = StoryProgressStore.Load("u_img", "ch1")?.bg == "新名";
            string sameError, sameOld;
            var sameOk = StoryImageLibrary.Rename(id, "新名", out sameError, out sameOld);
            string emptyError, emptyOld;
            var emptyRejected = !StoryImageLibrary.Rename(id, "   ", out emptyError, out emptyOld);
            Add(report, "rename.cleanDupSyncProgress",
                renamed && entry != null && entry.name == "新名" && synced && progressSynced
                && refsBefore.Count == 2 && usageBefore == 1 && dupRejected && sameOk && emptyRejected
                && StoryImageLibrary.UsageCount("新名") == 1 && StoryImageLibrary.UsageCount("旧名") == 0,
                "renamed=" + renamed + " error=" + error + " name=" + (entry != null ? entry.name : "null")
                + " synced=" + synced + " progress=" + progressSynced + " refs=" + refsBefore.Count + "/" + usageBefore
                + " dup=" + dupRejected + " same=" + sameOk + " empty=" + emptyRejected);
        }

        private static void RunDeleteCases(Report report, string workDir, string srcDir)
        {
            var entry = StoryImageLibrary.FindByName("透明星");
            if (entry == null)
            {
                Add(report, "delete.fixture", false, "missing");
                return;
            }

            Texture2D sceneTex, thumbTex;
            string path;
            StoryImageLibrary.TryLoadSceneTexture("透明星", out sceneTex, out path);
            StoryImageLibrary.TryLoadThumbnail(entry.id, out thumbTex);
            var cached = StoryImageLibrary.SceneCacheCountForTest > 0 && StoryImageLibrary.ThumbCacheCountForTest > 0;
            var thumbPath = StoryImageLibrary.ResolveThumbPathById(entry.id);
            var deleted = StoryImageLibrary.Delete(entry.id);
            var gone = !File.Exists(path) && !File.Exists(thumbPath)
                && StoryImageLibrary.Get(entry.id) == null && StoryImageLibrary.FindByName("透明星") == null
                && StoryImageLibrary.SceneCacheCountForTest == 0 && StoryImageLibrary.ThumbCacheCountForTest == 0;
            Add(report, "delete.filesIndexCaches", deleted && cached && gone,
                "deleted=" + deleted + " cached=" + cached + " gone=" + gone);
        }

        private static void RunLimitAndCacheCases(Report report, string workDir, string srcDir)
        {
            var lib = StoryImageLibrary.DataDir;
            // 现有少量图后，用 1x1 图补满到 300
            var existing = StoryImageLibrary.List().Count;
            var need = StoryImageLibrary.MaxEntries - existing;
            var tinyDir = Path.Combine(srcDir, "tiny");
            Directory.CreateDirectory(tinyDir);
            var files = new List<string>();
            for (var i = 0; i < need; i++)
            {
                var p = Path.Combine(tinyDir, "t" + i + ".png");
                CreatePng(p, 1, 1, false);
                files.Add(p);
            }

            var fill = StoryImageLibrary.Import(files);
            var atLimit = StoryImageLibrary.List().Count;
            var over = Path.Combine(srcDir, "over.png");
            CreatePng(over, 2, 2, false);
            var overOut = StoryImageLibrary.Import(new[] { over });
            Add(report, "limit.300",
                fill.imported.Count == need && atLimit == 300 && overOut.rejected == 1
                && overOut.imported.Count == 0,
                "existing=" + existing + " need=" + need + " imported=" + fill.imported.Count
                + " atLimit=" + atLimit + " over=" + overOut.rejected);

            // 缓存 LRU <=40：依次加载 45 个场景图与缩略图
            var list = StoryImageLibrary.List();
            StoryImageLibrary.ClearCaches();
            Texture2D firstScene = null;
            Texture2D firstThumb = null;
            for (var i = 0; i < 45 && i < list.Count; i++)
            {
                Texture2D t;
                string p;
                StoryImageLibrary.TryLoadSceneTexture(list[i].name, out t, out p);
                if (i == 0) firstScene = t;
                StoryImageLibrary.TryLoadThumbnail(list[i].id, out t);
                if (i == 0) firstThumb = t;
            }

            var sceneCount = StoryImageLibrary.SceneCacheCountForTest;
            var thumbCount = StoryImageLibrary.ThumbCacheCountForTest;
            var firstPath = list.Count > 0 ? StoryImageLibrary.ResolveFilePath(list[0].name) : string.Empty;
            var firstEvicted = !StoryImageLibrary.SceneCacheContainsForTest(firstPath);
            Add(report, "cache.lru40",
                sceneCount == 40 && thumbCount == 40 && firstEvicted,
                "scene=" + sceneCount + " thumb=" + thumbCount + " firstEvicted=" + firstEvicted);

            // A1：淘汰不销毁仍被 UI/场景引用的旧纹理；同路径重载返回可用新纹理；清理缓存才释放
            var keptInUse = firstScene != null && firstThumb != null
                && firstScene.width > 0 && firstThumb.width > 0;
            Texture2D reloadScene, reloadThumb;
            string reloadPath;
            StoryImageLibrary.TryLoadSceneTexture(list[0].name, out reloadScene, out reloadPath);
            StoryImageLibrary.TryLoadThumbnail(list[0].id, out reloadThumb);
            var reloaded = reloadScene != null && reloadScene.width > 0
                && reloadThumb != null && reloadThumb.width > 0
                && reloadScene != firstScene && reloadThumb != firstThumb;
            StoryImageLibrary.ClearCaches();
            var released = firstScene == null && firstThumb == null;
            Add(report, "cache.lru40KeepsInUseTextures",
                keptInUse && reloaded && released,
                "inUse=" + keptInUse + " reloaded=" + reloaded + " released=" + released
                + " scene=" + (reloadScene != null ? reloadScene.width.ToString() : "null"));
        }

        private static void RunRemainingP2Cases(Report report, string workDir, string srcDir)
        {
            var mainRoot = StoryImageLibrary.DataDir;
            var iso = Path.Combine(workDir, "story-img-p2rem");
            if (Directory.Exists(iso)) Directory.Delete(iso, true);
            StoryImageLibrary.SetRootForTest(iso);
            var src = Path.Combine(srcDir, "P2故障图.png");
            CreatePng(src, 20, 20, false);
            var imported = StoryImageLibrary.Import(new[] { src });
            if (imported.imported.Count != 1)
            {
                Add(report, "p2.fixture", false, "import failed");
                StoryImageLibrary.SetRootForTest(mainRoot);
                return;
            }

            var id = imported.imported[0].id;
            var storyJson = "{\"id\":\"p2ref\",\"title\":\"P2引用\",\"chapters\":{\"ch1\":{\"title\":\"章\",\"start\":\"a\",\"goodAt\":3,\"nodes\":{\"a\":{\"text\":\"A\",\"bg\":\"P2故障图\"}},\"endings\":{\"good\":{\"title\":\"好\",\"text\":\"G\"},\"normal\":{\"title\":\"普通\",\"text\":\"N\"}}}}}";
            StoryUserStore.CommitImport(StoryImportValidator.Audit(storyJson));
            StoryProgressStore.Save(new StoryProgressEntry
            {
                storyId = "p2ref", chapter = "ch1", node = "a", bg = "P2故障图", hasBg = true
            });

            string error, oldName;
            string beforeIndex = File.ReadAllText(StoryImageLibrary.IndexPath, Encoding.UTF8);
            StoryStorage.TestFailPath = (step, path) => path.EndsWith("index.json", StringComparison.Ordinal);
            var indexFail = !StoryImageLibrary.Rename(id, "P2新名", out error, out oldName)
                && StoryImageLibrary.Get(id) != null && StoryImageLibrary.Get(id).name == "P2故障图"
                && !string.IsNullOrEmpty(error);
            StoryStorage.TestFailPath = null;
            var refsAfterIndexFail = StoryImageLibrary.References("P2故障图").Count == 1
                && StoryImageLibrary.References("P2新名").Count == 0
                && StoryProgressStore.Load("p2ref", "ch1")?.bg == "P2故障图";

            StoryStorage.TestFailPath = (step, path) => path.EndsWith("user-stories.json", StringComparison.Ordinal);
            error = null; oldName = null;
            var refFail = !StoryImageLibrary.Rename(id, "P2新名", out error, out oldName)
                && StoryImageLibrary.Get(id) != null && StoryImageLibrary.Get(id).name == "P2故障图"
                && !string.IsNullOrEmpty(error);
            StoryStorage.TestFailPath = null;
            var refsAfterRefFail = StoryImageLibrary.References("P2故障图").Count == 1
                && StoryProgressStore.Load("p2ref", "ch1")?.bg == "P2故障图";

            StoryStorage.TestFailPath = (step, path) => path.EndsWith("index.json.bak", StringComparison.Ordinal);
            var bakFail = !StoryImageLibrary.Rename(id, "P2新名", out error, out oldName)
                && StoryImageLibrary.Get(id) != null && StoryImageLibrary.Get(id).name == "P2故障图"
                && !string.IsNullOrEmpty(error);
            StoryStorage.TestFailPath = null;
            var bakRefsOk = StoryImageLibrary.References("P2故障图").Count == 1
                && StoryProgressStore.Load("p2ref", "ch1")?.bg == "P2故障图";

            // 正常改名仍同步
            var renamed = StoryImageLibrary.Rename(id, "P2新名", out error, out oldName);
            var normalSync = renamed && StoryImageLibrary.References("P2新名").Count == 1
                && StoryProgressStore.Load("p2ref", "ch1")?.bg == "P2新名";
            Add(report, "rename.transactionFaultInjection",
                indexFail && refsAfterIndexFail && refFail && refsAfterRefFail
                && bakFail && bakRefsOk && normalSync,
                "indexFail=" + indexFail + "/" + refsAfterIndexFail + " refFail=" + refFail
                + "/" + refsAfterRefFail + " bakFail=" + bakFail + "/" + bakRefsOk
                + " normal=" + normalSync + " err=" + error);

            // 缺文件条目自动清理并回写；只剩缺失时从孤立文件恢复
            var src2 = Path.Combine(srcDir, "P2缺文件.png");
            CreatePng(src2, 14, 14, false);
            var second = StoryImageLibrary.Import(new[] { src2 });
            if (second.imported.Count == 1)
            {
                var secondEntry = second.imported[0];
                var secondPath = StoryImageLibrary.ResolveFilePathById(secondEntry.id);
                if (File.Exists(secondPath)) File.Delete(secondPath);
                var listAfterMissing = StoryImageLibrary.List();
                var indexText = File.ReadAllText(StoryImageLibrary.IndexPath, Encoding.UTF8);
                var cleaned = listAfterMissing.Count == 1
                    && listAfterMissing[0].name == "P2新名"
                    && !indexText.Contains(secondEntry.id, StringComparison.Ordinal);
                Add(report, "index.missingEntryCleanup", cleaned,
                    "count=" + listAfterMissing.Count + " hasMissingId="
                    + indexText.Contains(secondEntry.id, StringComparison.Ordinal));
            }
            else
            {
                Add(report, "index.missingEntryCleanup", false, "second import failed");
            }

            var orphanRoot = Path.Combine(workDir, "story-img-orphan");
            if (Directory.Exists(orphanRoot)) Directory.Delete(orphanRoot, true);
            StoryImageLibrary.SetRootForTest(orphanRoot);
            Directory.CreateDirectory(orphanRoot);
            var orphanBytes = File.ReadAllBytes(Path.Combine(srcDir, "P2故障图.png"));
            File.WriteAllBytes(Path.Combine(orphanRoot, "img_orphan_test.png"), orphanBytes);
            var orphanList = StoryImageLibrary.List();
            var orphanOk = orphanList.Count == 1 && orphanList[0].file == "img_orphan_test.png"
                && File.Exists(StoryImageLibrary.IndexPath);
            Add(report, "index.orphanReconcile", orphanOk,
                "count=" + orphanList.Count + " index=" + File.Exists(StoryImageLibrary.IndexPath));
            StoryImageLibrary.SetRootForTest(mainRoot);
            StoryImageLibrary.ClearCaches();
        }

        private static bool TryLoadFileTexture(string path, out Texture2D texture)
        {
            texture = null;
            try
            {
                if (!File.Exists(path)) return false;
                var bytes = File.ReadAllBytes(path);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes, false))
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                    return false;
                }

                texture = tex;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void CreatePng(string path, int width, int height, bool transparent)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var px = new Color32[width * height];
            for (var i = 0; i < px.Length; i++)
            {
                var alpha = (byte)(transparent && (i % 2 == 0) ? 0 : 255);
                px[i] = new Color32(120, 80, 200, alpha);
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void CreatePatternPng(string path, int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var px = new Color32[width * height];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    px[y * width + x] = new Color32((byte)(x % 256), (byte)(y % 256), (byte)((x + y) % 256), 255);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void CreateNoisePng(string path, int width, int height)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var px = new Color32[width * height];
            uint state = 0x12345678u;
            for (var i = 0; i < px.Length; i++)
            {
                state = state * 1664525u + 1013904223u;
                px[i] = new Color32((byte)(state >> 24), (byte)(state >> 16), (byte)(state >> 8), 255);
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        private static void Add(Report report, string name, bool pass, string detail)
        {
            report.cases.Add(new CaseResult { name = name, pass = pass, detail = detail });
        }
    }
}
