using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    [Serializable]
    public sealed class ChatRecordExportFile
    {
        public int version = 1;
        public string modelId = string.Empty;
        public string modelName = string.Empty;
        public string sessionId = string.Empty;
        public string title = string.Empty;
        public bool manualTitle;
        public string exportedAt = string.Empty;
        public List<ChatMessage> messages = new List<ChatMessage>();
    }

    public enum ChatRecordImportStatus
    {
        Ok = 0,
        Invalid = 1,
        TooLarge = 2,
        ModelMismatch = 3
    }

    public sealed class ChatRecordImportAudit
    {
        public ChatRecordImportStatus Status;
        public string Error = string.Empty;
        public string ModelId = string.Empty;
        public string ModelName = string.Empty;
        public string SessionId = string.Empty;
        public string Title = string.Empty;
        public bool ManualTitle;
        public readonly List<ChatMessage> Messages = new List<ChatMessage>();
    }

    /// <summary>
    /// 当前会话导出/导入：JSON 含 version/modelId/modelName/sessionId/title/manualTitle/exportedAt/messages，
    /// 不含 API Key、人设、头像、归档路径；导入校验失败不修改当前会话。
    /// </summary>
    public static class ChatRecordTransfer
    {
        public static string BuildExportJson(string modelId, string modelName)
        {
            var id = modelId ?? string.Empty;
            var session = ChatConfigStore.CurrentSessionInfo(id);
            var messages = ChatConfigStore.LoadCurrentFullHistory(id);
            var file = new ChatRecordExportFile
            {
                version = 1,
                modelId = id,
                modelName = modelName ?? string.Empty,
                sessionId = session.id,
                title = session.title,
                manualTitle = session.manualTitle,
                exportedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                messages = messages
            };
            return JsonUtility.ToJson(file, true);
        }

        public static string BuildFileName(string modelName, string sessionTitle, DateTime now)
        {
            var model = SafePart(modelName, "model", 24);
            var title = SafePart(sessionTitle, ChatConfigStore.DefaultSessionTitle, 20);
            return "chat-" + model + "-" + title + "-"
                + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
        }

        private static string SafePart(string value, string fallback, int maxLength)
        {
            var raw = (value ?? string.Empty).Trim();
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < maxLength; i++)
            {
                var c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 0 ? sb.ToString() : fallback;
        }

        public static ChatRecordImportAudit AuditImport(string json, string expectedModelId)
        {
            var audit = new ChatRecordImportAudit();
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "文件为空");
            }

            if (Encoding.UTF8.GetByteCount(json) > ChatConfigStore.MaxImportBytes)
            {
                return Fail(audit, ChatRecordImportStatus.TooLarge, "文件过大（上限 4MB）");
            }

            object parsed;
            try
            {
                parsed = MiniJson.Parse(json);
            }
            catch (Exception e)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "JSON 格式错误：" + e.Message);
            }

            var root = MiniJson.AsObject(parsed);
            if (root == null)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "根节点必须是 JSON 对象");
            }

            object versionValue;
            if (!root.TryGetValue("version", out versionValue)
                || MiniJson.AsInt(versionValue, 0) != 1)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "不支持的记录版本（需要 version=1）");
            }

            object modelIdValue;
            if (!root.TryGetValue("modelId", out modelIdValue) || !(modelIdValue is string))
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "缺少 modelId");
            }

            var importedModelId = ((string)modelIdValue).Trim();
            if (importedModelId.Length == 0 || importedModelId.Length > 128)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "modelId 为空或过长");
            }

            var modelName = string.Empty;
            object modelNameValue;
            if (root.TryGetValue("modelName", out modelNameValue))
            {
                if (!(modelNameValue is string))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "modelName 必须是字符串");
                }

                modelName = ((string)modelNameValue).Trim();
                if (modelName.Length > 128)
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "modelName 过长");
                }
            }

            var title = string.Empty;
            object titleValue;
            if (root.TryGetValue("title", out titleValue))
            {
                if (!(titleValue is string))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "title 必须是字符串");
                }

                title = ((string)titleValue).Trim();
                if (title.Length > 128)
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "title 过长");
                }
            }

            var manualTitle = false;
            object manualTitleValue;
            if (root.TryGetValue("manualTitle", out manualTitleValue))
            {
                if (!(manualTitleValue is bool))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "manualTitle 必须是布尔值");
                }

                manualTitle = (bool)manualTitleValue;
            }
            else
            {
                manualTitle = title.Length > 0
                    && !string.Equals(title, ChatConfigStore.DefaultSessionTitle, StringComparison.Ordinal);
            }

            var sessionId = string.Empty;
            object sessionValue;
            if (root.TryGetValue("sessionId", out sessionValue))
            {
                if (!(sessionValue is string))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "sessionId 必须是字符串");
                }

                sessionId = ((string)sessionValue).Trim();
                if (sessionId.Length > 128)
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "sessionId 过长");
                }
            }

            object exportedAtValue;
            if (root.TryGetValue("exportedAt", out exportedAtValue) && !(exportedAtValue is string))
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "exportedAt 必须是字符串");
            }

            object messagesValue;
            if (!root.TryGetValue("messages", out messagesValue))
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "缺少 messages");
            }

            var array = MiniJson.AsArray(messagesValue);
            if (array == null)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid, "messages 必须是数组");
            }

            if (array.Count > ChatConfigStore.MaxImportMessages)
            {
                return Fail(audit, ChatRecordImportStatus.Invalid,
                    "消息数量过多（上限 " + ChatConfigStore.MaxImportMessages + " 条）");
            }

            for (var i = 0; i < array.Count; i++)
            {
                var item = MiniJson.AsObject(array[i]);
                if (item == null)
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "第 " + (i + 1) + " 条消息格式不对");
                }

                object roleValue;
                object contentValue;
                if (!item.TryGetValue("role", out roleValue) || !(roleValue is string))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 role");
                }

                var role = ((string)roleValue).Trim().ToLowerInvariant();
                if (role != "user" && role != "assistant")
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid,
                        "第 " + (i + 1) + " 条消息 role 非法");
                }

                if (!item.TryGetValue("content", out contentValue) || !(contentValue is string))
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 content");
                }

                var content = (string)contentValue;
                if (content.Length > ChatConfigStore.MaxImportMessageLength)
                {
                    return Fail(audit, ChatRecordImportStatus.Invalid,
                        "第 " + (i + 1) + " 条消息内容过长");
                }

                audit.Messages.Add(new ChatMessage(role, content));
            }

            if (!string.Equals(importedModelId, expectedModelId ?? string.Empty, StringComparison.Ordinal))
            {
                audit.Status = ChatRecordImportStatus.ModelMismatch;
                audit.ModelId = importedModelId;
                audit.ModelName = modelName;
                var label = modelName.Length > 0 ? modelName + "（" + importedModelId + "）" : importedModelId;
                audit.Error = "该聊天记录属于模型「" + label + "」，与当前聊天模型不匹配，已阻止导入；当前记录未修改。";
                return audit;
            }

            audit.Status = ChatRecordImportStatus.Ok;
            audit.ModelId = importedModelId;
            audit.ModelName = modelName;
            audit.SessionId = sessionId;
            audit.Title = title;
            audit.ManualTitle = manualTitle;
            return audit;
        }

        public static bool ApplyImport(string modelId, ChatRecordImportAudit audit)
        {
            if (audit == null || audit.Status != ChatRecordImportStatus.Ok)
            {
                return false;
            }

            return ChatConfigStore.ReplaceCurrentSessionMessages(modelId, audit.Messages, audit.Title,
                audit.ManualTitle);
        }

        private static ChatRecordImportAudit Fail(ChatRecordImportAudit audit,
            ChatRecordImportStatus status, string message)
        {
            audit.Status = status;
            audit.Error = message ?? string.Empty;
            return audit;
        }

        public static void ExportRecord(string fileName, string content, Action<string> onDone,
            Action onCancelled, Action<string> onError)
        {
            var safeName = string.IsNullOrEmpty(fileName) ? "chat-record.json" : fileName;
            var body = content ?? string.Empty;
#if UNITY_EDITOR
            var hook = TestExportHandler;
            if (hook != null)
            {
                LastExportFileName = safeName;
                LastExportContent = body;
                string result;
                try
                {
                    result = hook(safeName, body) ?? "OK";
                }
                catch (Exception e)
                {
                    result = "EXCEPTION:" + e.Message;
                }

                if (string.Equals(result, "OK", StringComparison.Ordinal))
                {
                    onDone?.Invoke("editor://" + safeName);
                }
                else if (string.Equals(result, "CANCELLED", StringComparison.Ordinal))
                {
                    onCancelled?.Invoke();
                }
                else
                {
                    onError?.Invoke(result);
                }

                return;
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var bridge = ChatRecordTransferBridge.Ensure();
                bridge.SetExportHandlers(onDone, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.ProfileExportPicker"))
                {
                    picker.CallStatic("Open", bridge.gameObject.name, safeName, body);
                }
            }
            catch (Exception e)
            {
                onError?.Invoke("PLUGIN:" + e.Message);
            }
#else
            onError?.Invoke("UNSUPPORTED");
#endif
        }

        public static void PickImport(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
#if UNITY_EDITOR
            var hook = TestImportHandler;
            if (hook != null)
            {
                hook(onPicked, onCancelled, onError);
                return;
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var bridge = ChatRecordTransferBridge.Ensure();
                bridge.SetImportHandlers(onPicked, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.ChatRecordImportPicker"))
                {
                    picker.CallStatic("Open", bridge.gameObject.name);
                }
            }
            catch (Exception e)
            {
                onError?.Invoke("PLUGIN:" + e.Message);
            }
#else
            onError?.Invoke("UNSUPPORTED");
#endif
        }

#if UNITY_EDITOR
        public static Action<Action<string>, Action, Action<string>> TestImportHandler;
        public static Func<string, string, string> TestExportHandler;
        public static string LastExportFileName = string.Empty;
        public static string LastExportContent = string.Empty;

        public static void ResetTestHooks()
        {
            TestImportHandler = null;
            TestExportHandler = null;
            LastExportFileName = string.Empty;
            LastExportContent = string.Empty;
        }
#endif
    }

    public sealed class ChatRecordTransferBridge : MonoBehaviour
    {
        private static ChatRecordTransferBridge _instance;
        private Action<string> _onImportPicked;
        private Action _onImportCancelled;
        private Action<string> _onImportError;
        private Action<string> _onExportDone;
        private Action _onExportCancelled;
        private Action<string> _onExportError;

        public static ChatRecordTransferBridge Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = UnityEngine.Object.FindObjectOfType<ChatRecordTransferBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetChatRecordBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<ChatRecordTransferBridge>();
            return _instance;
        }

        public void SetImportHandlers(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
            _onImportPicked = onPicked;
            _onImportCancelled = onCancelled;
            _onImportError = onError;
        }

        public void SetExportHandlers(Action<string> onDone, Action onCancelled, Action<string> onError)
        {
            _onExportDone = onDone;
            _onExportCancelled = onCancelled;
            _onExportError = onError;
        }

        public void OnImportPicked(string path)
        {
            var callback = _onImportPicked;
            ClearImport();
            callback?.Invoke(path ?? string.Empty);
        }

        public void OnImportError(string code)
        {
            var error = _onImportError;
            var cancelled = _onImportCancelled;
            ClearImport();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }

            error?.Invoke(code ?? string.Empty);
        }

        public void OnExportDone(string uri)
        {
            var callback = _onExportDone;
            ClearExport();
            callback?.Invoke(uri ?? string.Empty);
        }

        public void OnExportError(string code)
        {
            var error = _onExportError;
            var cancelled = _onExportCancelled;
            ClearExport();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }

            error?.Invoke(code ?? string.Empty);
        }

        private void ClearImport()
        {
            _onImportPicked = null;
            _onImportCancelled = null;
            _onImportError = null;
        }

        private void ClearExport()
        {
            _onExportDone = null;
            _onExportCancelled = null;
            _onExportError = null;
        }
    }
}
