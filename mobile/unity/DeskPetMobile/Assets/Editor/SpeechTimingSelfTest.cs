using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using DeskPet;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    /// <summary>说话口型时长统一：SpeechTiming 纯逻辑与 MouthSync/Story 文本口径自检。</summary>
    public static class SpeechTimingSelfTest
    {
        [Serializable]
        private sealed class CaseResult
        {
            public string name;
            public string expected;
            public string actual;
            public bool pass;
        }

        [Serializable]
        private sealed class Report
        {
            public string startedAt;
            public string finishedAt;
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            var report = new Report { startedAt = DateTime.UtcNow.ToString("o") };
            try
            {
                RunPureCases(report);
                RunMouthCases(report);
                RunBridgeCases(report);
            }
            catch (Exception e)
            {
                Add(report, "exception", "no exception", e.GetType().Name + ": " + e.Message, false);
                Debug.LogException(e);
            }
            finally
            {
                foreach (var mouth in UnityEngine.Object.FindObjectsOfType<MouthSync>())
                {
                    if (mouth != null) UnityEngine.Object.DestroyImmediate(mouth.gameObject);
                }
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

            var jsonPath = Path.Combine(outDir, "speech-timing-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(report, true), new UTF8Encoding(false));
            Debug.Log("CI_SPEECH_TIMING_RESULT ok=" + (report.failed == 0)
                + " total=" + report.total
                + " passed=" + report.passed
                + " failed=" + report.failed
                + " json=" + jsonPath);
            if (report.failed > 0)
            {
                foreach (var item in report.cases)
                {
                    if (!item.pass)
                    {
                        Debug.LogError("CI_SPEECH_TIMING_FAIL " + item.name
                            + " expected=" + item.expected + " actual=" + item.actual);
                    }
                }

                if (Application.isBatchMode) EditorApplication.Exit(2);
                return;
            }

            if (Application.isBatchMode) EditorApplication.Exit(0);
        }

        private static void RunPureCases(Report report)
        {
            Check(report, "count.ten", 10, SpeechTiming.VisibleCharCount("一二三四五六七八九十"));
            Check(report, "count.punct", 3, SpeechTiming.VisibleCharCount("一，二。三…"));
            CheckNear(report, "seconds.ten", 10f / 4.5f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", 4.5f));
            CheckNear(report, "seconds.three", 3f / 4.5f,
                SpeechTiming.SecondsForText("一，二。三…", 4.5f));

            Check(report, "count.empty", 0, SpeechTiming.VisibleCharCount(""));
            Check(report, "count.null", 0, SpeechTiming.VisibleCharCount(null));
            Check(report, "count.whitespace", 0, SpeechTiming.VisibleCharCount(" \t\n\u3000"));
            Check(report, "count.punctOnly", 0,
                SpeechTiming.VisibleCharCount("……！？，。、；：（）「」『』“”‘’"));
            CheckNear(report, "seconds.empty", 0f, SpeechTiming.SecondsForText("", 4.5f));
            CheckNear(report, "seconds.punctOnly", 0f,
                SpeechTiming.SecondsForText("……！？，。", 4.5f));
            Check(report, "ms.punctOnly", 0, SpeechTiming.MsForText("……", 4.5f));

            Check(report, "count.quotes", 5,
                SpeechTiming.VisibleCharCount("「你好」『呀』（喂） “好”"));
            Check(report, "count.ellipsis", 2, SpeechTiming.VisibleCharCount("你…好⋯。"));
            Check(report, "count.emojiOne", 1, SpeechTiming.VisibleCharCount("😀"));
            Check(report, "count.emojiTwo", 2, SpeechTiming.VisibleCharCount("😀😀"));
            Check(report, "count.emojiChinese", 2, SpeechTiming.VisibleCharCount("😀好"));
            Check(report, "count.variation", 1, SpeechTiming.VisibleCharCount("❤️"));
            var tenEmoji = "😀😀😀😀😀😀😀😀😀😀";
            CheckNear(report, "seconds.emojiTen", 10f / 4.5f,
                SpeechTiming.SecondsForText(tenEmoji, 4.5f));

            Check(report, "count.mixed", 12, SpeechTiming.VisibleCharCount("Hello 你好, world!"));
            CheckNear(report, "seconds.mixed", 12f / 4.5f,
                SpeechTiming.SecondsForText("Hello 你好, world!", 4.5f));

            CheckNear(report, "rate.clampLow", 10f / 1.5f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", 0.5f));
            CheckNear(report, "rate.clampHigh", 10f / 8f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", 20f));
            CheckNear(report, "rate.nan", 10f / 4.5f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", float.NaN));
            CheckNear(report, "rate.infinity", 10f / 4.5f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", float.PositiveInfinity));
            CheckNear(report, "rate.zero", 10f / 1.5f,
                SpeechTiming.SecondsForText("一二三四五六七八九十", 0f));

            CheckNear(report, "floor.seconds", 0.25f, SpeechTiming.SecondsForText("好", 8f));
            Check(report, "floor.ms", 250, SpeechTiming.MsForText("好", 8f));
            CheckNear(report, "ceil.seconds", 8f,
                SpeechTiming.SecondsForText(new string('好', 100), 1.5f));
            Check(report, "ceil.ms", 8000,
                SpeechTiming.MsForText(new string('好', 100), 1.5f));

            Check(report, "ms.ten", 2222, SpeechTiming.MsForText("一二三四五六七八九十", 4.5f));
            Check(report, "ms.three", 667, SpeechTiming.MsForText("一，二。三…", 4.5f));
            Check(report, "count.unpairedSurrogate", 0, SpeechTiming.VisibleCharCount("\uD83D"));

            var ten = "一二三四五六七八九十";
            CheckNear(report, "story.fixedHalf", 0.5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, 0.5f));
            CheckNear(report, "story.fixedDefault", 1.5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, 1.5f));
            CheckNear(report, "story.fixedFive", 5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, 5f));
            CheckNear(report, "story.fixedClampLow", 0.5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, 0.1f));
            CheckNear(report, "story.fixedClampHigh", 5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, 9f));
            CheckNear(report, "story.fixedNaN", 1.5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, true, float.NaN));
            CheckNear(report, "story.offRate", 10f / 4.5f,
                SpeechTiming.StorySecondsForText(ten, 4.5f, false, 3f));
            CheckNear(report, "story.offRateClamped", 10f / 2f,
                SpeechTiming.StorySecondsForText(ten, 2f, false, 3f));
            CheckNear(report, "story.empty", 0f,
                SpeechTiming.StorySecondsForText("", 4.5f, true, 1.5f));
            CheckNear(report, "story.punctOnly", 0f,
                SpeechTiming.StorySecondsForText("……！？，。", 4.5f, true, 1.5f));
            CheckNear(report, "story.null", 0f,
                SpeechTiming.StorySecondsForText(null, 4.5f, false, 1.5f));

            Check(report, "ai.empty", 0, SpeechTiming.TalkMsForAiReply("", false, 1.5f));
            Check(report, "ai.punctOnly", 0, SpeechTiming.TalkMsForAiReply("……！？，。", false, 1.5f));
            Check(report, "ai.auto10", 2222, SpeechTiming.TalkMsForAiReply("一二三四五六七八九十", false, 1.5f));
            Check(report, "ai.auto20", 4444,
                SpeechTiming.TalkMsForAiReply("一二三四五六七八九十一二三四五六七八九十", false, 1.5f));
            Check(report, "ai.auto1Floor", 600, SpeechTiming.TalkMsForAiReply("好", false, 1.5f));
            Check(report, "ai.auto100Ceil", 8000,
                SpeechTiming.TalkMsForAiReply(new string('好', 100), false, 1.5f));
            Check(report, "ai.fixedShort", 1000, SpeechTiming.TalkMsForAiReply("好", true, 1f));
            Check(report, "ai.fixedLong", 1000,
                SpeechTiming.TalkMsForAiReply(new string('好', 100), true, 1f));
            Check(report, "ai.fixedClampLow", 500, SpeechTiming.TalkMsForAiReply("好", true, 0.1f));
            Check(report, "ai.fixedClampHigh", 5000, SpeechTiming.TalkMsForAiReply("好", true, 9f));
            Check(report, "ai.fixedNaN", 1500, SpeechTiming.TalkMsForAiReply("好", true, float.NaN));
            Check(report, "ai.fixedDefaultSec", 1500,
                SpeechTiming.TalkMsForAiReply("好", true, SpeechTiming.TalkFixedDefaultSec));
        }

        private static void RunMouthCases(Report report)
        {
            var go = new GameObject("speech-timing-mouth");
            var mouth = go.AddComponent<MouthSync>();
            mouth.Rate = 0.5f;
            CheckNear(report, "mouth.rateLow", 1.5f, mouth.Rate);
            mouth.Rate = 20f;
            CheckNear(report, "mouth.rateHigh", 8f, mouth.Rate);
            mouth.Rate = float.NaN;
            CheckNear(report, "mouth.rateNaN", 4.5f, mouth.Rate);
            mouth.Rate = 4.5f;

            var ten = "一二三四五六七八九十";
            var tenSeconds = SpeechTiming.SecondsForText(ten, mouth.Rate);
            var spoken = mouth.Speak(ten, tenSeconds);
            CheckNear(report, "mouth.speakReturn", tenSeconds, spoken);
            CheckNear(report, "mouth.lastSpoken", tenSeconds, mouth.LastSpokenSeconds);
            Check(report, "mouth.talking", true, mouth.IsTalking);
            mouth.Stop();
            CheckNear(report, "mouth.stopClearsLast", 0f, mouth.LastSpokenSeconds);
            Check(report, "mouth.silentPunct", 0f, mouth.Speak("……", 1f));
            Check(report, "mouth.silentZzz", 0f, mouth.Speak("Zzz…", 1f));
            Check(report, "mouth.normalSpeak", 1f, mouth.Speak("你好", 1f));
            mouth.Stop();

            CheckNear(report, "mouth.storyQuote", 3f / 4.5f,
                mouth.SpeakStory("旁白。\n「一，二。三…」"));
            Check(report, "mouth.storyNarration", 0f, mouth.SpeakStory("只有旁白。"));
            Check(report, "mouth.storySilentPunct", 0f, mouth.SpeakStory("「……」"));
            CheckNear(report, "mouth.storyTen", 10f / 4.5f,
                mouth.SpeakStory("她笑了笑。「一二三四五六七八九十」"));
            var storySettings = SettingsStore.Current;
            if (storySettings != null)
            {
                var oldFixedOn = storySettings.talkFixedOn;
                var oldFixedSec = storySettings.talkFixedSec;
                var oldRate = mouth.Rate;
                try
                {
                    mouth.Rate = 4.5f;
                    storySettings.talkFixedOn = true;
                    storySettings.talkFixedSec = 1f;
                    CheckNear(report, "mouth.storyFixed1", 1f,
                        mouth.SpeakStory("旁白。「一二三四五六七八九十」"));
                    CheckNear(report, "mouth.storyFixedNodeNarration", 0f,
                        mouth.SpeakStory("只有旁白。"));
                    CheckNear(report, "mouth.storyFixedPunct", 0f,
                        mouth.SpeakStory("「……」"));
                    storySettings.talkFixedSec = 3f;
                    CheckNear(report, "mouth.storyFixed3", 3f,
                        mouth.SpeakStory("「好」"));
                    CheckNear(report, "mouth.storyFixedRateUnchanged", 4.5f, mouth.Rate);
                    storySettings.talkFixedOn = false;
                    CheckNear(report, "mouth.storyOffRate", 3f / 4.5f,
                        mouth.SpeakStory("旁白。「一二三」"));
                    CheckNear(report, "mouth.storyOffRateUnchanged", 4.5f, mouth.Rate);
                }
                finally
                {
                    storySettings.talkFixedOn = oldFixedOn;
                    storySettings.talkFixedSec = oldFixedSec;
                    mouth.Rate = oldRate;
                }
            }
            Check(report, "mouth.countMatchesTiming", SpeechTiming.VisibleCharCount("你好，呀。"),
                MouthSync.CountSpeakableChars("你好，呀。"));
            Check(report, "mouth.zzzStillSilent", true, MouthSync.IsSilentText("Zzz…"));
            Check(report, "mouth.notSilentZzzPunct", false, MouthSync.IsSilentText("Zzz。）"));
            UnityEngine.Object.DestroyImmediate(go);
        }

        private static void RunBridgeCases(Report report)
        {
            Check(report, "prompt.ten", 2222,
                PromptBuilder.TalkMsForAiReply("一二三四五六七八九十", false, 1.5f));
            Check(report, "prompt.punct", 667,
                PromptBuilder.TalkMsForAiReply("一，二。三…", false, 1.5f));
            Check(report, "prompt.empty", 0, PromptBuilder.TalkMsForAiReply("……！？", false, 1.5f));
            Check(report, "prompt.oneFloor", 600, PromptBuilder.TalkMsForAiReply("好", false, 8f));
            Check(report, "prompt.fixed", 1000, PromptBuilder.TalkMsForAiReply("好", true, 1f));

            var go = new GameObject("speech-timing-interact");
            var mouth = go.AddComponent<MouthSync>();
            mouth.Rate = 4.2f;
            var interact = go.AddComponent<PetInteract>();
            var method = typeof(PetInteract).GetMethod("SecondsForSpeech",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var seconds = method != null && method.Invoke(interact, new object[] { "一，二。三…" }) is float f
                ? f
                : -1f;
            CheckNear(report, "interact.secondsFromText", 3f / 4.2f, seconds);
            UnityEngine.Object.DestroyImmediate(go);
        }

        private static void Check(Report report, string name, int expected, int actual)
        {
            Add(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void Check(Report report, string name, float expected, float actual)
        {
            Add(report, name, expected.ToString("F4"), actual.ToString("F4"),
                Mathf.Abs(expected - actual) < 0.0001f);
        }

        private static void Check(Report report, string name, bool expected, bool actual)
        {
            Add(report, name, expected.ToString(), actual.ToString(), expected == actual);
        }

        private static void CheckNear(Report report, string name, float expected, float actual)
        {
            Add(report, name, expected.ToString("F4"), actual.ToString("F4"),
                Mathf.Abs(expected - actual) < 0.001f);
        }

        private static void Add(Report report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new CaseResult { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
