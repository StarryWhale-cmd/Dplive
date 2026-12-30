using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>剧场当前角色对记录导出/导入：JSON 不含 API Key/人设/布局；导入校验失败不改当前记录。</summary>
    public static class MultiRecordTransfer
    {
        public static string BuildExportJson(string modelAId, string modelBId, string modelAName,
            string modelBName)
        {
            var a = modelAId ?? string.Empty;
            var b = modelBId ?? string.Empty;
            var file = new MultiRecordExportFile
            {
                version = 1,
                modelAId = a,
                modelBId = b,
                modelAName = modelAName ?? string.Empty,
                modelBName = modelBName ?? string.Empty,
                exportedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                messages = ChatConfigStore.LoadMultiFullHistory(a, b)
            };
            return JsonUtility.ToJson(file, true);
        }

        public static string BuildFileName(string modelAName, string modelBName, DateTime now)
        {
            return "multi-" + SafePart(modelAName, "A", 16) + "-" + SafePart(modelBName, "B", 16)
                + "-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".json";
        }

        private static string SafePart(string value, string fallback, int maxLength)
        {
            var raw = (value ?? string.Empty).Trim();
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < maxLength; i++)
            {
                var c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_') sb.Append(c);
            }

            return sb.Length > 0 ? sb.ToString() : fallback;
        }

        public static MultiImportAudit AuditImport(string json, string expectedA, string expectedB)
        {
            var audit = new MultiImportAudit();
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fail(audit, MultiImportStatus.Invalid, "文件为空");
            }

            if (Encoding.UTF8.GetByteCount(json) > ChatConfigStore.MaxImportBytes)
            {
                return Fail(audit, MultiImportStatus.TooLarge, "文件过大（上限 4MB）");
            }

            object parsed;
            try
            {
                parsed = MiniJson.Parse(json);
            }
            catch (Exception e)
            {
                return Fail(audit, MultiImportStatus.Invalid, "JSON 格式错误：" + e.Message);
            }

            var root = MiniJson.AsObject(parsed);
            if (root == null) return Fail(audit, MultiImportStatus.Invalid, "根节点必须是 JSON 对象");
            object versionValue;
            if (!root.TryGetValue("version", out versionValue) || MiniJson.AsInt(versionValue, 0) != 1)
            {
                return Fail(audit, MultiImportStatus.Invalid, "不支持的记录版本（需要 version=1）");
            }

            object aValue;
            object bValue;
            if (!root.TryGetValue("modelAId", out aValue) || !(aValue is string))
            {
                return Fail(audit, MultiImportStatus.Invalid, "缺少 modelAId");
            }

            if (!root.TryGetValue("modelBId", out bValue) || !(bValue is string))
            {
                return Fail(audit, MultiImportStatus.Invalid, "缺少 modelBId");
            }

            var importA = ((string)aValue).Trim();
            var importB = ((string)bValue).Trim();
            if (importA.Length == 0 || importA.Length > 128 || importB.Length == 0 || importB.Length > 128)
            {
                return Fail(audit, MultiImportStatus.Invalid, "角色模型 id 为空或过长");
            }

            object messagesValue;
            if (!root.TryGetValue("messages", out messagesValue))
            {
                return Fail(audit, MultiImportStatus.Invalid, "缺少 messages");
            }

            var array = MiniJson.AsArray(messagesValue);
            if (array == null) return Fail(audit, MultiImportStatus.Invalid, "messages 必须是数组");
            if (array.Count > ChatConfigStore.MaxImportMessages)
            {
                return Fail(audit, MultiImportStatus.Invalid,
                    "消息数量过多（上限 " + ChatConfigStore.MaxImportMessages + " 条）");
            }

            for (var i = 0; i < array.Count; i++)
            {
                var item = MiniJson.AsObject(array[i]);
                if (item == null)
                {
                    return Fail(audit, MultiImportStatus.Invalid, "第 " + (i + 1) + " 条消息格式不对");
                }

                object whoValue;
                object contentValue;
                if (!item.TryGetValue("who", out whoValue) || !(whoValue is string))
                {
                    return Fail(audit, MultiImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 who");
                }

                var whoRaw = ((string)whoValue).Trim().ToLowerInvariant();
                string who;
                if (whoRaw == "user") who = "user";
                else if (whoRaw == "a") who = "A";
                else if (whoRaw == "b") who = "B";
                else return Fail(audit, MultiImportStatus.Invalid, "第 " + (i + 1) + " 条消息 who 非法");

                if (!item.TryGetValue("content", out contentValue) || !(contentValue is string))
                {
                    return Fail(audit, MultiImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 content");
                }

                var content = (string)contentValue;
                if (content.Length > ChatConfigStore.MaxImportMessageLength)
                {
                    return Fail(audit, MultiImportStatus.Invalid, "第 " + (i + 1) + " 条消息内容过长");
                }

                audit.Messages.Add(new MultiMessage(who, content));
            }

            var ea = expectedA ?? string.Empty;
            var eb = expectedB ?? string.Empty;
            if (!string.Equals(importA, ea, StringComparison.Ordinal)
                || !string.Equals(importB, eb, StringComparison.Ordinal))
            {
                audit.Status = MultiImportStatus.ModelMismatch;
                audit.ModelAId = importA;
                audit.ModelBId = importB;
                audit.Error = "该剧场记录属于角色对「" + importA + " × " + importB
                    + "」，与当前角色对「" + ea + " × " + eb + "」不匹配，已阻止导入；当前记录未修改。";
                return audit;
            }

            audit.Status = MultiImportStatus.Ok;
            audit.ModelAId = importA;
            audit.ModelBId = importB;
            return audit;
        }

        public static bool ApplyImport(string modelAId, string modelBId, MultiImportAudit audit)
        {
            if (audit == null || audit.Status != MultiImportStatus.Ok) return false;
            if (!string.Equals(audit.ModelAId ?? string.Empty, modelAId ?? string.Empty, StringComparison.Ordinal)
                || !string.Equals(audit.ModelBId ?? string.Empty, modelBId ?? string.Empty, StringComparison.Ordinal))
            {
                return false;
            }

            return ChatConfigStore.ReplaceMultiHistory(modelAId, modelBId, audit.Messages);
        }

        private static MultiImportAudit Fail(MultiImportAudit audit, MultiImportStatus status, string error)
        {
            audit.Status = status;
            audit.Error = error ?? string.Empty;
            return audit;
        }
    }
}
