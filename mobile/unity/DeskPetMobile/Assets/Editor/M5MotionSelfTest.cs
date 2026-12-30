using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DeskPet.Import;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Json;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>M5 动作运行时自检（扫描器/构建器）；不依赖真实模型文件。</summary>
    public static class M5MotionSelfTest
    {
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
            public string workDir;
            public int passed;
            public int failed;
            public List<TestCase> cases = new List<TestCase>();
        }

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var workDir = Path.Combine(outDir, "m5-motion-tests");
            if (Directory.Exists(workDir))
            {
                Directory.Delete(workDir, true);
            }
            Directory.CreateDirectory(workDir);

            var report = new TestReport
            {
                startedAt = DateTime.UtcNow.ToString("o"),
                workDir = workDir
            };

            try
            {
                DirectoryCase(report, workDir);
                NoIdleCase(report, workDir);
                Model3Case(report, workDir);
                Model3FallbackCase(report, workDir);
                CapCase(report, workDir);
                DataBuilderCase(report, workDir);
                RealPackageDataCase(report);
                SamplerCase(report);
                SampleCompareCase(report);
            }
            catch (Exception e)
            {
                Add(report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
            }

            report.finishedAt = DateTime.UtcNow.ToString("o");
            report.passed = 0;
            report.failed = 0;
            foreach (var item in report.cases)
            {
                if (item.pass) report.passed++;
                else report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "m5-motion-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_M5MOTION_SELFTEST json=" + jsonPath
                + " total=" + report.cases.Count
                + " passed=" + report.passed + " failed=" + report.failed);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (item.pass) continue;
                    Debug.LogError("CI_M5MOTION_FAIL " + item.name
                        + " expected=" + item.expected + " actual=" + item.actual);
                }
                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            Debug.Log("CI_M5MOTION_RESULT ok=True");
        }

        /// <summary>目录扫描：Ordinal 排序、IDLE 置首、同名消歧、坏 JSON/空曲线/全缺参跳过、部分缺参保留。</summary>
        private static void DirectoryCase(TestReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "directory");
            var anim = Path.Combine(dir, "Animation");
            var sub = Path.Combine(anim, "Sub");
            Directory.CreateDirectory(sub);

            WriteMotion(Path.Combine(anim, "IDLE.motion3.json"), 2f, "ParamA");
            WriteMotion(Path.Combine(anim, "a.motion3.json"), 1f, "ParamA");
            WriteMotion(Path.Combine(anim, "b.motion3.json"), 1.5f, "ParamA", "MissingParam");
            WriteMotion(Path.Combine(sub, "同名.motion3.json"), 1f, "ParamA");
            WriteMotion(Path.Combine(anim, "同名.motion3.json"), 1f, "ParamA");
            File.WriteAllText(Path.Combine(dir, "bad.motion3.json"), "{ not json ");
            File.WriteAllText(Path.Combine(dir, "empty.motion3.json"),
                "{\"Version\":3,\"Meta\":{\"Duration\":1,\"Fps\":60,\"Loop\":true},\"Curves\":[]}");
            WriteMotion(Path.Combine(dir, "drop.motion3.json"), 1f, "MissingParam");

            var known = new HashSet<string> { "ParamA" };
            var result = RuntimeMotionScanner.Scan(null, dir, known);
            Check(report, "dir.source", "scan", result.Source);
            Check(report, "dir.realCount", "5", result.RealCount.ToString());
            Check(report, "dir.idleReal", "True", result.HasRealIdle.ToString());
            Check(report, "dir.synthetic", "False", result.SyntheticIdle.ToString());
            Check(report, "dir.names", "IDLE|同名|a|b|同名 (Animation)",
                JoinNames(result.Motions));
            Check(report, "dir.skipped", "3", result.SkippedFiles.ToString());
            Check(report, "dir.missing", "2", result.MissingParameters.ToString());
            var b = Find(result, "b");
            Check(report, "dir.partialMissingKept", "1",
                b != null ? b.MissingParameters.ToString() : "null");
            Check(report, "dir.idleFirst", "True",
                (result.Motions.Count > 0 && result.Motions[0].Name == "IDLE"
                    && result.Motions[0].IsIdle && !result.Motions[0].IsSyntheticIdle).ToString());
        }

        /// <summary>无 IDLE：合成 index 0 IDLE 行（Json=null），Scene1 为手动动作；待机名识别。</summary>
        private static void NoIdleCase(TestReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "no-idle");
            Directory.CreateDirectory(dir);
            WriteMotion(Path.Combine(dir, "Scene1.motion3.json"), 0.983f, "Param141");

            var result = RuntimeMotionScanner.Scan(null, dir);
            Check(report, "noIdle.synthetic", "True", result.SyntheticIdle.ToString());
            Check(report, "noIdle.idleReal", "False", result.HasRealIdle.ToString());
            Check(report, "noIdle.realCount", "1", result.RealCount.ToString());
            Check(report, "noIdle.names", "IDLE|Scene1", JoinNames(result.Motions));
            Check(report, "noIdle.syntheticNoJson", "True",
                (result.Motions.Count > 1 && result.Motions[0].IsSyntheticIdle
                    && result.Motions[0].Json == null && result.Motions[1].Name == "Scene1").ToString());

            var waitDir = Path.Combine(workDir, "idle-alias");
            Directory.CreateDirectory(waitDir);
            WriteMotion(Path.Combine(waitDir, "待机.motion3.json"), 2f, "ParamA");
            WriteMotion(Path.Combine(waitDir, "x.motion3.json"), 1f, "ParamA");
            var wait = RuntimeMotionScanner.Scan(null, waitDir);
            Check(report, "idleAlias.hasReal", "True", wait.HasRealIdle.ToString());
            Check(report, "idleAlias.names", "待机|x", JoinNames(wait.Motions));
            Check(report, "idleAlias.isIdleName", "True|True|False",
                RuntimeMotionScanner.IsIdleName("idle") + "|"
                + RuntimeMotionScanner.IsIdleName("待机") + "|"
                + RuntimeMotionScanner.IsIdleName("Scene1"));

            var emptyDir = Path.Combine(workDir, "no-motion");
            Directory.CreateDirectory(emptyDir);
            var empty = RuntimeMotionScanner.Scan(null, emptyDir);
            Check(report, "noMotion.source", "none", empty.Source);
            Check(report, "noMotion.count", "0", empty.Motions.Count.ToString());
        }

        /// <summary>model3 Motions 优先；无 Name 字段时名字取文件名；顺序按相对路径 Ordinal。</summary>
        private static void Model3Case(TestReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "model3-dir");
            var anim = Path.Combine(dir, "Animation");
            Directory.CreateDirectory(anim);
            WriteMotion(Path.Combine(anim, "a.motion3.json"), 1f, "ParamA");
            WriteMotion(Path.Combine(anim, "b.motion3.json"), 2f, "ParamA");
            var model3Path = Path.Combine(dir, "m.model3.json");
            File.WriteAllText(model3Path,
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"m.moc3\",\"Motions\":{"
                + "\"Group\":[{\"File\":\"Animation/b.motion3.json\"},"
                + "{\"File\":\"Animation/a.motion3.json\"},"
                + "{\"File\":\"Animation/gone.motion3.json\"}]}}}");

            var model3 = CubismModel3Json.LoadAtPath(model3Path, (type, path) => File.ReadAllText(path));
            var result = RuntimeMotionScanner.Scan(model3, dir);
            Check(report, "model3.source", "model3", result.Source);
            Check(report, "model3.names", "IDLE|a|b", JoinNames(result.Motions));
            Check(report, "model3.skipped", "1", result.SkippedFiles.ToString());
        }

        /// <summary>model3 引用全失效：回退目录扫描。</summary>
        private static void Model3FallbackCase(TestReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "model3-fallback");
            Directory.CreateDirectory(dir);
            WriteMotion(Path.Combine(dir, "ok.motion3.json"), 1f, "ParamA");
            var model3Path = Path.Combine(dir, "m.model3.json");
            File.WriteAllText(model3Path,
                "{\"Version\":3,\"FileReferences\":{\"Moc\":\"m.moc3\",\"Motions\":{"
                + "\"Group\":[{\"File\":\"gone.motion3.json\"}]}}}");

            var model3 = CubismModel3Json.LoadAtPath(model3Path, (type, path) => File.ReadAllText(path));
            var result = RuntimeMotionScanner.Scan(model3, dir);
            Check(report, "model3Fallback.source", "scan", result.Source);
            Check(report, "model3Fallback.names", "IDLE|ok", JoinNames(result.Motions));
        }

        /// <summary>上限 64：无 IDLE 时留 63 实动作 + 合成 IDLE，超出的计入 truncated。</summary>
        private static void CapCase(TestReport report, string workDir)
        {
            var dir = Path.Combine(workDir, "cap");
            Directory.CreateDirectory(dir);
            const int total = 70;
            for (var i = 0; i < total; i++)
            {
                WriteMotion(Path.Combine(dir, "m" + i.ToString("00") + ".motion3.json"), 1f, "ParamA");
            }

            var result = RuntimeMotionScanner.Scan(null, dir);
            Check(report, "cap.total", "64", result.Motions.Count.ToString());
            Check(report, "cap.real", "63", result.RealCount.ToString());
            Check(report, "cap.synthetic", "True", result.SyntheticIdle.ToString());
            Check(report, "cap.truncated", "7", result.Truncated.ToString());
            Check(report, "cap.lastIsM62", "m62",
                result.Motions.Count > 0 ? result.Motions[result.Motions.Count - 1].Name : "null");
        }

        /// <summary>采样数据构建：缺参/不支持曲线过滤、fade 缺省 1s、合成 IDLE、全缺参丢弃。</summary>
        private static void DataBuilderCase(TestReport report, string workDir)
        {
            var known = new HashSet<string> { "ParamA", "ParamB" };
            var idleJson = LoadJson(
                "{\"Version\":3,\"Meta\":{\"Duration\":2.0,\"Fps\":60.0,\"Loop\":true,"
                + "\"AreBeziersRestricted\":true,\"FadeInTime\":0.5,\"FadeOutTime\":0.4},"
                + "\"Curves\":["
                + "{\"Target\":\"Parameter\",\"Id\":\"ParamA\",\"Segments\":[0,0,0,2,1]},"
                + "{\"Target\":\"Parameter\",\"Id\":\"MissingParam\",\"Segments\":[0,0,0,2,1]},"
                + "{\"Target\":\"PartOpacity\",\"Id\":\"Part1\",\"Segments\":[0,1,0,2,1]},"
                + "{\"Target\":\"Model\",\"Id\":\"EyeBlink\",\"Segments\":[0,1,0,2,0]}]}");
            var actionJson = LoadJson(
                "{\"Version\":3,\"Meta\":{\"Duration\":1.5,\"Fps\":30.0,\"Loop\":false,"
                + "\"AreBeziersRestricted\":true},"
                + "\"Curves\":[{\"Target\":\"Parameter\",\"Id\":\"ParamB\",\"Segments\":[0,0,0,1.5,1]}]}");

            var scan = new MotionScanResult { Source = "scan", RealCount = 2, HasRealIdle = true };
            scan.Motions.Add(new RuntimeMotionSource
            {
                Name = "IDLE", RelativePath = "Animation/IDLE.motion3.json", Json = idleJson,
                Duration = 2f, Curves = idleJson.Curves.Length, IsIdle = true
            });
            scan.Motions.Add(new RuntimeMotionSource
            {
                Name = "挥手", RelativePath = "Animation/挥手.motion3.json", Json = actionJson,
                Duration = 1.5f, Curves = actionJson.Curves.Length
            });

            var data = RuntimeMotionDataBuilder.Build(scan, known);
            Check(report, "data.names", "IDLE|挥手",
                data.Count == 2 ? data.NameAt(0) + "|" + data.NameAt(1) : "count=" + data.Count);
            Check(report, "data.realCount", "2", data.RealCount.ToString());
            Check(report, "data.idle", "0|True|False",
                data.IdleIndex + "|" + data.HasRealIdle + "|" + data.SyntheticIdle);
            Check(report, "data.missingUnsupported", "1|2",
                data.MissingParameters + "|" + data.UnsupportedCurves);
            var idle = data.ClipAt(0);
            Check(report, "data.idleClip", "2|True|0.5|0.4|1|1|2|ParamA|0.5",
                idle == null ? "null"
                    : idle.Duration.ToString("0.##") + "|" + idle.Loop + "|"
                    + idle.FadeInTime.ToString("0.#") + "|" + idle.FadeOutTime.ToString("0.#") + "|"
                    + idle.Curves.Count + "|" + idle.MissingParameterCount + "|"
                    + idle.UnsupportedCurveCount + "|"
                    + (idle.Curves.Count > 0 ? idle.Curves[0].Id : "?") + "|"
                    + (idle.Curves.Count > 0
                        ? idle.Curves[0].Curve.Evaluate(1f).ToString("0.##") : "?"));
            var action = data.ClipAt(1);
            Check(report, "data.actionClip", "1.5|False|1|1|1",
                action == null ? "null"
                    : action.Duration.ToString("0.##") + "|" + action.Loop + "|"
                    + action.FadeInTime.ToString("0.#") + "|" + action.FadeOutTime.ToString("0.#") + "|"
                    + action.Curves.Count);

            var noIdleScan = new MotionScanResult { Source = "scan", RealCount = 1 };
            noIdleScan.Motions.Add(new RuntimeMotionSource
            {
                Name = "Scene1", RelativePath = "Scene1.motion3.json", Json = actionJson,
                Duration = 1.5f, Curves = actionJson.Curves.Length
            });
            var noIdle = RuntimeMotionDataBuilder.Build(noIdleScan, known);
            Check(report, "data.noIdleNames", "IDLE|Scene1",
                noIdle.Count == 2 ? noIdle.NameAt(0) + "|" + noIdle.NameAt(1) : "count=" + noIdle.Count);
            Check(report, "data.noIdleSynthetic", "True|1|0|1",
                (noIdle.SyntheticIdle && !noIdle.HasRealIdle)
                + "|" + noIdle.RealCount
                + "|" + (noIdle.ClipAt(0) != null ? noIdle.ClipAt(0).Curves.Count : -1)
                + "|" + (noIdle.ClipAt(0) != null && noIdle.ClipAt(0).IsSyntheticIdle ? 1 : 0));

            var missingJson = LoadJson(
                "{\"Version\":3,\"Meta\":{\"Duration\":1.0,\"Fps\":60.0,\"Loop\":true,"
                + "\"AreBeziersRestricted\":true},"
                + "\"Curves\":[{\"Target\":\"Parameter\",\"Id\":\"Gone\",\"Segments\":[0,0,0,1,1]}]}");
            var missingScan = new MotionScanResult { Source = "scan", RealCount = 1 };
            missingScan.Motions.Add(new RuntimeMotionSource
            {
                Name = "bad", RelativePath = "bad.motion3.json", Json = missingJson,
                Duration = 1f, Curves = 1
            });
            var missing = RuntimeMotionDataBuilder.Build(missingScan, known);
            Check(report, "data.allMissing", "False|0|0",
                missing.HasMotions + "|" + missing.Count + "|" + missing.RealCount);
        }

        /// <summary>真实包：大肥鱼 8 动作/薇薇安 1 动作 + 合成 IDLE，长度/loop/fade/曲线数。</summary>
        private static void RealPackageDataCase(TestReport report)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            if (!Directory.Exists(dafeiyu) || !Directory.Exists(weian))
            {
                Add(report, "real.packages", "exists", "missing", false);
                return;
            }

            var bigScan = RuntimeMotionScanner.Scan(null, dafeiyu);
            var big = RuntimeMotionDataBuilder.Build(bigScan, null);
            Check(report, "real.bigNames", "8|8|IDLE",
                big.RealCount + "|" + big.Count + "|" + big.NameAt(0));
            Check(report, "real.bigFlags", "0|True|False|False",
                big.IdleIndex + "|" + big.HasRealIdle + "|" + big.SyntheticIdle + "|" + big.Clips[0].IsSyntheticIdle);
            Check(report, "real.bigOrder",
                "IDLE|举手切默认手|狗尾草切回默认手|狗尾草切换出来|竖手指切出来动画|竖手指切回默认|脱捕|默认手切举手",
                JoinClipNames(big));
            Check(report, "real.bigDurations",
                "5.983|1.017|1.133|1.233|1.25|1.25|13.15|1.133",
                string.Join("|", new[]
                {
                    ClipDuration(big, "IDLE"), ClipDuration(big, "举手切默认手"),
                    ClipDuration(big, "狗尾草切回默认手"), ClipDuration(big, "狗尾草切换出来"),
                    ClipDuration(big, "竖手指切出来动画"), ClipDuration(big, "竖手指切回默认"),
                    ClipDuration(big, "脱捕"), ClipDuration(big, "默认手切举手")
                }));
            var loops = true;
            var fade = true;
            var curves = 0;
            for (var i = 0; i < big.Count; i++)
            {
                var c = big.Clips[i];
                loops &= c.Loop;
                fade &= Mathf.Abs(c.FadeInTime - 1f) < 0.001f && Mathf.Abs(c.FadeOutTime - 1f) < 0.001f;
                curves += c.Curves.Count;
            }
            Check(report, "real.bigLoopFade", "True|True|95",
                loops + "|" + fade + "|" + curves);
            Check(report, "real.bigMissing", "0|0", big.MissingParameters + "|" + big.UnsupportedCurves);

            var weianScan = RuntimeMotionScanner.Scan(null, weian);
            var viv = RuntimeMotionDataBuilder.Build(weianScan, null);
            Check(report, "real.vivNames", "IDLE|Scene1", JoinClipNames(viv));
            Check(report, "real.vivFlags", "0|True|False|1|2",
                viv.IdleIndex + "|" + viv.SyntheticIdle + "|" + viv.HasRealIdle
                + "|" + viv.RealCount + "|" + viv.Count);
            var scene = viv.IndexOf("Scene1") >= 0 ? viv.ClipAt(viv.IndexOf("Scene1")) : null;
            Check(report, "real.vivScene", "0.983|5|True|1|1",
                scene == null ? "null"
                    : scene.Duration.ToString("0.###") + "|" + scene.Curves.Count + "|" + scene.Loop
                    + "|" + scene.FadeInTime.ToString("0.#") + "|" + scene.FadeOutTime.ToString("0.#"));
            Check(report, "real.vivIdleSyntheticOnly", "True|True|0",
                viv.ClipAt(0).IsSyntheticIdle + "|" + viv.ClipAt(0).Loop + "|" + viv.ClipAt(0).Curves.Count);
        }

        private static string ClipDuration(RuntimeMotionData data, string name)
        {
            var index = data.IndexOf(name);
            var clip = data.ClipAt(index);
            return clip == null ? "null" : clip.Duration.ToString("0.###");
        }

        private static string JoinClipNames(RuntimeMotionData data)
        {
            var names = new List<string>();
            for (var i = 0; i < data.Count; i++) names.Add(data.NameAt(i));
            return string.Join("|", names.ToArray());
        }

        /// <summary>采样器：缺参跳过、NaN/Inf 跳过、缺省 1s fade 衔接。</summary>
        private static void SamplerGuardCase(TestReport report)
        {
            var clip = new RuntimeMotionClipData { Name = "bad", Duration = 1f, Loop = false, FadeInTime = 1f, FadeOutTime = 1f };
            clip.Curves.Add(new RuntimeMotionCurve { Id = "ParamMissing", Curve = AnimationCurve.Linear(0f, 0f, 1f, 1f) });
            clip.Curves.Add(new RuntimeMotionCurve { Id = "ParamGood", Curve = AnimationCurve.Linear(0f, 3f, 1f, 3f) });
            clip.Curves.Add(new RuntimeMotionCurve
            {
                Id = "ParamNan",
                Curve = new AnimationCurve(
                    new Keyframe(0f, float.MaxValue, float.MaxValue, float.MaxValue),
                    new Keyframe(1f, float.MaxValue, float.MaxValue, float.MaxValue))
            });
            var data = new RuntimeMotionData { IdleIndex = 0, RealCount = 1, HasRealIdle = true };
            data.Clips.Add(new RuntimeMotionClipData { Name = "IDLE", Duration = 1f, Loop = true, IsRealIdle = true, IsSyntheticIdle = false });
            data.Clips.Add(clip);
            var sampler = new RuntimeMotionSampler(data);
            var values = new Dictionary<string, float> { { "ParamGood", 0f }, { "ParamNan", 0f } };
            var writes = new List<string>();
            sampler.Play(1, false);
            sampler.Step(0.25f,
                id => values.ContainsKey(id) ? (float?)values[id] : null,
                (id, v) => { values[id] = v; writes.Add(id); });
            Check(report, "guard.goodWritten", "True|3",
                (values.ContainsKey("ParamGood") && Mathf.Abs(values["ParamGood"] - 3f) < 0.001f)
                + "|" + values["ParamGood"].ToString("0.##"));
            Check(report, "guard.missingNotWritten", "False", writes.Contains("ParamMissing").ToString());
            Check(report, "guard.nanNotWritten", "False|0",
                writes.Contains("ParamNan") + "|" + values["ParamNan"].ToString("0.##"));
            Check(report, "guard.isfinite", "False|False|True",
                RuntimeMotionSampler.IsFinite(float.NaN) + "|"
                + RuntimeMotionSampler.IsFinite(float.PositiveInfinity) + "|"
                + RuntimeMotionSampler.IsFinite(1f));
        }

        /// <summary>采样器：IDLE loop、手动一次+hold、取消/回 IDLE 1s fade、合成 IDLE 回退。</summary>
        private static void SamplerCase(TestReport report)
        {
            SamplerGuardCase(report);

            var idle = new RuntimeMotionClipData { Name = "IDLE", Duration = 2f, Loop = true, FadeInTime = 1f, FadeOutTime = 1f, IsRealIdle = true };
            idle.Curves.Add(new RuntimeMotionCurve { Id = "ParamA", Curve = AnimationCurve.Linear(0f, 0f, 2f, 1f) });
            idle.Curves.Add(new RuntimeMotionCurve { Id = "ParamIdleOnly", Curve = AnimationCurve.Linear(0f, 0f, 2f, 10f) });
            var manual = new RuntimeMotionClipData { Name = "手动", Duration = 1f, Loop = false, FadeInTime = 1f, FadeOutTime = 1f };
            manual.Curves.Add(new RuntimeMotionCurve { Id = "ParamA", Curve = AnimationCurve.Linear(0f, 10f, 1f, 10f) });
            manual.Curves.Add(new RuntimeMotionCurve { Id = "ParamManualOnly", Curve = AnimationCurve.Linear(0f, 5f, 1f, 5f) });
            manual.Curves.Add(new RuntimeMotionCurve { Id = "ParamHoldFace", Curve = AnimationCurve.Linear(0f, 7f, 1f, 7f) });
            var data = new RuntimeMotionData { IdleIndex = 0, RealCount = 2, HasRealIdle = true };
            data.Clips.Add(idle);
            data.Clips.Add(manual);

            // loop
            var s1 = new RuntimeMotionSampler(data);
            var v1 = new Dictionary<string, float> { { "ParamA", 0f }, { "ParamIdleOnly", 0f } };
            Check(report, "sampler.loopPlay", "True", s1.Play(0, true).ToString());
            Step(s1, 0.5f, v1);
            Check(report, "sampler.loopT05", "0.25|2.5|IDLE",
                v1["ParamA"].ToString("0.###") + "|" + v1["ParamIdleOnly"].ToString("0.###") + "|" + s1.CurrentActionName);
            Step(s1, 1.75f, v1);
            Check(report, "sampler.loopWrap", "0.125|1.25|True",
                v1["ParamA"].ToString("0.###") + "|" + v1["ParamIdleOnly"].ToString("0.###") + "|" + s1.IsPlaying);

            // manual one-shot + hold + hold skip face
            var s2 = new RuntimeMotionSampler(data);
            var v2 = new Dictionary<string, float>
            {
                { "ParamA", 0f }, { "ParamManualOnly", 0f }, { "ParamHoldFace", 0f }
            };
            s2.Play(1, false);
            Step(s2, 0.4f, v2);
            Check(report, "sampler.manualMid", "True|10|5|7",
                s2.IsPlaying + "|" + v2["ParamA"].ToString("0.##") + "|"
                + v2["ParamManualOnly"].ToString("0.##") + "|" + v2["ParamHoldFace"].ToString("0.##"));
            Step(s2, 0.7f, v2);
            Check(report, "sampler.manualHold", "True|False|手动|7",
                s2.IsHolding + "|" + s2.IsPlaying + "|" + s2.CurrentActionName + "|" + v2["ParamHoldFace"].ToString("0.##"));
            s2.HoldSkipParameter = id => id == "ParamHoldFace";
            v2["ParamHoldFace"] = -1f;
            var writes = new List<string>();
            s2.Step(0.5f,
                id => v2.ContainsKey(id) ? (float?)v2[id] : null,
                (id, v) => { v2[id] = v; writes.Add(id); });
            Check(report, "sampler.holdSkipFace", "False|10|-1|5",
                writes.Contains("ParamHoldFace") + "|" + v2["ParamA"].ToString("0.##") + "|"
                + v2["ParamHoldFace"].ToString("0.##") + "|" + v2["ParamManualOnly"].ToString("0.##"));

            // fade: IDLE -> manual -> fallback IDLE, default 1s
            var s3 = new RuntimeMotionSampler(data);
            var v3 = new Dictionary<string, float>
            {
                { "ParamA", 0f }, { "ParamIdleOnly", 0f }, { "ParamManualOnly", 0f }
            };
            s3.Play(0, true);
            Step(s3, 0.2f, v3);
            var idleA = v3["ParamA"];
            var idleOnly = v3["ParamIdleOnly"];
            s3.Play(1, false);
            Check(report, "sampler.fadeStart", "True|2", s3.IsFading + "|" + s3.ActiveLayerCount);
            Step(s3, 0.5f, v3);
            Check(report, "sampler.fadeMid", "True",
                (s3.IsFading && s3.ActiveLayerCount == 2
                    && v3["ParamA"] > idleA && v3["ParamA"] < 10f
                    && v3["ParamManualOnly"] > 0f && v3["ParamManualOnly"] < 5f).ToString());
            Step(s3, 0.6f, v3);
            Check(report, "sampler.fadeEnd", "False|1|True|10|0|5",
                s3.IsFading + "|" + s3.ActiveLayerCount + "|" + s3.IsHolding + "|"
                + v3["ParamA"].ToString("0.##") + "|" + v3["ParamIdleOnly"].ToString("0.##") + "|"
                + v3["ParamManualOnly"].ToString("0.##"));
            s3.PlayIdle();
            Check(report, "sampler.backIdleStart", "True|2", s3.IsFading + "|" + s3.ActiveLayerCount);
            Step(s3, 0.5f, v3);
            Step(s3, 0.7f, v3);
            Check(report, "sampler.backIdleEnd", "False|1|False|IDLE|0",
                s3.IsFading + "|" + s3.ActiveLayerCount + "|" + s3.IsHolding + "|"
                + s3.CurrentActionName + "|" + v3["ParamManualOnly"].ToString("0.##"));
            Check(report, "sampler.backIdleResume", "True",
                (v3["ParamA"] > 0.5f && v3["ParamIdleOnly"] > 0f).ToString());

            // 合成 IDLE（薇薇安）：Scene1 手动播放 → 点 IDLE fade 回程序化（层清空）
            var scene = new RuntimeMotionClipData { Name = "Scene1", Duration = 0.5f, Loop = false, FadeInTime = 1f, FadeOutTime = 1f };
            scene.Curves.Add(new RuntimeMotionCurve { Id = "Param141", Curve = AnimationCurve.Linear(0f, 0f, 0.5f, 10f) });
            var synData = new RuntimeMotionData { IdleIndex = 0, RealCount = 1, SyntheticIdle = true };
            synData.Clips.Add(new RuntimeMotionClipData
            {
                Name = "IDLE", Duration = 0f, Loop = true, IsSyntheticIdle = true,
                FadeInTime = 1f, FadeOutTime = 1f
            });
            synData.Clips.Add(scene);
            var s4 = new RuntimeMotionSampler(synData);
            var v4 = new Dictionary<string, float> { { "Param141", 0f } };
            Check(report, "sampler.synPlay", "True|Scene1|True",
                s4.Play(1, false) + "|" + s4.CurrentActionName + "|" + s4.IsPlaying);
            Step(s4, 0.25f, v4);
            Check(report, "sampler.synMid", "5", v4["Param141"].ToString("0.##"));
            s4.PlayIdle();
            Check(report, "sampler.synBackStart", "True|1|IDLE",
                s4.IsFading + "|" + s4.ActiveLayerCount + "|" + s4.CurrentActionName);
            Step(s4, 0.5f, v4);
            Step(s4, 0.6f, v4);
            Check(report, "sampler.synBackEnd", "False|False|False|0|IDLE",
                s4.HasActiveLayers + "|" + s4.IsPlaying + "|" + s4.IsHolding + "|"
                + v4["Param141"].ToString("0.##") + "|" + s4.CurrentActionName);
        }

        private static void Step(RuntimeMotionSampler sampler, float dt, Dictionary<string, float> values)
        {
            sampler.Step(dt,
                id => values.ContainsKey(id) ? (float?)values[id] : null,
                (id, v) => values[id] = v);
        }

        /// <summary>与 Editor SampleAnimation / 原曲线逐帧对照（真实大肥鱼 IDLE/脱捕、薇薇安 Scene1）。</summary>
        private static void SampleCompareCase(TestReport report)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var dafeiyu = ResolvePackage("DESKPET_M5_DAFEIYU", Path.Combine(root,
                "Logs", "ci", "m5-model", "dafeiyu", "DeepSeek免费公皮", "DeepSeek"));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            if (!Directory.Exists(dafeiyu) || !Directory.Exists(weian))
            {
                Add(report, "compare.packages", "exists", "missing", false);
                return;
            }

            CompareClip(report, "big.IDLE", dafeiyu, "IDLE", true);
            CompareClip(report, "big.脱捕", dafeiyu, "脱捕", false);
            CompareClip(report, "viv.Scene1", weian, "Scene1", false);
        }

        private static void CompareClip(TestReport report, string label, string packageDir,
            string actionName, bool loop)
        {
            var scan = RuntimeMotionScanner.Scan(null, packageDir);
            var data = RuntimeMotionDataBuilder.Build(scan, null);
            var index = data.IndexOf(actionName);
            var clipData = data.ClipAt(index);
            if (clipData == null || !clipData.HasParameterCurves)
            {
                Add(report, "compare." + label, "clip", "missing", false);
                return;
            }

            RuntimeMotionSource source = null;
            for (var i = 0; i < scan.Motions.Count; i++)
            {
                if (scan.Motions[i].Name == actionName) { source = scan.Motions[i]; break; }
            }
            if (source == null || source.Json == null)
            {
                Add(report, "compare." + label, "source", "missing", false);
                return;
            }

            var editorClip = source.Json.ToAnimationClip();
            var root = new GameObject("M5SampleCompare_" + label.Replace(".", "_"));
            try
            {
                var paramsRoot = new GameObject("Parameters");
                paramsRoot.transform.SetParent(root.transform, false);
                var paramIds = new List<string>();
                for (var i = 0; i < clipData.Curves.Count; i++)
                {
                    var id = clipData.Curves[i].Id;
                    if (paramIds.Contains(id)) continue;
                    paramIds.Add(id);
                    var child = new GameObject(id);
                    child.transform.SetParent(paramsRoot.transform, false);
                    var parameter = child.AddComponent<CubismParameter>();
                    parameter.Value = 0f;
                }

                var sampler = new RuntimeMotionSampler(data);
                var values = new Dictionary<string, float>();
                for (var i = 0; i < paramIds.Count; i++) values[paramIds[i]] = 0f;
                sampler.Play(index, loop);

                var frames = Mathf.Max(1, Mathf.RoundToInt(clipData.Duration * 60f));
                var maxErr = 0f;
                var maxErrCurve = 0f;
                var badFrame = -1;
                var badId = string.Empty;
                for (var frame = 1; frame <= frames; frame++)
                {
                    var dt = 1f / 60f;
                    Step(sampler, dt, values);
                    var t = sampler.CurrentTime;
                    editorClip.SampleAnimation(root, t);
                    for (var c = 0; c < clipData.Curves.Count; c++)
                    {
                        var curve = clipData.Curves[c];
                        var child = paramsRoot.transform.Find(curve.Id);
                        var parameter = child != null ? child.GetComponent<CubismParameter>() : null;
                        if (parameter == null) continue;
                        var expected = parameter.Value;
                        var actual = values.TryGetValue(curve.Id, out var v) ? v : 0f;
                        var err = Mathf.Abs(expected - actual);
                        if (err > maxErr)
                        {
                            maxErr = err;
                            badFrame = frame;
                            badId = curve.Id;
                        }
                        var curveErr = Mathf.Abs(curve.Curve.Evaluate(t) - actual);
                        if (curveErr > maxErrCurve) maxErrCurve = curveErr;
                    }
                }

                var ok = maxErr <= 0.002f && maxErrCurve <= 0.0005f;
                Add(report, "compare." + label,
                    "ok=True frames=" + frames,
                    "ok=" + ok + " frames=" + frames + " maxErr=" + maxErr.ToString("F5")
                    + " curveErr=" + maxErrCurve.ToString("F6")
                    + (badFrame >= 0 ? "@f" + badFrame + ":" + badId : string.Empty), ok);
                Debug.Log("CI_M5_SAMPLE_COMPARE clip=" + label + " frames=" + frames
                    + " maxErr=" + maxErr.ToString("F6")
                    + " curveErr=" + maxErrCurve.ToString("F6")
                    + " bad=" + badFrame + ":" + badId + " ok=" + ok);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (editorClip != null) UnityEngine.Object.DestroyImmediate(editorClip);
            }
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static CubismMotion3Json LoadJson(string json)
        {
            return CubismMotion3Json.LoadFrom(json);
        }

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            Add(report, name, expected, actual, expected == actual);
        }

        private static void Add(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new TestCase { name = name, expected = expected, actual = actual, pass = pass });
        }

        private static string JoinNames(List<RuntimeMotionSource> motions)
        {
            var names = new List<string>();
            foreach (var source in motions)
            {
                names.Add(source.Name);
            }
            return string.Join("|", names.ToArray());
        }

        private static RuntimeMotionSource Find(MotionScanResult result, string name)
        {
            foreach (var source in result.Motions)
            {
                if (source.Name == name) return source;
            }
            return null;
        }

        private static void WriteMotion(string path, float duration, params string[] paramIds)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb = new StringBuilder();
            sb.Append("{\"Version\":3,\"Meta\":{\"Duration\":")
                .Append(duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                .Append(",\"Fps\":60.0,\"Loop\":true,\"AreBeziersRestricted\":true,\"CurveCount\":")
                .Append(paramIds.Length).Append("},\"Curves\":[");
            for (var i = 0; i < paramIds.Length; i++)
            {
                if (i > 0) sb.Append(",");
                sb.Append("{\"Target\":\"Parameter\",\"Id\":\"").Append(paramIds[i])
                    .Append("\",\"Segments\":[0,0,0,")
                    .Append(duration.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(",1]}");
            }
            sb.Append("]}");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
