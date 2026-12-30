using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using DeskPet;
using DeskPet.Story;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// 聊天记录管理自检：旧历史迁移、多会话隔离/切换/删除/上限、live 200 + 归档追加/清理/宽容读、
    /// 当前会话导出/导入校验（模型不匹配/非法 JSON/写入失败回滚）、设置弹层聊天记录 UI、
    /// 收发增量渲染/智能滚底/头像复用。
    /// </summary>
    public static class ChatSessionsSelfTest
    {
        private const string PortraitScene = "Assets/Scenes/PetPortrait.unity";

        [Serializable]
        private sealed class CaseResult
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
            public int total;
            public int passed;
            public int failed;
            public List<CaseResult> cases = new List<CaseResult>();
        }

        private static readonly TestReport Report = new TestReport();
        private static string _workDir = string.Empty;

        public static void Run()
        {
            var outDir = Path.Combine(Application.dataPath, "..", "Logs", "ci");
            Directory.CreateDirectory(outDir);
            _workDir = Path.Combine(outDir, "chat-sessions-tests");
            if (Directory.Exists(_workDir)) Directory.Delete(_workDir, true);
            Directory.CreateDirectory(_workDir);
            Report.startedAt = DateTime.UtcNow.ToString("o");
            Report.workDir = _workDir;
            Report.cases.Clear();

            try
            {
                RunStoreCases(Report, Path.Combine(_workDir, "store"));
                RunTransferCases(Report, Path.Combine(_workDir, "transfer"));
                RunRenameCases(Report, Path.Combine(_workDir, "rename"));
                RunUiCases(Report, Path.Combine(_workDir, "ui"));
            }
            catch (Exception e)
            {
                AddCase(Report, "exception", "no exception",
                    e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace, false);
                Debug.LogException(e);
            }
            finally
            {
                ChatSessionState.SetActive(false);
                ChatConfigStore.ResetTestHooks();
                ChatConfigStore.ResetDataRootForTest();
                ChatRecordTransfer.ResetTestHooks();
                AiLabelStore.ResetTestHooks();
                AiLabelStore.ClearFilePathForTest();
                SettingsStore.ResetTestHooks();
                SettingsStore.ClearFilePathForTest();
                PetModeGuard.Exit(PetModeGuardKind.Chat);
                PetModeGuard.Exit(PetModeGuardKind.Story);
                PetModeGuard.ClearPendingForTest();
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            Report.finishedAt = DateTime.UtcNow.ToString("o");
            Report.total = Report.cases.Count;
            Report.passed = 0;
            Report.failed = 0;
            for (var i = 0; i < Report.cases.Count; i++)
            {
                if (Report.cases[i].pass) Report.passed++;
                else Report.failed++;
            }

            var jsonPath = Path.Combine(outDir, "chat-sessions-selftest.json");
            File.WriteAllText(jsonPath, JsonUtility.ToJson(Report, true), new UTF8Encoding(false));
            Debug.Log("CI_CHAT_SESSIONS_RESULT ok=" + (Report.failed == 0)
                + " total=" + Report.total
                + " passed=" + Report.passed
                + " failed=" + Report.failed
                + " json=" + jsonPath);
        }

        // ------------------------------------------------------------------ 纯存储用例

        private static void RunStoreCases(TestReport report, string workDir)
        {
            ResetRoot(Path.Combine(workDir, "migration"));
            var legacyModel = "legacy-model";
            var legacyMessages = new List<ChatMessage>();
            legacyMessages.Add(new ChatMessage("assistant", "旧开场白"));
            for (var i = 0; i < 228; i++)
            {
                legacyMessages.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "旧记录" + i));
            }

            // 228 + 1 + 228 = 457? 实际由循环构造：先放 1 条 greeting 再 228 条 = 229 条（多出 29 条归档）
            File.WriteAllText(ChatConfigStore.HistoryPath(legacyModel),
                JsonUtility.ToJson(new ChatHistoryFile { modelId = legacyModel, messages = legacyMessages }, true),
                new UTF8Encoding(false));
            var migrated = ChatConfigStore.EnsureModelSessions(legacyModel);
            Check(report, "mig.sessionsOne", 1, migrated.sessions.Count);
            Check(report, "mig.sessionId", "s1", migrated.sessions[0].id);
            Check(report, "mig.title", "旧记录0", migrated.sessions[0].title);
            Check(report, "mig.metaFileExists", true,
                File.Exists(ChatConfigStore.SessionsPath(legacyModel)));
            var legacyFull = ChatConfigStore.LoadCurrentFullHistory(legacyModel);
            Check(report, "mig.totalCount", legacyMessages.Count, legacyFull.Count);
            Check(report, "mig.firstKept", "旧开场白", legacyFull[0].content);
            Check(report, "mig.lastKept", legacyMessages[legacyMessages.Count - 1].content,
                legacyFull[legacyFull.Count - 1].content);
            Check(report, "mig.live200", 200, ChatConfigStore.LoadHistory(legacyModel).Count);
            Check(report, "mig.archiveOverflow", legacyMessages.Count - 200,
                ChatConfigStore.LoadArchiveMessages(legacyModel, "s1").Count);
            Check(report, "mig.oldFileKept", true,
                File.Exists(ChatConfigStore.HistoryPath(legacyModel)));

            // 300 条旧历史迁移：200 live + 100 归档
            ResetRoot(Path.Combine(workDir, "migration300"));
            var bigModel = "legacy-big";
            var old300 = new List<ChatMessage>();
            for (var i = 0; i < 300; i++)
            {
                old300.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "旧300-" + i));
            }

            File.WriteAllText(ChatConfigStore.HistoryPath(bigModel),
                JsonUtility.ToJson(new ChatHistoryFile { modelId = bigModel, messages = old300 }, true),
                new UTF8Encoding(false));
            ChatConfigStore.EnsureModelSessions(bigModel);
            var full300 = ChatConfigStore.LoadCurrentFullHistory(bigModel);
            Check(report, "mig300.total", 300, full300.Count);
            Check(report, "mig300.order", true,
                full300[0].content == "旧300-0" && full300[299].content == "旧300-299");
            Check(report, "mig300.archive", 100,
                ChatConfigStore.LoadArchiveMessages(bigModel, "s1").Count);

            // 多会话 / 标题 / 切换 / 隔离 / 持久化
            ResetRoot(Path.Combine(workDir, "sessions"));
            var modelA = "model-A";
            var modelB = "model-B";
            var seedA = new List<ChatMessage>
            {
                new ChatMessage("user", "第一句话   很长很长很长很长很长很长很长"),
                new ChatMessage("assistant", "收到")
            };
            ChatConfigStore.SaveHistory(modelA, seedA);
            var sessionsA = ChatConfigStore.ListSessions(modelA);
            Check(report, "sess.initialOne", 1, sessionsA.Count);
            Check(report, "sess.titleFromUser", true,
                sessionsA[0].title.StartsWith("第一句话 很长", StringComparison.Ordinal)
                && sessionsA[0].title.EndsWith("…", StringComparison.Ordinal)
                && sessionsA[0].title.Length <= ChatConfigStore.SessionTitleMaxLength);

            ChatSessionInfo created;
            string error;
            var createdRes = ChatConfigStore.CreateSession(modelA, out created, out error);
            Check(report, "sess.createOk", true, createdRes == ChatSessionOpResult.Ok && created != null);
            Check(report, "sess.newId", "s2", created != null ? created.id : string.Empty);
            Check(report, "sess.newTitle", ChatConfigStore.DefaultSessionTitle, created != null ? created.title : string.Empty);
            Check(report, "sess.currentIsNew", "s2", ChatConfigStore.CurrentSessionId(modelA));
            Check(report, "sess.emptyNew", 0, ChatConfigStore.LoadHistory(modelA).Count);
            ChatConfigStore.SaveHistory(modelA, new List<ChatMessage>
            {
                new ChatMessage("user", "第二会话")
            });
            Check(report, "sess.secondTitle", "第二会话", ChatConfigStore.CurrentSessionInfo(modelA).title);
            ChatConfigStore.SaveHistory(modelB, new List<ChatMessage>
            {
                new ChatMessage("user", "B模型消息")
            });
            Check(report, "sess.isolationB", 1, ChatConfigStore.ListSessions(modelB).Count);
            Check(report, "sess.isolationBHist", "B模型消息", ChatConfigStore.LoadHistory(modelB)[0].content);
            Check(report, "sess.isolationAOld", 2, ChatConfigStore.LoadSessionHistory(modelA, "s1").Count);
            Check(report, "sess.isolationANew", 1, ChatConfigStore.LoadSessionHistory(modelA, "s2").Count);

            var switchRes = ChatConfigStore.SwitchSession(modelA, "s1");
            Check(report, "sess.switchOk", true, switchRes == ChatSessionOpResult.Ok);
            Check(report, "sess.switchCurrent", "s1", ChatConfigStore.CurrentSessionId(modelA));
            Check(report, "sess.switchHist", "第一句话   很长很长很长很长很长很长很长",
                ChatConfigStore.LoadHistory(modelA)[0].content);
            Check(report, "sess.switchReload", "s1",
                ChatConfigStore.EnsureModelSessions(modelA).currentSessionId);
            Check(report, "sess.switchBad", ChatSessionOpResult.NotFound,
                ChatConfigStore.SwitchSession(modelA, "missing"));

            // 删除非当前、删除当前、删除最后一个
            Check(report, "sess.deleteNonCurrent", ChatSessionOpResult.Ok,
                ChatConfigStore.DeleteSession(modelA, "s2"));
            Check(report, "sess.deleteNonCurrentKept", "s1", ChatConfigStore.CurrentSessionId(modelA));
            Check(report, "sess.deleteNonCurrentFileGone", false,
                File.Exists(ChatConfigStore.SessionLivePath(modelA, "s2")));
            Check(report, "sess.modelBKept", 1, ChatConfigStore.ListSessions(modelB).Count);

            ChatConfigStore.CreateSession(modelA, out created, out error);
            var secondId = created.id;
            ChatConfigStore.SwitchSession(modelA, secondId);
            ChatConfigStore.SwitchSession(modelA, "s1");
            var delCurrent = ChatConfigStore.DeleteSession(modelA, "s1");
            Check(report, "sess.deleteCurrentOk", ChatSessionOpResult.Ok, delCurrent);
            Check(report, "sess.deleteCurrentSwitches", secondId, ChatConfigStore.CurrentSessionId(modelA));
            Check(report, "sess.deleteCurrentHistKept", 0, ChatConfigStore.LoadHistory(modelA).Count);

            var delLast = ChatConfigStore.DeleteSession(modelA, secondId);
            Check(report, "sess.deleteLastOk", ChatSessionOpResult.Ok, delLast);
            Check(report, "sess.deleteLastReplacement", "s3", ChatConfigStore.CurrentSessionId(modelA));
            Check(report, "sess.deleteLastEmpty", 0, ChatConfigStore.LoadHistory(modelA).Count);
            Check(report, "sess.deleteLastFileGone", false,
                File.Exists(ChatConfigStore.SessionLivePath(modelA, secondId)));
            Check(report, "sess.deleteLastNewFile", true,
                File.Exists(ChatConfigStore.SessionLivePath(modelA, "s3")));

            // 元数据损坏：从 .bak 恢复
            var metaPath = ChatConfigStore.SessionsPath(modelA);
            File.WriteAllText(metaPath, "{ broken", new UTF8Encoding(false));
            var recovered = ChatConfigStore.EnsureModelSessions(modelA);
            Check(report, "sess.metaBackupRecover", true,
                recovered.sessions.Count == 1 && recovered.sessions[0].id == "s3"
                && recovered.currentSessionId == "s3");

            // 上限 50
            ResetRoot(Path.Combine(workDir, "limit"));
            var limitModel = "limit-model";
            ChatConfigStore.EnsureModelSessions(limitModel);
            var createdCount = 1;
            for (var i = 1; i < ChatConfigStore.MaxSessionsPerModel; i++)
            {
                if (ChatConfigStore.CreateSession(limitModel, out created, out error) == ChatSessionOpResult.Ok)
                {
                    createdCount++;
                }
            }

            Check(report, "sess.limitReached", ChatConfigStore.MaxSessionsPerModel, createdCount);
            var beforeLimitCurrent = ChatConfigStore.CurrentSessionId(limitModel);
            var limitBefore = ChatConfigStore.ListSessions(limitModel).Count;
            var limitRes = ChatConfigStore.CreateSession(limitModel, out created, out error);
            Check(report, "sess.limitResult", ChatSessionOpResult.LimitReached, limitRes);
            Check(report, "sess.limitError", true, !string.IsNullOrEmpty(error) && error.Contains("上限"));
            Check(report, "sess.limitNoAdd", limitBefore, ChatConfigStore.ListSessions(limitModel).Count);
            Check(report, "sess.limitCurrentKept", beforeLimitCurrent, ChatConfigStore.CurrentSessionId(limitModel));

            // 归档追加 / 清理 / 删除 / 失败不破坏旧数据 / 宽容读
            ResetRoot(Path.Combine(workDir, "archive"));
            var archModel = "arch-model";
            var m250 = new List<ChatMessage>();
            for (var i = 0; i < 250; i++)
            {
                m250.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "归档" + i));
            }

            ChatConfigStore.SaveHistory(archModel, m250);
            var live1 = ChatConfigStore.LoadHistory(archModel);
            var arch1 = ChatConfigStore.LoadArchiveMessages(archModel, "s1");
            Check(report, "arch.initialLive", 200, live1.Count);
            Check(report, "arch.initialHead", "归档50", live1[0].content);
            Check(report, "arch.initialArchive", 50, arch1.Count);
            Check(report, "arch.initialArchiveHead", "归档0", arch1[0].content);
            Check(report, "arch.fullOrder", true,
                ChatConfigStore.LoadCurrentFullHistory(archModel).Count == 250);
            Check(report, "arch.archiveFile", true,
                File.Exists(ChatConfigStore.SessionArchivePath(archModel, "s1")));

            var next251 = new List<ChatMessage>(live1);
            next251.Add(new ChatMessage("assistant", "归档250"));
            ChatConfigStore.SaveHistory(archModel, next251);
            var live2 = ChatConfigStore.LoadHistory(archModel);
            var arch2 = ChatConfigStore.LoadArchiveMessages(archModel, "s1");
            Check(report, "arch.appendLive", 200, live2.Count);
            Check(report, "arch.appendHead", "归档51", live2[0].content);
            Check(report, "arch.appendTail", "归档250", live2[199].content);
            Check(report, "arch.appendArchive", 51, arch2.Count);
            Check(report, "arch.appendArchiveTail", "归档50", arch2[50].content);
            Check(report, "arch.appendFullCount", 251, ChatConfigStore.LoadCurrentFullHistory(archModel).Count);

            // 追加失败：现有 live/archive 不被破坏
            ChatConfigStore.TestFailStep = step => step == "archiveAppend";
            var failList = new List<ChatMessage>(live2);
            failList.Add(new ChatMessage("user", "追加失败消息"));
            ChatConfigStore.SaveHistory(archModel, failList);
            var liveAfterFail = ChatConfigStore.LoadHistory(archModel);
            var archAfterFail = ChatConfigStore.LoadArchiveMessages(archModel, "s1");
            Check(report, "arch.appendFailLiveKept", 200, liveAfterFail.Count);
            Check(report, "arch.appendFailHeadKept", "归档51", liveAfterFail[0].content);
            Check(report, "arch.appendFailTailKept", "归档250", liveAfterFail[199].content);
            Check(report, "arch.appendFailArchiveKept", 51, archAfterFail.Count);
            ChatConfigStore.ResetTestHooks();

            // 归档单行损坏宽容读
            var archPath = ChatConfigStore.SessionArchivePath(archModel, "s1");
            File.AppendAllText(archPath, "{坏行\n", new UTF8Encoding(false));
            Check(report, "arch.tolerantRead", 51,
                ChatConfigStore.LoadArchiveMessages(archModel, "s1").Count);

            // 清空只清当前会话 live + 归档
            ChatConfigStore.CreateSession(archModel, out created, out error);
            var s2 = created.id;
            var m210 = new List<ChatMessage>();
            for (var i = 0; i < 210; i++) m210.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "二会话" + i));
            ChatConfigStore.SaveHistory(archModel, m210);
            ChatConfigStore.SwitchSession(archModel, "s1");
            ChatConfigStore.ClearCurrentSession(archModel);
            Check(report, "arch.clearLive", 0, ChatConfigStore.LoadHistory(archModel).Count);
            Check(report, "arch.clearArchive", 0, ChatConfigStore.LoadArchiveMessages(archModel, "s1").Count);
            Check(report, "arch.clearArchiveFileGone", false,
                File.Exists(ChatConfigStore.SessionArchivePath(archModel, "s1")));
            Check(report, "arch.clearTitleReset", ChatConfigStore.DefaultSessionTitle,
                ChatConfigStore.CurrentSessionInfo(archModel).title);
            Check(report, "arch.clearKeptId", "s1", ChatConfigStore.CurrentSessionId(archModel));
            Check(report, "arch.clearOtherKept", 210,
                ChatConfigStore.LoadCurrentFullHistory(archModel).Count == 0
                && ChatConfigStore.LoadSessionHistory(archModel, s2).Count == 200
                && ChatConfigStore.LoadArchiveMessages(archModel, s2).Count == 10
                ? 210 : 0);
            Check(report, "arch.clearOtherFull", 210,
                ChatConfigStore.LoadSessionHistory(archModel, s2).Count
                + ChatConfigStore.LoadArchiveMessages(archModel, s2).Count);

            ChatConfigStore.SwitchSession(archModel, s2);
            ChatConfigStore.DeleteSession(archModel, s2);
            Check(report, "arch.deleteArchiveFileGone", false,
                File.Exists(ChatConfigStore.SessionArchivePath(archModel, s2)));
            Check(report, "arch.deleteLiveGone", false,
                File.Exists(ChatConfigStore.SessionLivePath(archModel, s2)));

            // 发送阶段存储失败：可读错误返回、busy 释放、旧历史不变
            ResetRoot(Path.Combine(workDir, "service-fail"));
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1", apiKey = "sk-svc-test", model = "svc-model"
            });
            ChatConfigStore.SaveHistory("svc-fail", new List<ChatMessage>
            {
                new ChatMessage("user", "旧消息")
            });
            var service = new ChatService();
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            var failedStart = service.StartSend("新消息", new ChatRequestContext { ModelId = "svc-fail" });
            ChatConfigStore.ResetTestHooks();
            Check(report, "svc.saveFailRejected", true,
                !failedStart.Accepted && failedStart.ImmediateOutcome != null
                && failedStart.ImmediateOutcome.Error == ChatTexts.HistorySaveFailed);
            Check(report, "svc.saveFailBusyFree", false, service.Busy);
            Check(report, "svc.saveFailHistoryKept", "旧消息",
                ChatConfigStore.LoadHistory("svc-fail")[0].content);
            Check(report, "svc.saveFailCountKept", 1, ChatConfigStore.LoadHistory("svc-fail").Count);
        }

        // ------------------------------------------------------------------ 导出/导入用例

        private static void RunTransferCases(TestReport report, string workDir)
        {
            ResetRoot(Path.Combine(workDir, "transfer-root"));
            var model = "transfer-model";
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1",
                apiKey = "sk-export-secret-must-not-leak",
                model = "transfer-llm"
            });
            ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = model,
                persona = new ChatPersona { name = "秘密人设", desc = "秘密描述" }
            });
            var messages = new List<ChatMessage>();
            for (var i = 0; i < 230; i++)
            {
                messages.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "导出消息" + i));
            }

            ChatConfigStore.SaveHistory(model, messages);
            var session = ChatConfigStore.CurrentSessionInfo(model);
            var exportJson = ChatRecordTransfer.BuildExportJson(model, "导出模型");
            var parsed = MiniJson.Parse(exportJson) as Dictionary<string, object>;
            Check(report, "export.root", true, parsed != null);
            Check(report, "export.keys", true, parsed != null && parsed.Count == 8
                && parsed.ContainsKey("version") && parsed.ContainsKey("modelId")
                && parsed.ContainsKey("modelName") && parsed.ContainsKey("sessionId")
                && parsed.ContainsKey("title") && parsed.ContainsKey("manualTitle")
                && parsed.ContainsKey("exportedAt") && parsed.ContainsKey("messages"));
            Check(report, "export.manualTitleDefaultFalse", true,
                parsed != null && parsed["manualTitle"] is bool && !(bool)parsed["manualTitle"]);
            Check(report, "export.modelId", model, parsed != null ? MiniJson.AsString(parsed["modelId"]) : string.Empty);
            Check(report, "export.modelName", "导出模型", parsed != null ? MiniJson.AsString(parsed["modelName"]) : string.Empty);
            Check(report, "export.sessionId", session.id, parsed != null ? MiniJson.AsString(parsed["sessionId"]) : string.Empty);
            Check(report, "export.title", session.title, parsed != null ? MiniJson.AsString(parsed["title"]) : string.Empty);
            Check(report, "export.noSecret", false,
                exportJson.Contains("sk-export-secret-must-not-leak")
                || exportJson.Contains("秘密人设") || exportJson.Contains("秘密描述")
                || exportJson.Contains("llm.json") || exportJson.Contains("chat-archive"));
            var msgArray = parsed != null ? MiniJson.AsArray(parsed["messages"]) : null;
            Check(report, "export.msgCount", 230, msgArray != null ? msgArray.Count : 0);
            Check(report, "export.order", true, msgArray != null && msgArray.Count == 230
                && MiniJson.AsObject(msgArray[0])["content"].ToString() == "导出消息0"
                && MiniJson.AsObject(msgArray[229])["content"].ToString() == "导出消息229");
            var firstKeys = msgArray != null ? MiniJson.AsObject(msgArray[0]) : null;
            Check(report, "export.msgSchema", true, firstKeys != null && firstKeys.Count == 2
                && firstKeys.ContainsKey("role") && firstKeys.ContainsKey("content"));
            var fileName = ChatRecordTransfer.BuildFileName("导出 模型/甲", "聊天 标题", new DateTime(2026, 12, 20, 12, 34, 56));
            Check(report, "export.fileName", true,
                fileName.StartsWith("chat-") && fileName.EndsWith(".json")
                && fileName.Contains("20261220-123456")
                && fileName.IndexOf('/') < 0 && fileName.IndexOf('\\') < 0 && fileName.IndexOf(':') < 0);

            // 校验：合法导出
            var audited = ChatRecordTransfer.AuditImport(exportJson, model);
            Check(report, "audit.valid", ChatRecordImportStatus.Ok, audited.Status);
            Check(report, "audit.validCount", 230, audited.Messages.Count);

            // 导入到另一个当前会话：保留当前 id、不新建、不影响其它会话
            ChatSessionInfo created;
            string error;
            ChatConfigStore.CreateSession(model, out created, out error);
            var targetId = created.id;
            ChatConfigStore.SaveHistory(model, new List<ChatMessage>
            {
                new ChatMessage("user", "将被替换的旧消息")
            });
            Check(report, "import.beforeCount", 2, ChatConfigStore.ListSessions(model).Count);
            var applyOk = ChatRecordTransfer.ApplyImport(model, audited);
            Check(report, "import.applyOk", true, applyOk);
            Check(report, "import.sessionIdKept", targetId, ChatConfigStore.CurrentSessionId(model));
            Check(report, "import.noNewSession", 2, ChatConfigStore.ListSessions(model).Count);
            Check(report, "import.fullCount", 230, ChatConfigStore.LoadCurrentFullHistory(model).Count);
            Check(report, "import.live200", 200, ChatConfigStore.LoadHistory(model).Count);
            Check(report, "import.archive30", 30,
                ChatConfigStore.LoadArchiveMessages(model, targetId).Count);
            var importedFull = ChatConfigStore.LoadCurrentFullHistory(model);
            Check(report, "import.order", true,
                importedFull[0].content == "导出消息0" && importedFull[229].content == "导出消息229"
                && importedFull[29].content == "导出消息29" && importedFull[30].content == "导出消息30");
            Check(report, "import.titleUpdated", session.title, ChatConfigStore.CurrentSessionInfo(model).title);
            Check(report, "import.otherSessionKept", 230,
                ChatConfigStore.LoadCurrentFullHistory(model).Count == 230
                && ChatConfigStore.LoadSessionHistory(model, "s1").Count == 200 ? 230 : 0);
            Check(report, "import.otherS1Count", 230,
                ChatConfigStore.LoadSessionHistory(model, "s1").Count
                + ChatConfigStore.LoadArchiveMessages(model, "s1").Count);

            // 标题为空保留当前标题
            var keepTitleAudit = ChatRecordTransfer.AuditImport(
                BuildExportJson(model, "其他标题", session.title, 3, "保留标题"), model);
            var oldTitle = ChatConfigStore.CurrentSessionInfo(model).title;
            Check(report, "import.emptyTitleOk", ChatRecordImportStatus.Ok, keepTitleAudit.Status);
            keepTitleAudit.Title = string.Empty;
            Check(report, "import.emptyTitleApply", true, ChatRecordTransfer.ApplyImport(model, keepTitleAudit));
            Check(report, "import.emptyTitleKept", oldTitle, ChatConfigStore.CurrentSessionInfo(model).title);

            // 模型不匹配阻止
            var mismatchAudit = ChatRecordTransfer.AuditImport(exportJson, "another-model");
            Check(report, "mismatch.status", ChatRecordImportStatus.ModelMismatch, mismatchAudit.Status);
            Check(report, "mismatch.message", true,
                mismatchAudit.Error.Contains("不匹配") && mismatchAudit.Error.Contains("导出模型"));
            Check(report, "mismatch.applyBlocked", false,
                ChatRecordTransfer.ApplyImport(model, mismatchAudit));
            var afterMismatch = ChatConfigStore.LoadCurrentFullHistory(model);
            Check(report, "mismatch.unchanged", 3, afterMismatch.Count);

            // 非法输入表
            var beforeInvalid = ChatConfigStore.LoadCurrentFullHistory(model);
            var beforeInvalidTitle = ChatConfigStore.CurrentSessionInfo(model).title;
            var beforeSessions = ChatConfigStore.ListSessions(model).Count;
            var invalidCases = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("empty", string.Empty),
                new KeyValuePair<string, string>("badJson", "{ bad"),
                new KeyValuePair<string, string>("arrayRoot", "[]"),
                new KeyValuePair<string, string>("emptyObj", "{}"),
                new KeyValuePair<string, string>("badVersion", "{\"version\":2,\"modelId\":\"transfer-model\",\"messages\":[]}"),
                new KeyValuePair<string, string>("noModel", "{\"version\":1,\"messages\":[]}"),
                new KeyValuePair<string, string>("noMessages", "{\"version\":1,\"modelId\":\"transfer-model\"}"),
                new KeyValuePair<string, string>("messagesObj", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":{}}"),
                new KeyValuePair<string, string>("msgNotObj", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[1]}"),
                new KeyValuePair<string, string>("badRole", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[{\"role\":\"system\",\"content\":\"x\"}]}"),
                new KeyValuePair<string, string>("noContent", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[{\"role\":\"user\"}]}"),
                new KeyValuePair<string, string>("contentNum", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[{\"role\":\"user\",\"content\":1}]}"),
                new KeyValuePair<string, string>("titleLong", "{\"version\":1,\"modelId\":\"transfer-model\",\"title\":\"" + new string('t', 129) + "\",\"messages\":[]}"),
                new KeyValuePair<string, string>("contentLong", "{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[{\"role\":\"user\",\"content\":\"" + new string('c', ChatConfigStore.MaxImportMessageLength + 1) + "\"}]}")
            };
            var invalidPass = true;
            var invalidDetail = string.Empty;
            for (var i = 0; i < invalidCases.Count; i++)
            {
                var audit = ChatRecordTransfer.AuditImport(invalidCases[i].Value, model);
                if (audit.Status != ChatRecordImportStatus.Invalid || ChatRecordTransfer.ApplyImport(model, audit))
                {
                    invalidPass = false;
                    invalidDetail = invalidCases[i].Key + ":" + audit.Status;
                    break;
                }
            }

            Check(report, "invalid.table", invalidPass, invalidDetail);
            var tooMany = new StringBuilder();
            tooMany.Append("{\"version\":1,\"modelId\":\"transfer-model\",\"messages\":[");
            for (var i = 0; i < ChatConfigStore.MaxImportMessages + 1; i++)
            {
                if (i > 0) tooMany.Append(',');
                tooMany.Append("{\"role\":\"user\",\"content\":\"x\"}");
            }

            tooMany.Append("]}");
            var tooManyAudit = ChatRecordTransfer.AuditImport(tooMany.ToString(), model);
            Check(report, "invalid.tooMany", ChatRecordImportStatus.Invalid, tooManyAudit.Status);
            var huge = new string('a', ChatConfigStore.MaxImportBytes + 1024);
            Check(report, "invalid.tooLarge", ChatRecordImportStatus.TooLarge,
                ChatRecordTransfer.AuditImport(huge, model).Status);
            var afterInvalid = ChatConfigStore.LoadCurrentFullHistory(model);
            Check(report, "invalid.unchanged", true,
                afterInvalid.Count == beforeInvalid.Count
                && afterInvalid[0].content == beforeInvalid[0].content
                && ChatConfigStore.CurrentSessionInfo(model).title == beforeInvalidTitle
                && ChatConfigStore.ListSessions(model).Count == beforeSessions);

            // 写入失败回滚
            var validBig = ChatRecordTransfer.AuditImport(
                BuildExportJson(model, "回滚标题", "回滚标题", 230, "回滚消息"), model);
            Check(report, "rollback.auditOk", ChatRecordImportStatus.Ok, validBig.Status);
            var rollbackBefore = ChatConfigStore.LoadCurrentFullHistory(model);
            var rollbackTitle = ChatConfigStore.CurrentSessionInfo(model).title;
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            var rollbackApply = ChatRecordTransfer.ApplyImport(model, validBig);
            ChatConfigStore.ResetTestHooks();
            var rollbackAfter = ChatConfigStore.LoadCurrentFullHistory(model);
            Check(report, "rollback.applyFalse", false, rollbackApply);
            Check(report, "rollback.historyKept", rollbackBefore.Count, rollbackAfter.Count);
            Check(report, "rollback.contentKept", rollbackBefore[0].content, rollbackAfter[0].content);
            Check(report, "rollback.titleKept", rollbackTitle, ChatConfigStore.CurrentSessionInfo(model).title);
            Check(report, "rollback.archiveKept", 0,
                ChatConfigStore.LoadArchiveMessages(model, ChatConfigStore.CurrentSessionId(model)).Count);
        }

        private static void RunRenameCases(TestReport report, string workDir)
        {
            ResetRoot(Path.Combine(workDir, "rename-root"));
            var model = "rename-model";
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = "http://127.0.0.1:9/v1",
                apiKey = "sk-rename-secret",
                model = "rename-llm"
            });
            ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = model,
                bgPreset = "dark",
                bgLastPreset = "dark",
                exprControl = false,
                persona = new ChatPersona
                {
                    name = "改名角色", desc = "描述", style = "风格", greeting = "开场白",
                    freePrompt = "自由", freePromptEnabled = true
                }
            });
            ChatConfigStore.SaveHistory(model, new List<ChatMessage>
            {
                new ChatMessage("user", "第一会话首发"),
                new ChatMessage("assistant", "收到")
            });
            var firstId = ChatConfigStore.CurrentSessionId(model);
            ChatSessionInfo created;
            string error;
            ChatConfigStore.CreateSession(model, out created, out error);
            var secondId = created.id;
            ChatConfigStore.SaveHistory(model, new List<ChatMessage>
            {
                new ChatMessage("user", "第二会话首发")
            });
            ChatConfigStore.SwitchSession(model, firstId);
            var many = new List<ChatMessage>();
            for (var i = 0; i < 205; i++)
            {
                many.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "改名历史" + i));
            }

            ChatConfigStore.SaveHistory(model, many);
            var before = ChatConfigStore.CurrentSessionInfo(model);
            var orderBefore = ChatConfigStore.ListSessions(model);
            var fullBefore = ChatConfigStore.LoadCurrentFullHistory(model);
            var livePath = ChatConfigStore.SessionLivePath(model, firstId);
            var archivePath = ChatConfigStore.SessionArchivePath(model, firstId);
            var liveBefore = File.ReadAllText(livePath);
            var archiveBefore = File.ReadAllText(archivePath);
            var llmBefore = File.ReadAllText(ChatConfigStore.LlmPath);
            var cfgBefore = File.ReadAllText(ChatConfigStore.ModelConfigPath(model));
            var metaPath = ChatConfigStore.SessionsPath(model);
            var bakPath = metaPath + ".bak";
            Thread.Sleep(20);

            string normalized, renameError;
            var ok = ChatConfigStore.RenameSession(model, firstId, "  自定义标题  ", out normalized,
                out renameError);
            var after = ChatConfigStore.CurrentSessionInfo(model);
            var sessionsAfter = ChatConfigStore.ListSessions(model);
            var orderKept = sessionsAfter.Count == orderBefore.Count;
            for (var i = 0; orderKept && i < sessionsAfter.Count; i++)
            {
                orderKept = sessionsAfter[i].id == orderBefore[i].id;
            }

            var otherAfter = ChatConfigStore.ListSessions(model);
            var otherKept = false;
            for (var i = 0; i < otherAfter.Count; i++)
            {
                if (otherAfter[i].id == secondId)
                {
                    otherKept = otherAfter[i].title == "第二会话首发" && !otherAfter[i].manualTitle;
                }
            }

            Check(report, "rename.validTrimManualAndUpdated",
                ok && normalized == "自定义标题" && after.title == "自定义标题" && after.manualTitle
                && after.updatedAt > before.updatedAt && ChatConfigStore.CurrentSessionId(model) == firstId,
                "ok=" + ok + " norm=" + normalized + " title=" + after.title
                + " manual=" + after.manualTitle + " updated=" + before.updatedAt + "->" + after.updatedAt
                + " err=" + renameError);
            Check(report, "rename.persistedAtomicallyWithBak",
                File.Exists(metaPath) && File.Exists(bakPath)
                && File.ReadAllText(metaPath).Contains("自定义标题")
                && File.ReadAllText(bakPath).Contains("自定义标题")
                && !File.Exists(metaPath + ".tmp")
                && ChatConfigStore.EnsureModelSessions(model).sessions[0].title == "自定义标题"
                && ChatConfigStore.EnsureModelSessions(model).sessions[0].manualTitle,
                "bak=" + File.Exists(bakPath));
            Check(report, "rename.noSideEffectsOnHistoryConfigOrOrder",
                orderKept && otherKept && ChatConfigStore.LoadCurrentFullHistory(model).Count == fullBefore.Count
                && ChatConfigStore.LoadCurrentFullHistory(model)[0].content == fullBefore[0].content
                && File.ReadAllText(livePath) == liveBefore
                && File.ReadAllText(archivePath) == archiveBefore
                && File.ReadAllText(ChatConfigStore.LlmPath) == llmBefore
                && File.ReadAllText(ChatConfigStore.ModelConfigPath(model)) == cfgBefore
                && ChatConfigStore.LoadLlm().apiKey == "sk-rename-secret"
                && ChatConfigStore.LoadModelConfig(model).persona.name == "改名角色"
                && ChatConfigStore.LoadModelConfig(model).bgPreset == "dark",
                "order=" + orderKept + " other=" + otherKept);

            string n, e;
            var emptyOk = ChatConfigStore.RenameSession(model, firstId, "   ", out n, out e);
            var emptyKept = emptyOk == false && e == "标题不能为空"
                && ChatConfigStore.CurrentSessionInfo(model).title == "自定义标题";
            var longOk = ChatConfigStore.RenameSession(model, firstId,
                new string('长', ChatConfigStore.SessionTitleMaxLength + 1), out n, out e);
            var longKept = !longOk && e.Contains("过长")
                && ChatConfigStore.CurrentSessionInfo(model).title == "自定义标题";
            var maxOk = ChatConfigStore.RenameSession(model, firstId,
                new string('字', ChatConfigStore.SessionTitleMaxLength), out n, out e);
            var maxKept = maxOk && n.Length == ChatConfigStore.SessionTitleMaxLength
                && ChatConfigStore.CurrentSessionInfo(model).title.Length == ChatConfigStore.SessionTitleMaxLength;
            Check(report, "rename.emptyTooLongAndMaxBoundary",
                emptyKept && longKept && maxKept,
                "empty=" + e + " long=" + longOk + " max=" + n.Length);

            string dupA, dupB, dupErr;
            var dupOne = ChatConfigStore.RenameSession(model, secondId, "重复标题", out dupA, out dupErr);
            var dupTwo = ChatConfigStore.RenameSession(model, firstId, "  重复标题  ", out dupB, out dupErr);
            Check(report, "rename.duplicateTitlesAllowed",
                dupOne && dupTwo && dupA == "重复标题" && dupB == "重复标题"
                && ChatConfigStore.CurrentSessionInfo(model).title == "重复标题"
                && ChatConfigStore.ListSessions(model)[1].title == "重复标题",
                "one=" + dupA + " two=" + dupB + " err=" + dupErr);

            ChatConfigStore.SaveHistory(model, new List<ChatMessage>
            {
                new ChatMessage("user", "重命名后首条消息")
            });
            Check(report, "rename.manualTitleBlocksAutoTitle",
                ChatConfigStore.CurrentSessionInfo(model).title == "重复标题"
                && ChatConfigStore.CurrentSessionInfo(model).manualTitle
                && ChatConfigStore.LoadHistory(model)[0].content == "重命名后首条消息",
                "title=" + ChatConfigStore.CurrentSessionInfo(model).title);

            // 旧数据无 manualTitle 字段：默认 false，默认标题仍可自动生成
            var oldModel = "rename-old-model";
            var oldJson = "{\"version\":1,\"modelId\":\"" + oldModel
                + "\",\"currentSessionId\":\"s1\",\"sessions\":[{\"id\":\"s1\",\"title\":\""
                + ChatConfigStore.DefaultSessionTitle + "\",\"createdAt\":1,\"updatedAt\":1}]}";
            File.WriteAllText(ChatConfigStore.SessionsPath(oldModel), oldJson, new UTF8Encoding(false));
            var oldInfo = ChatConfigStore.CurrentSessionInfo(oldModel);
            ChatConfigStore.SaveHistory(oldModel, new List<ChatMessage>
            {
                new ChatMessage("user", "旧数据自动标题")
            });
            Check(report, "rename.oldDataWithoutManualTitleCompatible",
                oldInfo.title == ChatConfigStore.DefaultSessionTitle && !oldInfo.manualTitle
                && ChatConfigStore.CurrentSessionInfo(oldModel).title == "旧数据自动标题"
                && !ChatConfigStore.CurrentSessionInfo(oldModel).manualTitle,
                "title=" + oldInfo.title + " manual=" + oldInfo.manualTitle);

            ChatConfigStore.SwitchSession(model, firstId);
            var exportJson = ChatRecordTransfer.BuildExportJson(model, "改名模型");
            var parsedRoot = MiniJson.Parse(exportJson) as Dictionary<string, object>;
            var exportHasFlag = parsedRoot != null && parsedRoot.Count == 8
                && parsedRoot.ContainsKey("manualTitle")
                && parsedRoot["manualTitle"] is bool && (bool)parsedRoot["manualTitle"]
                && MiniJson.AsString(parsedRoot["title"]) == "重复标题";
            Check(report, "rename.exportTitleAndManualTitle", exportHasFlag,
                parsedRoot != null ? "keys=" + parsedRoot.Count : "parse=null");

            var exportFile = JsonUtility.FromJson<ChatRecordExportFile>(exportJson);
            exportFile.title = "导入标题";
            exportFile.manualTitle = false;
            exportFile.messages = new List<ChatMessage>
            {
                new ChatMessage("user", "导入一"),
                new ChatMessage("assistant", "导入二")
            };
            var importJson = JsonUtility.ToJson(exportFile, true);
            var importAudit = ChatRecordTransfer.AuditImport(importJson, model);
            var importOk = importAudit.Status == ChatRecordImportStatus.Ok
                && importAudit.Title == "导入标题" && !importAudit.ManualTitle
                && ChatRecordTransfer.ApplyImport(model, importAudit);
            var importedInfo = ChatConfigStore.CurrentSessionInfo(model);
            exportFile.title = "导入手动标题";
            exportFile.manualTitle = true;
            var manualJson = JsonUtility.ToJson(exportFile, true);
            var manualAudit = ChatRecordTransfer.AuditImport(manualJson, model);
            var manualImportOk = manualAudit.Status == ChatRecordImportStatus.Ok
                && manualAudit.Title == "导入手动标题" && manualAudit.ManualTitle
                && ChatRecordTransfer.ApplyImport(model, manualAudit);
            Check(report, "rename.importPreservesTitleAndManualTitle",
                importOk && importedInfo.title == "导入标题" && !importedInfo.manualTitle
                && manualImportOk && ChatConfigStore.CurrentSessionInfo(model).title == "导入手动标题"
                && ChatConfigStore.CurrentSessionInfo(model).manualTitle,
                "import=" + importOk + " title=" + importedInfo.title
                + " manual=" + ChatConfigStore.CurrentSessionInfo(model).manualTitle);

            var oldExport = RemoveJsonFieldLine(exportJson, "\"manualTitle\"");
            var oldExportAudit = ChatRecordTransfer.AuditImport(oldExport, model);
            var oldExportOk = oldExportAudit.Status == ChatRecordImportStatus.Ok
                && oldExportAudit.Title == "重复标题" && oldExportAudit.ManualTitle
                && ChatRecordTransfer.ApplyImport(model, oldExportAudit)
                && ChatConfigStore.CurrentSessionInfo(model).title == "重复标题"
                && ChatConfigStore.CurrentSessionInfo(model).manualTitle;
            var defaultExportFile = JsonUtility.FromJson<ChatRecordExportFile>(exportJson);
            defaultExportFile.title = ChatConfigStore.DefaultSessionTitle;
            defaultExportFile.manualTitle = false;
            var defaultOldExport = RemoveJsonFieldLine(JsonUtility.ToJson(defaultExportFile, true),
                "\"manualTitle\"");
            var defaultOldAudit = ChatRecordTransfer.AuditImport(defaultOldExport, model);
            Check(report, "rename.oldExportWithoutManualTitleCompatible",
                oldExportOk && defaultOldAudit.Status == ChatRecordImportStatus.Ok
                && defaultOldAudit.Title == ChatConfigStore.DefaultSessionTitle
                && !defaultOldAudit.ManualTitle,
                "old=" + oldExportOk + " defaultManual=" + defaultOldAudit.ManualTitle);

            var cleared = ChatConfigStore.ClearCurrentSession(model);
            var clearedInfo = ChatConfigStore.CurrentSessionInfo(model);
            ChatConfigStore.SaveHistory(model, new List<ChatMessage>
            {
                new ChatMessage("user", "清空后首条")
            });
            Check(report, "rename.clearResetsThenAutoTitleRestores",
                cleared && clearedInfo.title == ChatConfigStore.DefaultSessionTitle
                && !clearedInfo.manualTitle
                && ChatConfigStore.CurrentSessionInfo(model).title == "清空后首条"
                && !ChatConfigStore.CurrentSessionInfo(model).manualTitle,
                "cleared=" + cleared + " title=" + clearedInfo.title
                + " after=" + ChatConfigStore.CurrentSessionInfo(model).title);

            var titleBeforeFail = ChatConfigStore.CurrentSessionInfo(model).title;
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            string failNorm, failErr;
            var failOk = ChatConfigStore.RenameSession(model, firstId, "失败重试标题", out failNorm, out failErr);
            ChatConfigStore.ResetTestHooks();
            var failKept = !failOk && failErr == "保存聊天标题失败"
                && ChatConfigStore.CurrentSessionInfo(model).title == titleBeforeFail;
            string retryNorm, retryErr;
            var retryOk = ChatConfigStore.RenameSession(model, firstId, "失败重试标题", out retryNorm, out retryErr);
            Check(report, "rename.storeSaveFailureReadableThenRetry",
                failKept && retryOk && ChatConfigStore.CurrentSessionInfo(model).title == "失败重试标题"
                && ChatConfigStore.CurrentSessionInfo(model).manualTitle,
                "fail=" + failOk + "/" + failErr + " retry=" + retryOk);
            string missNorm, missErr;
            Check(report, "rename.missingSessionRejected",
                !ChatConfigStore.RenameSession(model, "missing", "标题", out missNorm, out missErr)
                && missErr == "会话不存在",
                "err=" + missErr);
        }

        private static string RemoveJsonFieldLine(string json, string fieldMarker)
        {
            var sb = new StringBuilder();
            using (var reader = new StringReader(json ?? string.Empty))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Contains(fieldMarker)) continue;
                    sb.AppendLine(line);
                }
            }

            return sb.ToString();
        }

        private static string BuildExportJson(string modelId, string modelName, string title, int count, string prefix)
        {
            var messages = new List<ChatMessage>();
            for (var i = 0; i < count; i++)
            {
                messages.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", prefix + i));
            }

            return JsonUtility.ToJson(new ChatRecordExportFile
            {
                version = 1,
                modelId = modelId,
                modelName = modelName,
                sessionId = "external-session",
                title = title,
                exportedAt = "2026-12-20T00:00:00Z",
                messages = messages
            }, true);
        }

        // ------------------------------------------------------------------ UI 用例

        private static void RunUiCases(TestReport report, string workDir)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var weian = ResolvePackage("DESKPET_M5_WEIAN", Path.Combine(root,
                "Logs", "ci", "m5-model", "weian", "薇薇安"));
            if (!Directory.Exists(weian))
            {
                AddCase(report, "ui.package", "exists", weian, false);
                return;
            }

            var modelId = "chat-sess-ui";
            var uiRoot = Path.Combine(workDir, "chat");
            ResetRoot(uiRoot);
            var settingsPath = Path.Combine(workDir, "ui-settings.json");
            SettingsStore.SetFilePathForTest(settingsPath);
            SettingsStore.ResetToDefaults();
            SettingsStore.Save();
            AiLabelStore.SetFilePathForTest(Path.Combine(uiRoot, "ai-labels.json"));
            AiLabelStore.ResetTestHooks();

            EditorSceneManager.OpenScene(PortraitScene, OpenSceneMode.Single);
            var host = UnityEngine.Object.FindObjectOfType<ModelHost>();
            var panel = UnityEngine.Object.FindObjectOfType<SettingsPanel>();
            if (host == null || panel == null)
            {
                AddCase(report, "ui.scene", "host+panel",
                    "host=" + (host != null) + " panel=" + (panel != null), false);
                return;
            }

            host.EnsureBuiltInModel();
            host.CaptureBuiltInControllers();
            InvokePrivate(panel, "Awake");
            InvokePrivate(panel, "Start");
            var model3 = Directory.GetFiles(weian, "*.model3.json", SearchOption.AllDirectories)[0];
            var loaded = host.LoadForTest(weian, model3, modelId, "会话测试");
            Check(report, "ui.model.loaded", true, loaded && host.CurrentModel != null);
            if (!loaded || host.CurrentModel == null) return;
            EnsureHostComponent<PetPresetRunner>(host);
            EnsureHostComponent<PetSleep>(host);
            EnsureHostComponent<PetChatter>(host);
            EnsureHostComponent<PetIdleActions>(host);
            EnsureHostComponent<MouthSync>(host);

            ChatConfigStore.SaveModelConfig(new ChatModelConfig
            {
                modelId = modelId,
                persona = new ChatPersona { name = "会话角色", desc = "自检", style = "简短", greeting = string.Empty }
            });
            var seedMessages = new List<ChatMessage>
            {
                new ChatMessage("user", "旧会话第一条"),
                new ChatMessage("assistant", "旧会话回复"),
                new ChatMessage("user", "旧会话第二条")
            };
            ChatConfigStore.SaveHistory(modelId, seedMessages);
            using (var server = new SimpleLlmServer())
            {
                ChatConfigStore.SaveLlm(new LlmConfig
                {
                    baseUrl = server.BaseUrl,
                    apiKey = "sk-chat-sess-ui-test",
                    model = "chat-sess-model"
                });

                panel.Open();
                panel.SelectGroup("互动");
                var entryClicked = panel.ClickChatEntryForTest();
                var chat = panel.ChatPanel;
                Check(report, "ui.entry.clicked", true, entryClicked && chat != null && chat.IsOpen);
                if (chat == null || !chat.IsOpen) return;

                UiSessionAndConfirmCases(report, chat, modelId);
                UiClearCases(report, chat, modelId);
                UiTransferCases(report, chat, modelId);
                UiRenameCases(report, chat, modelId, server);
                UiIncrementalCases(report, chat, modelId, server, workDir);
                UiCapCases(report, chat, modelId);
            }
        }

        private static void UiSessionAndConfirmCases(TestReport report, ChatPanel chat, string modelId)
        {
            ChatConfigStore.SaveHistory(modelId, new List<ChatMessage>
            {
                new ChatMessage("user", "旧会话第一条"),
                new ChatMessage("assistant", "旧会话回复"),
                new ChatMessage("user", "旧会话第二条")
            });
            chat.Close();
            chat.Open();
            chat.ClickMenuForTest();
            Check(report, "ui.settings.open", true, chat.IsSettingsOpen);
            Check(report, "ui.session.initialCurrent", "s1", chat.CurrentSessionIdForTest);
            Check(report, "ui.session.initialRows", 1, chat.SessionRowCountForTest);
            Check(report, "ui.session.initialTitle", "旧会话第一条", chat.SessionRowTitleForTest(0));
            Check(report, "ui.session.currentMarked", true,
                chat.SessionRowIsCurrentForTest(0)
                && chat.SessionRowSwitchButtonForTest(0) != null
                && !chat.SessionRowSwitchButtonForTest(0).interactable
                && chat.SessionRowSwitchButtonForTest(0).GetComponentInChildren<Text>(true).text == ChatTexts.CurrentSessionTag);
            Check(report, "ui.session.buttons", true,
                chat.NewChatButtonForTest != null && chat.ExportChatButtonForTest != null
                && chat.ImportChatButtonForTest != null && chat.ClearHistoryButtonForTest != null);
            Check(report, "ui.session.listScroll", true,
                chat.SessionsListRootForTest != null && chat.SessionsScrollForTest != null
                && chat.SessionsScrollForTest.vertical
                && chat.SessionsListRootForTest.GetComponent<LayoutElement>().preferredHeight >= 300f);
            Check(report, "ui.session.listFitsNoInnerScroll", false, chat.SessionsListScrollEnabledForTest);
            UiScrollRailChecks(report, chat);

            // 草稿按会话隔离 + 新建保留旧会话
            chat.SetInputTextForTest("旧会话草稿");
            chat.NewChatButtonForTest.onClick.Invoke();
            Check(report, "ui.new.rowCount", 2, chat.SessionRowCountForTest);
            Check(report, "ui.new.current", "s2", chat.CurrentSessionIdForTest);
            Check(report, "ui.new.inputCleared", string.Empty, chat.CurrentInputText);
            Check(report, "ui.new.emptyHistory", 0, chat.ShownMessageCount);
            Check(report, "ui.new.title", ChatConfigStore.DefaultSessionTitle,
                chat.SessionRowTitleForTest(chat.SessionRowIndexForTest("s2")));
            Check(report, "ui.new.oldRowKept", true, chat.SessionRowIndexForTest("s1") >= 0);
            Check(report, "ui.new.currentMarked", true,
                chat.SessionRowIsCurrentForTest(chat.SessionRowIndexForTest("s2")));
            chat.SetInputTextForTest("新会话草稿");

            var fullBeforeSwitch = chat.FullRebuildCountForTest;
            var s1Index = chat.SessionRowIndexForTest("s1");
            chat.SessionRowSwitchButtonForTest(s1Index).onClick.Invoke();
            Check(report, "ui.switch.current", "s1", chat.CurrentSessionIdForTest);
            Check(report, "ui.switch.historyReloaded", 3, chat.ShownMessageCount);
            Check(report, "ui.switch.draftRestored", "旧会话草稿", chat.CurrentInputText);
            Check(report, "ui.switch.fullRebuild", true, chat.FullRebuildCountForTest > fullBeforeSwitch);
            Check(report, "ui.switch.highlight", true,
                chat.SessionRowIsCurrentForTest(chat.SessionRowIndexForTest("s1")));
            var s2Index = chat.SessionRowIndexForTest("s2");
            chat.SessionRowSwitchButtonForTest(s2Index).onClick.Invoke();
            Check(report, "ui.switch.back", "s2", chat.CurrentSessionIdForTest);
            Check(report, "ui.switch.backDraft", "新会话草稿", chat.CurrentInputText);
            Check(report, "ui.switch.backEmpty", 0, chat.ShownMessageCount);

            // 删除：确认/取消；非当前删除；删最后一个自动新建空会话
            var deleteS1Index = chat.SessionRowIndexForTest("s1");
            chat.SessionRowDeleteButtonForTest(deleteS1Index).onClick.Invoke();
            Check(report, "ui.delete.confirmOpen", true, chat.IsConfirmOpen);
            Check(report, "ui.delete.confirmTitle", ChatTexts.DeleteSessionConfirmTitle, chat.ConfirmTitleForTest);
            Check(report, "ui.delete.confirmMessage", true,
                chat.ConfirmMessageForTest.Contains("旧会话第一条"));
            chat.ConfirmCancelButtonForTest.onClick.Invoke();
            Check(report, "ui.delete.cancelKept", 2, chat.SessionRowCountForTest);
            Check(report, "ui.delete.cancelNoConfirm", false, chat.IsConfirmOpen);
            Check(report, "ui.delete.currentKept", "s2", chat.CurrentSessionIdForTest);

            chat.SessionRowDeleteButtonForTest(chat.SessionRowIndexForTest("s1")).onClick.Invoke();
            chat.ConfirmOkButtonForTest.onClick.Invoke();
            Check(report, "ui.delete.doneRows", 1, chat.SessionRowCountForTest);
            Check(report, "ui.delete.s1Gone", -1, chat.SessionRowIndexForTest("s1"));
            Check(report, "ui.delete.s1FilesGone", true,
                !File.Exists(ChatConfigStore.SessionLivePath(modelId, "s1"))
                && !File.Exists(ChatConfigStore.SessionArchivePath(modelId, "s1")));

            chat.SessionRowDeleteButtonForTest(chat.SessionRowIndexForTest("s2")).onClick.Invoke();
            chat.ConfirmOkButtonForTest.onClick.Invoke();
            Check(report, "ui.delete.lastRows", 1, chat.SessionRowCountForTest);
            Check(report, "ui.delete.lastReplaced", true,
                chat.CurrentSessionIdForTest != "s2" && chat.CurrentSessionIdForTest.Length > 0);
            Check(report, "ui.delete.lastEmpty", 0, chat.ShownMessageCount);
            Check(report, "ui.delete.lastTitle", ChatConfigStore.DefaultSessionTitle,
                chat.SessionRowTitleForTest(0));
            Check(report, "ui.delete.s2FilesGone", false,
                File.Exists(ChatConfigStore.SessionLivePath(modelId, "s2")));

            // 返回键：确认弹层优先于设置
            chat.SessionRowDeleteButtonForTest(0).onClick.Invoke();
            var confirmBack = chat.HandleBackForTest();
            Check(report, "ui.confirm.backCloses", true,
                confirmBack && !chat.IsConfirmOpen && chat.IsOpen && chat.IsSettingsOpen);
        }

        private static void UiClearCases(TestReport report, ChatPanel chat, string modelId)
        {
            ChatSessionInfo created;
            string error;
            ChatConfigStore.CreateSession(modelId, out created, out error);
            var otherId = created.id;
            var otherMsgs = new List<ChatMessage>();
            for (var i = 0; i < 210; i++)
            {
                otherMsgs.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "保留会话" + i));
            }

            ChatConfigStore.SaveHistory(modelId, otherMsgs);
            ChatConfigStore.SwitchSession(modelId, chat.CurrentSessionIdForTest);
            var currentId = ChatConfigStore.CurrentSessionId(modelId);
            var currentMsgs = new List<ChatMessage>();
            for (var i = 0; i < 205; i++)
            {
                currentMsgs.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "待清空" + i));
            }

            ChatConfigStore.SaveHistory(modelId, currentMsgs);
            chat.SetInputTextForTest(string.Empty);
            chat.Close();
            chat.Open();
            chat.ClickMenuForTest();
            Check(report, "ui.clear.restartCurrent", currentId, chat.CurrentSessionIdForTest);
            Check(report, "ui.clear.beforeFull", 205, ChatConfigStore.LoadCurrentFullHistory(modelId).Count);
            Check(report, "ui.clear.beforeArchiveFile", true,
                File.Exists(ChatConfigStore.SessionArchivePath(modelId, currentId)));

            chat.ClearHistoryButtonForTest.onClick.Invoke();
            Check(report, "ui.clear.confirmOpen", true, chat.IsConfirmOpen);
            Check(report, "ui.clear.confirmTitle", ChatTexts.ClearConfirmTitle, chat.ConfirmTitleForTest);
            chat.ConfirmCancelButtonForTest.onClick.Invoke();
            Check(report, "ui.clear.cancelKept", 205,
                ChatConfigStore.LoadCurrentFullHistory(modelId).Count);
            Check(report, "ui.clear.cancelCurrent", currentId, ChatConfigStore.CurrentSessionId(modelId));

            var fullBeforeClear = chat.FullRebuildCountForTest;
            chat.ClearHistoryButtonForTest.onClick.Invoke();
            chat.ConfirmOkButtonForTest.onClick.Invoke();
            Check(report, "ui.clear.doneLive", 0, ChatConfigStore.LoadHistory(modelId).Count);
            Check(report, "ui.clear.doneArchive", 0,
                ChatConfigStore.LoadArchiveMessages(modelId, currentId).Count);
            Check(report, "ui.clear.doneArchiveFileGone", false,
                File.Exists(ChatConfigStore.SessionArchivePath(modelId, currentId)));
            Check(report, "ui.clear.doneCurrentKept", currentId, ChatConfigStore.CurrentSessionId(modelId));
            Check(report, "ui.clear.doneTitle", ChatConfigStore.DefaultSessionTitle,
                ChatConfigStore.CurrentSessionInfo(modelId).title);
            Check(report, "ui.clear.doneRowTitle", ChatConfigStore.DefaultSessionTitle,
                chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId)));
            Check(report, "ui.clear.doneFullRebuild", true, chat.FullRebuildCountForTest > fullBeforeClear);
            Check(report, "ui.clear.otherKept", 210,
                ChatConfigStore.LoadSessionHistory(modelId, otherId).Count
                + ChatConfigStore.LoadArchiveMessages(modelId, otherId).Count);
            Check(report, "ui.clear.status", ChatTexts.HistoryClearedToast, chat.SettingsStatusForTest);
        }

        private static void UiTransferCases(TestReport report, ChatPanel chat, string modelId)
        {
            var currentId = ChatConfigStore.CurrentSessionId(modelId);
            var msgs = new List<ChatMessage>();
            for (var i = 0; i < 205; i++)
            {
                msgs.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "导出当前" + i));
            }

            ChatConfigStore.SaveHistory(modelId, msgs);
            chat.SetInputTextForTest(string.Empty);
            chat.Close();
            chat.Open();
            chat.ClickMenuForTest();
            var currentTitle = ChatConfigStore.CurrentSessionInfo(modelId).title;

            // 导出成功/内容/文件名/无密钥
            string exportedName = string.Empty;
            string exportedContent = string.Empty;
            ChatRecordTransfer.TestExportHandler = (name, content) =>
            {
                exportedName = name;
                exportedContent = content;
                return "OK";
            };
            chat.ExportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.export.doneStatus", ChatTexts.ExportDoneToast, chat.SettingsStatusForTest);
            Check(report, "ui.export.fileName", true,
                exportedName.StartsWith("chat-") && exportedName.EndsWith(".json"));
            Check(report, "ui.export.content", true,
                exportedContent.Contains(modelId) && exportedContent.Contains(currentTitle)
                && exportedContent.Contains("导出当前0") && exportedContent.Contains("导出当前204")
                && !exportedContent.Contains("保留会话")
                && !exportedContent.Contains("sk-chat-sess-ui-test")
                && !exportedContent.Contains("会话角色"));
            var exportAudit = ChatRecordTransfer.AuditImport(exportedContent, modelId);
            Check(report, "ui.export.auditCount", 205, exportAudit.Messages.Count);

            ChatRecordTransfer.TestExportHandler = (name, content) => "CANCELLED";
            chat.ExportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.export.cancelled", ChatTexts.ExportCancelledToast, chat.SettingsStatusForTest);

            ChatRecordTransfer.TestExportHandler = (name, content) => "FAIL_IO";
            chat.ExportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.export.errorCard", true,
                chat.IsErrorCardVisible && chat.ErrorCardTitleForTest == ChatTexts.ExportErrorTitle
                && chat.ErrorCardRootForTest.GetSiblingIndex() == chat.Root.childCount - 1);
            chat.ErrorCardCloseButtonForTest.onClick.Invoke();
            Check(report, "ui.export.errorClosed", true, !chat.IsErrorCardVisible && chat.IsSettingsOpen);

            // 导入取消/读取失败/非法 JSON/模型不匹配
            var sessionCountBefore = ChatConfigStore.ListSessions(modelId).Count;
            var historyBefore = ChatConfigStore.LoadCurrentFullHistory(modelId);
            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) => onCancelled?.Invoke();
            chat.ImportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.import.cancelled", ChatTexts.ImportCancelledToast, chat.SettingsStatusForTest);
            Check(report, "ui.import.cancelNoConfirm", false, chat.IsConfirmOpen);

            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) => onError?.Invoke("PICK_FAILED");
            chat.ImportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.import.pickErrorCard", true,
                chat.IsErrorCardVisible && chat.ErrorCardTitleForTest == ChatTexts.ImportErrorTitle);
            chat.ErrorCardCloseButtonForTest.onClick.Invoke();

            var invalidPath = Path.Combine(_workDir, "import-invalid.json");
            File.WriteAllText(invalidPath, "{ not json", new UTF8Encoding(false));
            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) => onPicked?.Invoke(invalidPath);
            chat.ImportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.import.invalidCard", true,
                chat.IsErrorCardVisible && chat.ErrorCardTitleForTest == ChatTexts.ImportErrorTitle
                && chat.ErrorCardMessageForTest.Contains("当前记录未修改"));
            Check(report, "ui.import.invalidCleaned", false, File.Exists(invalidPath));
            Check(report, "ui.import.invalidUnchanged", historyBefore.Count,
                ChatConfigStore.LoadCurrentFullHistory(modelId).Count);
            chat.ErrorCardCloseButtonForTest.onClick.Invoke();

            var mismatchPath = Path.Combine(_workDir, "import-mismatch.json");
            File.WriteAllText(mismatchPath,
                BuildExportJson("other-model", "别的模型", "别的标题", 5, "外来"),
                new UTF8Encoding(false));
            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) => onPicked?.Invoke(mismatchPath);
            chat.ImportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.import.mismatchCard", true,
                chat.IsErrorCardVisible && chat.ErrorCardTitleForTest == ChatTexts.ImportModelMismatchTitle
                && chat.ErrorCardMessageForTest.Contains("不匹配")
                && chat.ErrorCardMessageForTest.Contains("别的模型")
                && chat.ErrorCardRootForTest.GetSiblingIndex() == chat.Root.childCount - 1);
            Check(report, "ui.import.mismatchUnchanged", true,
                ChatConfigStore.LoadCurrentFullHistory(modelId).Count == historyBefore.Count
                && ChatConfigStore.ListSessions(modelId).Count == sessionCountBefore);
            Check(report, "ui.import.mismatchCleaned", false, File.Exists(mismatchPath));
            chat.ErrorCardCloseButtonForTest.onClick.Invoke();

            // 合法导入：确认弹层取消无效，确认后替换当前会话（不新建、不改 id）
            var importMsgs = new List<ChatMessage>();
            for (var i = 0; i < 230; i++)
            {
                importMsgs.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "导入内容" + i));
            }

            var validJson = BuildExportJson(modelId, "导入模型", "导入标题", 230, "导入内容");
            var validSeq = 0;
            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) =>
            {
                var path = Path.Combine(_workDir, "import-valid-" + (validSeq++) + ".json");
                File.WriteAllText(path, validJson, new UTF8Encoding(false));
                onPicked?.Invoke(path);
            };
            chat.ImportChatButtonForTest.onClick.Invoke();
            Check(report, "ui.import.confirmOpen", true, chat.IsConfirmOpen);
            Check(report, "ui.import.confirmTitle", ChatTexts.ImportConfirmTitle, chat.ConfirmTitleForTest);
            Check(report, "ui.import.confirmMessage", true,
                chat.ConfirmMessageForTest.Contains(currentTitle));
            Check(report, "ui.import.confirmBack", true,
                chat.HandleBackForTest() && !chat.IsConfirmOpen && chat.IsOpen && chat.IsSettingsOpen);
            Check(report, "ui.import.backNoChange", historyBefore.Count,
                ChatConfigStore.LoadCurrentFullHistory(modelId).Count);

            var otherSessionId = string.Empty;
            var sessionsNow = ChatConfigStore.ListSessions(modelId);
            for (var i = 0; i < sessionsNow.Count; i++)
            {
                if (sessionsNow[i].id != currentId) otherSessionId = sessionsNow[i].id;
            }

            var otherKeptCount = ChatConfigStore.LoadSessionHistory(modelId, otherSessionId).Count
                + ChatConfigStore.LoadArchiveMessages(modelId, otherSessionId).Count;
            var importFullBefore = chat.FullRebuildCountForTest;
            chat.ImportChatButtonForTest.onClick.Invoke();
            chat.ConfirmOkButtonForTest.onClick.Invoke();
            Check(report, "ui.import.doneStatus", ChatTexts.ImportDoneToast, chat.SettingsStatusForTest);
            Check(report, "ui.import.doneId", currentId, ChatConfigStore.CurrentSessionId(modelId));
            Check(report, "ui.import.doneNoNewSession", sessionCountBefore,
                ChatConfigStore.ListSessions(modelId).Count);
            Check(report, "ui.import.doneFull", 230,
                ChatConfigStore.LoadCurrentFullHistory(modelId).Count);
            Check(report, "ui.import.doneSplit", true,
                ChatConfigStore.LoadHistory(modelId).Count == 200
                && ChatConfigStore.LoadArchiveMessages(modelId, currentId).Count == 30);
            Check(report, "ui.import.doneTitle", "导入标题",
                ChatConfigStore.CurrentSessionInfo(modelId).title);
            Check(report, "ui.import.doneRowTitle", "导入标题",
                chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId)));
            Check(report, "ui.import.doneOrder", true,
                ChatConfigStore.LoadCurrentFullHistory(modelId)[0].content == "导入内容0"
                && ChatConfigStore.LoadCurrentFullHistory(modelId)[229].content == "导入内容229");
            Check(report, "ui.import.doneOtherKept", otherKeptCount,
                ChatConfigStore.LoadSessionHistory(modelId, otherSessionId).Count
                + ChatConfigStore.LoadArchiveMessages(modelId, otherSessionId).Count);
            Check(report, "ui.import.doneFullRebuild", true,
                chat.FullRebuildCountForTest > importFullBefore);
            Check(report, "ui.import.doneNoErrorCard", false, chat.IsErrorCardVisible);
        }

        private static void UiRenameCases(TestReport report, ChatPanel chat, string modelId,
            SimpleLlmServer server)
        {
            chat.Close();
            chat.Open();
            chat.ClickMenuForTest();
            Canvas.ForceUpdateCanvases();
            var currentId = chat.CurrentSessionIdForTest;
            var currentIndex = chat.SessionRowIndexForTest(currentId);
            var renameRowButton = chat.SessionRowRenameButtonForTest(currentIndex);
            var allRowsSeparated = currentIndex >= 0 && chat.SessionRowCountForTest >= 2;
            var geometryDetail = "row=" + currentIndex + " rows=" + chat.SessionRowCountForTest;
            for (var i = 0; i < chat.SessionRowCountForTest && allRowsSeparated; i++)
            {
                var rowRename = chat.SessionRowRenameButtonForTest(i);
                var rowSwitch = chat.SessionRowSwitchButtonForTest(i);
                var rowDelete = chat.SessionRowDeleteButtonForTest(i);
                var row = rowRename != null ? rowRename.transform.parent as RectTransform : null;
                var title = row != null ? row.Find("SessionTitle") as RectTransform : null;
                string detail;
                if (!RowButtonsSeparated(row, title,
                        rowRename != null ? (RectTransform)rowRename.transform : null,
                        rowSwitch != null ? (RectTransform)rowSwitch.transform : null,
                        rowDelete != null ? (RectTransform)rowDelete.transform : null,
                        out detail))
                {
                    allRowsSeparated = false;
                    geometryDetail = "row=" + i + " " + detail;
                }
            }

            Check(report, "ui.rename.rowButtonSeparatedNoOverlap",
                allRowsSeparated && renameRowButton != null && renameRowButton.interactable,
                geometryDetail);

            // 忙碌/弹层态禁用（文件选择/确认卡/重命名卡）
            Action pendingImportCancel = null;
            ChatRecordTransfer.TestImportHandler = (onPicked, onCancelled, onError) =>
            {
                pendingImportCancel = onCancelled;
            };
            chat.ImportChatButtonForTest.onClick.Invoke();
            var busyDisabled = renameRowButton != null && !renameRowButton.interactable;
            if (renameRowButton != null) renameRowButton.onClick.Invoke();
            var busyNoOpen = !chat.IsRenameDialogOpen;
            if (pendingImportCancel != null) pendingImportCancel();
            ChatRecordTransfer.TestImportHandler = null;
            var busyRestored = renameRowButton != null && renameRowButton.interactable;
            chat.SessionRowDeleteButtonForTest(currentIndex).onClick.Invoke();
            var modalDisabled = renameRowButton != null && !renameRowButton.interactable;
            chat.ConfirmCancelButtonForTest.onClick.Invoke();
            var modalRestored = renameRowButton != null && renameRowButton.interactable;
            Check(report, "ui.rename.busyAndModalDisableRowButton",
                busyDisabled && busyNoOpen && busyRestored && modalDisabled && modalRestored,
                "busy=" + busyDisabled + "/" + busyNoOpen + "/" + busyRestored
                + " modal=" + modalDisabled + "/" + modalRestored);

            var beforeInfo = ChatConfigStore.CurrentSessionInfo(modelId);
            var beforeTitle = beforeInfo.title;
            var rowIdsBefore = new List<string>();
            for (var i = 0; i < chat.SessionRowCountForTest; i++)
            {
                rowIdsBefore.Add(chat.SessionRowIdForTest(i));
            }

            var historyBefore = chat.HistoryForTest();
            var shownBefore = chat.ShownMessageCount;
            var fullRebuildBefore = chat.FullRebuildCountForTest;
            var requestBefore = server.RequestCount;
            var titleTextBefore = chat.TitleText;
            var inputBefore = chat.CurrentInputText;
            var settingsBefore = ReadTextIfExists(SettingsStore.FilePath);
            var llmBefore = ReadTextIfExists(ChatConfigStore.LlmPath);
            var cfgBefore = ReadTextIfExists(ChatConfigStore.ModelConfigPath(modelId));
            var liveBefore = ReadTextIfExists(ChatConfigStore.SessionLivePath(modelId, currentId));
            var archiveBefore = ReadTextIfExists(ChatConfigStore.SessionArchivePath(modelId, currentId));

            renameRowButton.onClick.Invoke();
            var renameInput = chat.RenameInputForTest;
            var dialogOpened = chat.IsRenameDialogOpen && renameInput != null;
            var prefillOk = renameInput != null && renameInput.text == beforeTitle;
            var limitOk = renameInput != null
                && renameInput.characterLimit == ChatConfigStore.SessionTitleMaxLength;
            var selectAllOk = renameInput != null && chat.RenameSelectAllPendingForTest;
            var hintOk = chat.RenameHintForTest.Contains("24") && chat.RenameHintForTest.Contains("/24");
            var confirmReady = chat.RenameConfirmButtonForTest != null
                && chat.RenameConfirmButtonForTest.interactable;
            var dialogDisablesRow = renameRowButton != null && !renameRowButton.interactable;
            Check(report, "ui.rename.dialogPrefillSelectAllLimitHint",
                dialogOpened && prefillOk && limitOk && selectAllOk && hintOk && confirmReady
                && dialogDisablesRow,
                "open=" + dialogOpened + " prefill=" + prefillOk + " limit=" + limitOk
                + " selectAll=" + selectAllOk + " hint=" + chat.RenameHintForTest
                + " confirm=" + confirmReady);

            if (!dialogOpened)
            {
                return;
            }

            renameInput.text = "   ";
            renameInput.onValueChanged.Invoke("   ");
            var emptyDisabled = chat.RenameConfirmButtonForTest != null
                && !chat.RenameConfirmButtonForTest.interactable
                && chat.RenameErrorForTest.Contains("标题不能为空");
            chat.RenameConfirmButtonForTest.onClick.Invoke();
            var emptyKept = chat.IsRenameDialogOpen
                && ChatConfigStore.CurrentSessionInfo(modelId).title == beforeTitle;

            renameInput.characterLimit = 0;
            renameInput.text = new string('长', ChatConfigStore.SessionTitleMaxLength + 1);
            renameInput.characterLimit = ChatConfigStore.SessionTitleMaxLength;
            renameInput.onValueChanged.Invoke(renameInput.text);
            chat.RenameConfirmButtonForTest.onClick.Invoke();
            var overlongRejected = chat.IsRenameDialogOpen
                && chat.RenameErrorForTest.Contains("过长")
                && chat.RenameConfirmButtonForTest != null
                && !chat.RenameConfirmButtonForTest.interactable
                && ChatConfigStore.CurrentSessionInfo(modelId).title == beforeTitle;

            renameInput.text = new string('字', ChatConfigStore.SessionTitleMaxLength);
            renameInput.onValueChanged.Invoke(renameInput.text);
            var maxBoundaryOk = renameInput.text.Length == ChatConfigStore.SessionTitleMaxLength
                && chat.RenameConfirmButtonForTest != null
                && chat.RenameConfirmButtonForTest.interactable
                && chat.RenameHintForTest.Contains("已达上限")
                && chat.RenameErrorForTest.Length == 0;
            Check(report, "ui.rename.emptyTooLongAnd24Boundary",
                emptyDisabled && emptyKept && overlongRejected && maxBoundaryOk,
                "empty=" + emptyDisabled + "/" + emptyKept + " long=" + overlongRejected
                + " max=" + maxBoundaryOk + " hint=" + chat.RenameHintForTest);

            renameInput.text = "取消标题";
            renameInput.onValueChanged.Invoke("取消标题");
            chat.RenameCancelButtonForTest.onClick.Invoke();
            var cancelKept = !chat.IsRenameDialogOpen
                && ChatConfigStore.CurrentSessionInfo(modelId).title == beforeTitle
                && chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId)) == beforeTitle
                && renameRowButton != null && renameRowButton.interactable;
            Check(report, "ui.rename.cancelKeepsTitle", cancelKept,
                "open=" + chat.IsRenameDialogOpen);

            renameRowButton.onClick.Invoke();
            renameInput = chat.RenameInputForTest;
            renameInput.text = "返回标题";
            renameInput.onValueChanged.Invoke("返回标题");
            var backHandled = chat.HandleBackForTest();
            if (chat.IsRenameDialogOpen) backHandled = chat.HandleBackForTest();
            var backKept = backHandled && !chat.IsRenameDialogOpen && chat.IsSettingsOpen
                && ChatConfigStore.CurrentSessionInfo(modelId).title == beforeTitle;
            Check(report, "ui.rename.backKeepsTitleAndSettings", backKept,
                "handled=" + backHandled + " open=" + chat.IsRenameDialogOpen
                + " settings=" + chat.IsSettingsOpen);

            renameRowButton.onClick.Invoke();
            renameInput = chat.RenameInputForTest;
            renameInput.text = "  新聊天标题  ";
            renameInput.onValueChanged.Invoke(renameInput.text);
            chat.RenameConfirmButtonForTest.onClick.Invoke();
            var renamedInfo = ChatConfigStore.CurrentSessionInfo(modelId);
            var rowTitleNow = chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId));
            var orderKept = rowIdsBefore.Count == chat.SessionRowCountForTest;
            for (var i = 0; orderKept && i < rowIdsBefore.Count; i++)
            {
                orderKept = rowIdsBefore[i] == chat.SessionRowIdForTest(i);
            }

            var historySame = historyBefore.Count == chat.HistoryForTest().Count;
            for (var i = 0; historySame && i < historyBefore.Count; i++)
            {
                historySame = historyBefore[i].role == chat.HistoryForTest()[i].role
                    && historyBefore[i].content == chat.HistoryForTest()[i].content;
            }

            var exportJson = ChatRecordTransfer.BuildExportJson(modelId, "改名界面");
            var exportRoot = MiniJson.Parse(exportJson) as Dictionary<string, object>;
            var exportOk = exportRoot != null && exportRoot.ContainsKey("manualTitle")
                && exportRoot["manualTitle"] is bool && (bool)exportRoot["manualTitle"]
                && MiniJson.AsString(exportRoot["title"]) == "新聊天标题";
            Check(report, "ui.rename.immediateListAndNoSideEffects",
                !chat.IsRenameDialogOpen && renamedInfo.title == "新聊天标题" && renamedInfo.manualTitle
                && rowTitleNow == "新聊天标题" && orderKept && historySame
                && chat.ShownMessageCount == shownBefore
                && chat.FullRebuildCountForTest == fullRebuildBefore
                && ChatConfigStore.CurrentSessionId(modelId) == currentId
                && chat.TitleText == titleTextBefore
                && chat.CurrentInputText == inputBefore
                && server.RequestCount == requestBefore
                && ReadTextIfExists(SettingsStore.FilePath) == settingsBefore
                && ReadTextIfExists(ChatConfigStore.LlmPath) == llmBefore
                && ReadTextIfExists(ChatConfigStore.ModelConfigPath(modelId)) == cfgBefore
                && ReadTextIfExists(ChatConfigStore.SessionLivePath(modelId, currentId)) == liveBefore
                && ReadTextIfExists(ChatConfigStore.SessionArchivePath(modelId, currentId)) == archiveBefore
                && exportOk && chat.SettingsStatusForTest == ChatTexts.RenameSessionDoneToast,
                "title=" + renamedInfo.title + " row=" + rowTitleNow + " order=" + orderKept
                + " history=" + historySame + " rebuild=" + chat.FullRebuildCountForTest
                + " export=" + exportOk);

            // 非当前会话重命名：允许重复标题，顺序与当前会话不变
            var otherIndex = -1;
            for (var i = 0; i < chat.SessionRowCountForTest; i++)
            {
                if (chat.SessionRowIdForTest(i) != currentId)
                {
                    otherIndex = i;
                    break;
                }
            }

            if (otherIndex >= 0)
            {
                var otherId = chat.SessionRowIdForTest(otherIndex);
                var otherTitleBefore = string.Empty;
                var sessionsBeforeOther = ChatConfigStore.ListSessions(modelId);
                for (var i = 0; i < sessionsBeforeOther.Count; i++)
                {
                    if (sessionsBeforeOther[i].id == otherId) otherTitleBefore = sessionsBeforeOther[i].title;
                }

                var otherRename = chat.SessionRowRenameButtonForTest(otherIndex);
                otherRename.onClick.Invoke();
                renameInput = chat.RenameInputForTest;
                var prefillOther = renameInput.text == otherTitleBefore;
                renameInput.text = "  新聊天标题  ";
                renameInput.onValueChanged.Invoke(renameInput.text);
                chat.RenameConfirmButtonForTest.onClick.Invoke();
                var otherList = ChatConfigStore.ListSessions(modelId);
                var duplicateOk = ChatConfigStore.ListSessions(modelId).Count == rowIdsBefore.Count
                    && ChatConfigStore.CurrentSessionInfo(modelId).title == "新聊天标题"
                    && ChatConfigStore.CurrentSessionId(modelId) == currentId
                    && chat.FullRebuildCountForTest == fullRebuildBefore;
                for (var i = 0; i < otherList.Count; i++)
                {
                    if (otherList[i].id == otherId)
                    {
                        duplicateOk = duplicateOk && otherList[i].title == "新聊天标题"
                            && otherList[i].manualTitle;
                    }
                }

                for (var i = 0; i < rowIdsBefore.Count && duplicateOk; i++)
                {
                    duplicateOk = rowIdsBefore[i] == chat.SessionRowIdForTest(i);
                }

                Check(report, "ui.rename.nonCurrentDuplicateAndOrderKept",
                    duplicateOk && prefillOther && otherRename != null,
                    "other=" + otherId + " dup=" + duplicateOk);
            }
            else
            {
                Check(report, "ui.rename.nonCurrentDuplicateAndOrderKept", false, "no other session");
            }

            // 保存失败可读并保留重试
            var retryIndex = chat.SessionRowIndexForTest(currentId);
            var retryButton = chat.SessionRowRenameButtonForTest(retryIndex);
            retryButton.onClick.Invoke();
            renameInput = chat.RenameInputForTest;
            renameInput.text = "保存失败标题";
            renameInput.onValueChanged.Invoke("保存失败标题");
            ChatConfigStore.TestFailStep = step => step == "writeTmp";
            chat.RenameConfirmButtonForTest.onClick.Invoke();
            var failedOpen = chat.IsRenameDialogOpen
                && chat.RenameErrorForTest.Contains("保存聊天标题失败")
                && chat.RenameConfirmButtonForTest != null
                && chat.RenameConfirmButtonForTest.interactable
                && ChatConfigStore.CurrentSessionInfo(modelId).title == "新聊天标题"
                && chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId)) == "新聊天标题";
            ChatConfigStore.ResetTestHooks();
            chat.RenameConfirmButtonForTest.onClick.Invoke();
            var retriedOk = !chat.IsRenameDialogOpen
                && ChatConfigStore.CurrentSessionInfo(modelId).title == "保存失败标题"
                && ChatConfigStore.CurrentSessionInfo(modelId).manualTitle
                && chat.SessionRowTitleForTest(chat.SessionRowIndexForTest(currentId)) == "保存失败标题";
            Check(report, "ui.rename.saveFailureReadableThenRetry",
                failedOpen && retriedOk && chat.SettingsStatusForTest == ChatTexts.RenameSessionDoneToast,
                "fail=" + failedOpen + " retry=" + retriedOk
                + " err=" + chat.RenameErrorForTest);
        }

        private static bool RowButtonsSeparated(RectTransform row, RectTransform title,
            RectTransform rename, RectTransform switchButton, RectTransform delete,
            out string detail)
        {
            detail = string.Empty;
            if (row == null || title == null || rename == null || switchButton == null || delete == null)
            {
                detail = "missing";
                return false;
            }

            float rowMinX, rowMaxX, rowMinY, rowMaxY;
            float titleMinX, titleMaxX, titleMinY, titleMaxY;
            float renameMinX, renameMaxX, renameMinY, renameMaxY;
            float switchMinX, switchMaxX, switchMinY, switchMaxY;
            float deleteMinX, deleteMaxX, deleteMinY, deleteMaxY;
            RectBounds(row, out rowMinX, out rowMaxX, out rowMinY, out rowMaxY);
            RectBounds(title, out titleMinX, out titleMaxX, out titleMinY, out titleMaxY);
            RectBounds(rename, out renameMinX, out renameMaxX, out renameMinY, out renameMaxY);
            RectBounds(switchButton, out switchMinX, out switchMaxX, out switchMinY, out switchMaxY);
            RectBounds(delete, out deleteMinX, out deleteMaxX, out deleteMinY, out deleteMaxY);
            var inside = renameMinX >= rowMinX - 0.5f && renameMaxX <= rowMaxX + 0.5f
                && switchMinX >= rowMinX - 0.5f && switchMaxX <= rowMaxX + 0.5f
                && deleteMinX >= rowMinX - 0.5f && deleteMaxX <= rowMaxX + 0.5f
                && renameMinY >= rowMinY - 0.5f && renameMaxY <= rowMaxY + 0.5f;
            var separated = renameMaxX <= switchMinX - 1f
                && switchMaxX <= deleteMinX - 1f
                && titleMaxX <= renameMinX - 1f;
            if (!inside || !separated)
            {
                detail = "inside=" + inside + " sep=" + separated
                    + " title=" + titleMaxX + " rename=" + renameMinX + "-" + renameMaxX
                    + " switch=" + switchMinX + "-" + switchMaxX
                    + " delete=" + deleteMinX + "-" + deleteMaxX
                    + " row=" + rowMinX + "-" + rowMaxX;
                return false;
            }

            return true;
        }

        private static void RectBounds(RectTransform rect, out float minX, out float maxX,
            out float minY, out float maxY)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            minX = Mathf.Min(corners[0].x, corners[3].x);
            maxX = Mathf.Max(corners[1].x, corners[2].x);
            minY = Mathf.Min(corners[0].y, corners[1].y);
            maxY = Mathf.Max(corners[2].y, corners[3].y);
        }

        private static string ReadTextIfExists(string path)
        {
            return !string.IsNullOrEmpty(path) && File.Exists(path)
                ? File.ReadAllText(path, Encoding.UTF8) : string.Empty;
        }

        private static void UiIncrementalCases(TestReport report, ChatPanel chat, string modelId,
            SimpleLlmServer server, string workDir)
        {
            chat.Close();
            if (chat.IsSettingsOpen) chat.CloseSettings();
            ChatConfigStore.SaveLlm(new LlmConfig
            {
                baseUrl = server.BaseUrl,
                apiKey = "sk-chat-sess-ui-test",
                model = "chat-sess-model"
            });
            ChatSessionInfo created;
            string error;
            ChatConfigStore.CreateSession(modelId, out created, out error);
            var sessionId = created.id;
            var seed = new List<ChatMessage>();
            for (var i = 0; i < 200; i++)
            {
                seed.Add(new ChatMessage(i % 2 == 0 ? "user" : "assistant", "增量旧消息" + i));
            }

            ChatConfigStore.SaveHistory(modelId, seed);
            chat.SetInputTextForTest(string.Empty);
            chat.Open();
            Check(report, "ui.inc.openShown", 40, chat.ShownMessageCount);
            Check(report, "ui.inc.scrollable", true,
                chat.MessageContentHeightForTest > chat.MessageViewportHeight + 10f);
            chat.MessageScrollOffsetForTest = 0f;
            Check(report, "ui.inc.startedTop", true, !chat.IsScrollNearBottomForTest);

            var row0 = chat.MessageRowForTest(0);
            var row1 = chat.MessageRowForTest(1);
            var row5 = chat.MessageRowForTest(5);
            var fullBefore = chat.FullRebuildCountForTest;
            server.EnqueueReply("回复增量");
            chat.SetInputTextForTest("发送增量");
            chat.ClickSendForTest();
            Check(report, "ui.inc.sendNoFullRebuild", fullBefore, chat.FullRebuildCountForTest);
            Check(report, "ui.inc.sendTyping", true, chat.IsTypingVisible && chat.TypingCancelVisible);
            Check(report, "ui.inc.sendInputCleared", string.Empty, chat.CurrentInputText);
            Check(report, "ui.inc.sendShown40", 40, chat.ShownMessageCount);
            Check(report, "ui.inc.sendRowReused", true,
                row1 != null && ReferenceEquals(row1, chat.MessageRowForTest(0)));
            Check(report, "ui.inc.sendOldRowRemoved", true, row0 == null || row0.gameObject == null);
            Check(report, "ui.inc.sendForceBottom", true, chat.IsScrollNearBottomForTest);
            var liveAfterSend = ChatConfigStore.LoadHistory(modelId);
            var archAfterSend = ChatConfigStore.LoadArchiveMessages(modelId, sessionId);
            Check(report, "ui.inc.sendLive200", 200, liveAfterSend.Count);
            Check(report, "ui.inc.sendArchive", 1, archAfterSend.Count);
            Check(report, "ui.inc.sendArchiveHead", "增量旧消息0", archAfterSend[0].content);
            Check(report, "ui.inc.sendLiveHead", "增量旧消息1", liveAfterSend[0].content);
            Check(report, "ui.inc.sendLast", "发送增量", liveAfterSend[199].content);

            // 用户上翻阅读时，回复到达不被拽回底部
            chat.MessageScrollOffsetForTest = 0f;
            Check(report, "ui.inc.readingTop", true, !chat.IsScrollNearBottomForTest);
            chat.PumpForTest(5000);
            Check(report, "ui.inc.replyNoFullRebuild", fullBefore, chat.FullRebuildCountForTest);
            Check(report, "ui.inc.replyTypingGone", true, !chat.IsTypingVisible && !chat.TypingCancelVisible);
            Check(report, "ui.inc.replyShown40", 40, chat.ShownMessageCount);
            var rendered = chat.RenderedMessagesForTest();
            Check(report, "ui.inc.replyAppended", "回复增量", rendered[rendered.Count - 1].Content);
            Check(report, "ui.inc.replyNoYank", true,
                chat.MessageScrollOffsetForTest < 5f && !chat.IsScrollNearBottomForTest);
            var liveAfterReply = ChatConfigStore.LoadHistory(modelId);
            var archAfterReply = ChatConfigStore.LoadArchiveMessages(modelId, sessionId);
            Check(report, "ui.inc.replyLive200", 200, liveAfterReply.Count);
            Check(report, "ui.inc.replyArchive", 2, archAfterReply.Count);
            Check(report, "ui.inc.replyTail", "回复增量", liveAfterReply[199].content);
            Check(report, "ui.inc.replyNoTypingNode", 0, CountTypingTexts(chat));
            Check(report, "ui.inc.replyRowReused", true,
                row5 != null && ReferenceEquals(row5, chat.MessageRowForTest(3)));

            // 贴底发送 + 回复：保持贴底；继续 200 淘汰并归档
            server.EnqueueReply("回复二");
            chat.SetInputTextForTest("第二条");
            chat.ClickSendForTest();
            Check(report, "ui.inc.send2ForceBottom", true, chat.IsScrollNearBottomForTest);
            chat.PumpForTest(5000);
            Check(report, "ui.inc.reply2NoFullRebuild", fullBefore, chat.FullRebuildCountForTest);
            Check(report, "ui.inc.reply2Bottom", true, chat.IsScrollNearBottomForTest);
            Check(report, "ui.inc.reply2TypingGone", false, chat.IsTypingVisible);
            Check(report, "ui.inc.reply2Live200", 200, ChatConfigStore.LoadHistory(modelId).Count);
            Check(report, "ui.inc.reply2Archive", 4,
                ChatConfigStore.LoadArchiveMessages(modelId, sessionId).Count);
            var rendered2 = chat.RenderedMessagesForTest();
            Check(report, "ui.inc.reply2Tail", "回复二", rendered2[rendered2.Count - 1].Content);
            Check(report, "ui.inc.reply2NoTypingNode", 0, CountTypingTexts(chat));

            // 取消发送：占位移除、用户消息回滚、恢复草稿、无全量重建
            server.EnqueueReply("会被取消的回复");
            chat.SetInputTextForTest("取消我");
            chat.ClickSendForTest();
            Check(report, "ui.inc.cancelTyping", true, chat.IsTypingVisible);
            var cancelFullBefore = chat.FullRebuildCountForTest;
            var cancelOk = chat.CancelActiveRequest(true);
            Check(report, "ui.inc.cancelOk", true, cancelOk && !chat.IsTypingVisible);
            Check(report, "ui.inc.cancelDraft", "取消我", chat.CurrentInputText);
            var afterCancel = ChatConfigStore.LoadHistory(modelId);
            Check(report, "ui.inc.cancelRollback", "回复二",
                afterCancel[afterCancel.Count - 1].content);
            Check(report, "ui.inc.cancelNoFullRebuild", cancelFullBefore, chat.FullRebuildCountForTest);
            var renderedCancel = chat.RenderedMessagesForTest();
            Check(report, "ui.inc.cancelTail", "回复二", renderedCancel[renderedCancel.Count - 1].Content);
            Check(report, "ui.inc.cancelShown39", 39, chat.ShownMessageCount);
        }

        private static void UiScrollRailChecks(TestReport report, ChatPanel chat)
        {
            var railRoot = chat.SettingsScrollbarRootForTest;
            var railHandle = chat.SettingsScrollbarHandleForTest;
            var rail = chat.SettingsScrollRailForTest;
            var scroll = chat.SettingsScrollForTest;
            var card = chat.SettingsCardForTest;
            Check(report, "ui.rail.exists", true,
                railRoot != null && railHandle != null && rail != null && scroll != null && card != null);
            if (railRoot == null || railHandle == null || rail == null || scroll == null || card == null)
            {
                return;
            }

            var railCorners = new Vector3[4];
            var cardCorners = new Vector3[4];
            var viewportCorners = new Vector3[4];
            railRoot.GetWorldCorners(railCorners);
            card.GetWorldCorners(cardCorners);
            scroll.viewport.GetWorldCorners(viewportCorners);
            var railImage = railRoot.GetComponent<Image>();
            Check(report, "ui.rail.rightSide", true,
                railRoot.anchorMin.x >= 0.999f && railRoot.anchorMax.x >= 0.999f
                && railRoot.rect.width >= 48f
                && railRoot.rect.height >= 300f
                && railImage != null && railImage.raycastTarget
                && railCorners[2].x <= cardCorners[2].x + 1f
                && railCorners[0].x >= cardCorners[2].x - 76f
                && railCorners[0].x >= viewportCorners[2].x - 2f);
            Check(report, "ui.rail.trackVisible", true,
                railHandle.gameObject.activeInHierarchy
                && railHandle.GetComponent<Image>() != null
                && !railHandle.GetComponent<Image>().raycastTarget
                && scroll.viewport.rect.width <= card.rect.width - 48f);

            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            rail.RefreshHandle();
            var ratio = Mathf.Clamp01(scroll.viewport.rect.height / Mathf.Max(1f, scroll.content.rect.height));
            Check(report, "ui.rail.handleSize", true,
                ratio < 0.98f && railHandle.rect.height <= railRoot.rect.height * ratio + 4f
                && railHandle.rect.height >= railRoot.rect.height * ratio - 4f);

            var camera = ResolveCanvasCamera(railRoot);
            TapRail(railRoot, camera, railRoot.rect.yMin + 6f);
            Check(report, "ui.rail.pointerBottom", true,
                scroll.verticalNormalizedPosition <= 0.03f
                && railHandle.anchorMin.y <= 0.03f);
            TapRail(railRoot, camera, railRoot.rect.center.y);
            var mid = scroll.verticalNormalizedPosition;
            Check(report, "ui.rail.pointerMiddle", true, mid > 0.2f && mid < 0.8f);
            TapRail(railRoot, camera, railRoot.rect.yMax - 6f);
            Check(report, "ui.rail.pointerTop", true,
                scroll.verticalNormalizedPosition >= 0.97f
                && railHandle.anchorMax.y >= 0.97f);

            // 会话列表未溢出时禁用内层 ScrollRect，让手指在列表区域滑动落到外层设置滚动
            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            rail.RefreshHandle();
            var viewportHit = chat.SessionsListRootForTest.Find("Scroll/Viewport");
            if (viewportHit != null)
            {
                // 内层 ScrollRect 已禁用，指针事件沿层级落到外层设置 ScrollRect（卡片下的 Scroll）
                var dragHandler = ExecuteEvents.GetEventHandler<IDragHandler>(viewportHit.gameObject);
                Check(report, "ui.rail.sessionListDragFallsThrough", true,
                    dragHandler != null
                    && dragHandler.transform == scroll.transform
                    && dragHandler.transform.parent == card.transform);
            }

            scroll.verticalNormalizedPosition = 1f;
            Canvas.ForceUpdateCanvases();
            rail.RefreshHandle();
        }

        private static Canvas ResolveCanvasComponent(RectTransform rect)
        {
            return rect != null ? rect.GetComponentInParent<Canvas>() : null;
        }

        private static Camera ResolveCanvasCamera(RectTransform rect)
        {
            var canvas = ResolveCanvasComponent(rect);
            return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera : null;
        }

        private static Vector2 ScreenPointInRect(RectTransform rect, float xFraction, float yFraction, Camera camera)
        {
            var local = new Vector3(
                Mathf.Lerp(rect.rect.xMin, rect.rect.xMax, xFraction),
                Mathf.Lerp(rect.rect.yMin, rect.rect.yMax, yFraction),
                0f);
            return RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(local));
        }

        private static void TapRail(RectTransform railRoot, Camera camera, float localY)
        {
            var screen = ScreenPointInRect(railRoot, 0.5f,
                Mathf.InverseLerp(railRoot.rect.yMin, railRoot.rect.yMax, localY), camera);
            var data = new PointerEventData(EventSystem.current)
            {
                position = screen,
                button = PointerEventData.InputButton.Left
            };
            ExecuteEvents.Execute(railRoot.gameObject, data, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(railRoot.gameObject, data, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(railRoot.gameObject, data, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(railRoot.gameObject, data, ExecuteEvents.pointerUpHandler);
        }

        private static int CountTypingTexts(ChatPanel chat)
        {
            var texts = chat.Root.GetComponentsInChildren<Text>(true);
            var count = 0;
            for (var i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && texts[i].text == ChatTexts.Typing)
                {
                    count++;
                }
            }

            return count;
        }

        private static void UiCapCases(TestReport report, ChatPanel chat, string modelId)
        {
            chat.Close();
            ResetRoot(Path.Combine(_workDir, "ui-cap-chat"));
            ChatConfigStore.EnsureModelSessions(modelId);
            ChatSessionInfo created;
            string error;
            for (var i = 1; i < ChatConfigStore.MaxSessionsPerModel; i++)
            {
                ChatConfigStore.CreateSession(modelId, out created, out error);
            }

            chat.Open();
            chat.ClickMenuForTest();
            Check(report, "ui.cap.rows", ChatConfigStore.MaxSessionsPerModel, chat.SessionRowCountForTest);
            Check(report, "ui.cap.scrollable", true,
                chat.SessionsScrollForTest != null && chat.SessionsScrollForTest.content != null
                && chat.SessionsScrollForTest.viewport != null
                && chat.SessionsScrollForTest.content.rect.height
                    > chat.SessionsScrollForTest.viewport.rect.height + 1f);
            Check(report, "ui.cap.listInnerScroll", true, chat.SessionsListScrollEnabledForTest);
            var beforeCurrent = chat.CurrentSessionIdForTest;
            var beforeRows = chat.SessionRowCountForTest;
            chat.NewChatButtonForTest.onClick.Invoke();
            Check(report, "ui.cap.status", true,
                chat.SettingsStatusForTest.Contains("上限")
                && chat.SettingsStatusForTest.Contains(ChatConfigStore.MaxSessionsPerModel.ToString()));
            Check(report, "ui.cap.rowsKept", beforeRows, chat.SessionRowCountForTest);
            Check(report, "ui.cap.currentKept", beforeCurrent, chat.CurrentSessionIdForTest);
            Check(report, "ui.cap.storeCount", ChatConfigStore.MaxSessionsPerModel,
                ChatConfigStore.ListSessions(modelId).Count);
        }

        // ------------------------------------------------------------------ 测试工具

        private static void ResetRoot(string root)
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
            Directory.CreateDirectory(root);
            ChatConfigStore.ResetTestHooks();
            ChatConfigStore.SetDataRootForTest(root);
        }

        private static T EnsureHostComponent<T>(ModelHost host) where T : Component
        {
            var comp = host.GetComponent<T>();
            if (comp == null)
            {
                comp = host.gameObject.AddComponent<T>();
            }

            return comp;
        }

        private static string ResolvePackage(string envKey, string fallback)
        {
            var env = Environment.GetEnvironmentVariable(envKey);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : fallback;
        }

        private static void InvokePrivate(object target, string method)
        {
            if (target == null) return;
            var info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (info != null) info.Invoke(target, null);
        }

        private sealed class SimpleLlmServer : IDisposable
        {
            private readonly TcpListener _listener;
            private readonly Thread _thread;
            private readonly object _lock = new object();
            private readonly Queue<string> _replies = new Queue<string>();
            private volatile bool _stop;
            private int _requestCount;

            public SimpleLlmServer()
            {
                _listener = new TcpListener(IPAddress.Loopback, 0);
                _listener.Start();
                var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                BaseUrl = "http://127.0.0.1:" + port + "/v1";
                _thread = new Thread(AcceptLoop) { IsBackground = true };
                _thread.Start();
            }

            public string BaseUrl { get; private set; }

            public int RequestCount
            {
                get { lock (_lock) return _requestCount; }
            }

            public void EnqueueReply(string reply)
            {
                lock (_lock) _replies.Enqueue(reply ?? "ok");
            }

            private void AcceptLoop()
            {
                while (!_stop)
                {
                    try
                    {
                        var client = _listener.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(_ => HandleClient(client));
                    }
                    catch (Exception)
                    {
                        if (_stop) return;
                    }
                }
            }

            private void HandleClient(TcpClient client)
            {
                try
                {
                    using (client)
                    using (var stream = client.GetStream())
                    {
                        stream.ReadTimeout = 5000;
                        stream.WriteTimeout = 5000;
                        var headerBytes = new List<byte>();
                        var buffer = new byte[4096];
                        var headerEnd = -1;
                        while (headerEnd < 0)
                        {
                            var read = stream.Read(buffer, 0, buffer.Length);
                            if (read <= 0) break;
                            for (var i = 0; i < read; i++) headerBytes.Add(buffer[i]);
                            var text = Encoding.ASCII.GetString(headerBytes.ToArray());
                            headerEnd = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
                        }

                        if (headerEnd < 0) return;
                        var headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
                        var contentLength = 0;
                        var lines = headerText.Split(new[] { "\r\n" }, StringSplitOptions.None);
                        for (var i = 0; i < lines.Length; i++)
                        {
                            if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                            {
                                int.TryParse(lines[i].Substring("Content-Length:".Length).Trim(), out contentLength);
                            }
                        }

                        var alreadyBody = headerBytes.Count - (headerEnd + 4);
                        var remaining = contentLength - alreadyBody;
                        while (remaining > 0)
                        {
                            var read = stream.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                            if (read <= 0) break;
                            remaining -= read;
                        }

                        string reply;
                        lock (_lock)
                        {
                            _requestCount++;
                            reply = _replies.Count > 0 ? _replies.Dequeue() : "ok";
                        }

                        var body = "{\"choices\":[{\"message\":{\"content\":\""
                            + JsonEscape(reply) + "\"}}]}";
                        var bodyBytes = Encoding.UTF8.GetBytes(body);
                        var head = "HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\n"
                            + "Content-Length: " + bodyBytes.Length + "\r\nConnection: close\r\n\r\n";
                        var headBytes = Encoding.ASCII.GetBytes(head);
                        stream.Write(headBytes, 0, headBytes.Length);
                        stream.Write(bodyBytes, 0, bodyBytes.Length);
                        stream.Flush();
                    }
                }
                catch (Exception)
                {
                    // 客户端取消/断开：测试服务端忽略该连接
                }
            }

            private static string JsonEscape(string value)
            {
                return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")
                    .Replace("\n", "\\n").Replace("\r", "\\r");
            }

            public void Dispose()
            {
                _stop = true;
                try
                {
                    _listener.Stop();
                }
                catch (Exception)
                {
                    // 停止监听失败忽略
                }
            }
        }

        private static void Check(TestReport report, string name, bool pass, string detail)
        {
            AddCase(report, name, "True", detail, pass);
        }

        private static void Check(TestReport report, string name, bool expected, bool actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, string expected, string actual)
        {
            var pass = string.Equals(expected, actual, StringComparison.Ordinal);
            AddCase(report, name, expected, actual, pass);
        }

        private static void Check(TestReport report, string name, int expected, int actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, ChatSessionOpResult expected,
            ChatSessionOpResult actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void Check(TestReport report, string name, ChatRecordImportStatus expected,
            ChatRecordImportStatus actual)
        {
            var pass = expected == actual;
            AddCase(report, name, expected.ToString(), actual.ToString(), pass);
        }

        private static void AddCase(TestReport report, string name, string expected, string actual, bool pass)
        {
            report.cases.Add(new CaseResult { name = name, expected = expected, actual = actual, pass = pass });
        }
    }
}
