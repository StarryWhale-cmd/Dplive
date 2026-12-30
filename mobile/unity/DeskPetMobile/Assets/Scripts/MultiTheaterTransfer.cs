using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DeskPet.Story;
using UnityEngine;

namespace DeskPet
{
    /// <summary>
    /// D-2 V2 剧场导出/导入：完整场景 + live/archive 消息 + 自定义背景图（JPEG base64），
    /// 不含 API Key/API 配置/本地路径；导入校验模型/schema/大小/图片解码，失败不改当前剧场。
    /// </summary>
    public static class MultiTheaterTransfer
    {
        public static string BuildExportJson(string theaterId, out string error)
        {
            error = string.Empty;
            var info = ChatConfigStore.GetMultiTheater(theaterId);
            if (info == null)
            {
                error = "当前剧场不存在";
                return string.Empty;
            }

            var messages = ChatConfigStore.LoadMultiTheaterFullHistory(info.id);
            if (messages.Count > ChatConfigStore.MaxImportMessages)
            {
                error = "消息数量过多（上限 " + ChatConfigStore.MaxImportMessages + " 条）";
                return string.Empty;
            }

            var base64 = string.Empty;
            if (string.Equals(info.bgPreset, MultiBackgroundStore.PresetCustom, StringComparison.Ordinal))
            {
                byte[] bytes;
                if (!MultiBackgroundStore.TryReadCustomBytes(info.id, out bytes))
                {
                    error = "自定义背景图缺失或损坏，无法导出";
                    return string.Empty;
                }

                base64 = Convert.ToBase64String(bytes);
            }

            var file = new MultiTheaterExportFile
            {
                version = 2,
                modelAId = info.modelAId,
                modelAName = info.modelAName,
                modelBId = info.modelBId,
                modelBName = info.modelBName,
                sessionId = info.id,
                title = info.title,
                manualTitle = info.manualTitle,
                exportedAt = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                world = info.world,
                mode = info.mode,
                exprControl = info.exprControl,
                personaA = info.personaA != null ? info.personaA.Clone() : new ChatPersona(),
                personaB = info.personaB != null ? info.personaB.Clone() : new ChatPersona(),
                layout = MultiTheaterInfo.CloneLayout(info.layout),
                font = info.font != null
                    ? new StoryFontSettings { family = info.font.family, size = info.font.size, line = info.font.line }
                    : new StoryFontSettings(),
                bgPreset = info.bgPreset,
                bgLastPreset = info.bgLastPreset,
                background = info.sceneBg ?? string.Empty,
                backgroundImageMime = "image/jpeg",
                backgroundImageBase64 = base64,
                messages = messages
            };
            var json = JsonUtility.ToJson(file, true);
            if (Encoding.UTF8.GetByteCount(json) > ChatConfigStore.MaxTheaterTransferBytes)
            {
                error = "导出内容过大（上限 4MB）";
                return string.Empty;
            }

            return json;
        }

        public static string BuildFileName(string title, DateTime now)
        {
            return "theater-" + SafePart(title, "theater", 20)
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

        public static MultiTheaterImportAudit AuditImport(string json, string[] availableModelIds,
            bool hasBuiltIn)
        {
            var audit = new MultiTheaterImportAudit();
            if (string.IsNullOrWhiteSpace(json))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "文件为空");
            }

            if (Encoding.UTF8.GetByteCount(json) > ChatConfigStore.MaxTheaterTransferBytes)
            {
                return Fail(audit, MultiTheaterImportStatus.TooLarge, "文件过大（上限 4MB）");
            }

            object parsed;
            try
            {
                parsed = MiniJson.Parse(json);
            }
            catch (Exception e)
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "JSON 格式错误：" + e.Message);
            }

            var root = MiniJson.AsObject(parsed);
            if (root == null) return Fail(audit, MultiTheaterImportStatus.Invalid, "根节点必须是 JSON 对象");

            object versionValue;
            if (!root.TryGetValue("version", out versionValue) || !(versionValue is double)
                || Math.Abs((double)versionValue - 2d) > 0.0001d)
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "不支持的剧场记录版本（需要 version=2）");
            }

            string modelAId;
            string modelBId;
            string modelAName;
            string modelBName;
            string sessionId;
            string exportedAt;
            string error;
            if (!ReadString(root, "modelAId", true, 128, out modelAId, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "modelBId", true, 128, out modelBId, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "modelAName", false, 128, out modelAName, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "modelBName", false, 128, out modelBName, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "sessionId", false, 128, out sessionId, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "exportedAt", false, 128, out exportedAt, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            modelAId = modelAId.Trim();
            modelBId = modelBId.Trim();
            modelAName = modelAName.Trim();
            modelBName = modelBName.Trim();

            if (modelBId.Length == 0)
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "modelBId 不能为空");
            }

            if (string.Equals(modelAId, modelBId, StringComparison.Ordinal))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "角色 A 与角色 B 不能是同一个模型");
            }

            var available = availableModelIds ?? new string[0];
            if (modelAId.Length == 0)
            {
                if (!hasBuiltIn)
                {
                    return Fail(audit, MultiTheaterImportStatus.ModelUnavailable,
                        "导入的剧场角色 A 使用内置模型，但当前没有可用的内置模型");
                }
            }
            else if (!ContainsModel(available, modelAId))
            {
                return Fail(audit, MultiTheaterImportStatus.ModelUnavailable,
                    "导入的剧场角色 A 模型不存在或不可用：" + modelAId);
            }

            if (!ContainsModel(available, modelBId))
            {
                return Fail(audit, MultiTheaterImportStatus.ModelUnavailable,
                    "导入的剧场角色 B 模型不存在或不可用：" + modelBId);
            }

            string title;
            string world;
            string mode;
            if (!ReadString(root, "title", false, 128, out title, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadString(root, "world", false, ChatConfigStore.MaxTextLength * 2, out world, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            var manualTitle = false;
            object manualTitleValue;
            if (root.TryGetValue("manualTitle", out manualTitleValue))
            {
                if (!(manualTitleValue is bool))
                {
                    return Fail(audit, MultiTheaterImportStatus.Invalid, "manualTitle 必须是布尔值");
                }

                manualTitle = (bool)manualTitleValue;
            }

            if (!ReadRequiredString(root, "mode", out mode, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            mode = mode.Trim().ToLowerInvariant();
            if (mode != "random" && mode != "round" && mode != "director")
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "mode 非法");
            }

            var exprControl = true;
            object exprValue;
            if (root.TryGetValue("exprControl", out exprValue))
            {
                if (!(exprValue is bool)) return Fail(audit, MultiTheaterImportStatus.Invalid, "exprControl 必须是布尔值");
                exprControl = (bool)exprValue;
            }

            object personaAValue;
            object personaBValue;
            if (!root.TryGetValue("personaA", out personaAValue) || !(personaAValue is Dictionary<string, object>))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "缺少 personaA");
            }

            if (!root.TryGetValue("personaB", out personaBValue) || !(personaBValue is Dictionary<string, object>))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "缺少 personaB");
            }

            ChatPersona personaA;
            ChatPersona personaB;
            if (!ParsePersona(MiniJson.AsObject(personaAValue), "personaA", out personaA, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ParsePersona(MiniJson.AsObject(personaBValue), "personaB", out personaB, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);

            MultiLayout layout;
            if (!ParseLayout(root, out layout, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            StoryFontSettings font;
            if (!ParseFont(root, out font, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);

            string bgPresetRaw;
            string bgLastRaw;
            if (!ReadRequiredString(root, "bgPreset", out bgPresetRaw, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            if (!ReadRequiredString(root, "bgLastPreset", out bgLastRaw, out error)) return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            bgPresetRaw = bgPresetRaw.Trim();
            bgLastRaw = bgLastRaw.Trim();
            if (!MultiBackgroundStore.IsBasePreset(bgPresetRaw)
                && !string.Equals(bgPresetRaw, MultiBackgroundStore.PresetCustom, StringComparison.Ordinal))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "bgPreset 非法");
            }

            if (!MultiBackgroundStore.IsBasePreset(bgLastRaw)
                && !string.Equals(bgLastRaw, "warm", StringComparison.Ordinal))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "bgLastPreset 非法");
            }

            string sceneBackground;
            if (!ReadString(root, "background", false, StoryImageLibrary.MaxNameLength + 8, out sceneBackground, out error))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            }
            sceneBackground = MultiSceneBackground.NormalizeName(sceneBackground);

            string base64;
            if (!ReadString(root, "backgroundImageBase64", false, MultiBackgroundStore.MaxImportBase64Chars,
                    out base64, out error))
            {
                if (!string.IsNullOrEmpty(error) && error.Contains("过长"))
                {
                    return Fail(audit, MultiTheaterImportStatus.TooLarge, "背景图片过大");
                }

                return Fail(audit, MultiTheaterImportStatus.Invalid, error);
            }

            byte[] jpeg = null;
            var hasCustom = !string.IsNullOrWhiteSpace(base64);
            if (hasCustom)
            {
                if (!MultiBackgroundStore.DecodeExportBase64(base64, out jpeg, out error))
                {
                    var status = !string.IsNullOrEmpty(error) && error.Contains("过大")
                        ? MultiTheaterImportStatus.TooLarge : MultiTheaterImportStatus.Invalid;
                    return Fail(audit, status, string.IsNullOrEmpty(error) ? "背景图片损坏" : error);
                }

                if (jpeg == null || jpeg.Length <= 0)
                {
                    return Fail(audit, MultiTheaterImportStatus.Invalid, "背景图片损坏");
                }
            }

            if (string.Equals(bgPresetRaw, MultiBackgroundStore.PresetCustom, StringComparison.Ordinal) && !hasCustom)
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "自定义背景缺少图片数据");
            }

            object messagesValue;
            if (!root.TryGetValue("messages", out messagesValue))
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid, "缺少 messages");
            }

            var array = MiniJson.AsArray(messagesValue);
            if (array == null) return Fail(audit, MultiTheaterImportStatus.Invalid, "messages 必须是数组");
            if (array.Count > ChatConfigStore.MaxImportMessages)
            {
                return Fail(audit, MultiTheaterImportStatus.Invalid,
                    "消息数量过多（上限 " + ChatConfigStore.MaxImportMessages + " 条）");
            }

            var messages = new List<MultiMessage>();
            for (var i = 0; i < array.Count; i++)
            {
                var item = MiniJson.AsObject(array[i]);
                if (item == null) return Fail(audit, MultiTheaterImportStatus.Invalid, "第 " + (i + 1) + " 条消息格式不对");
                object whoValue;
                object contentValue;
                if (!item.TryGetValue("who", out whoValue) || !(whoValue is string))
                {
                    return Fail(audit, MultiTheaterImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 who");
                }

                var whoRaw = ((string)whoValue).Trim().ToLowerInvariant();
                string who;
                if (whoRaw == "user") who = "user";
                else if (whoRaw == "a") who = "A";
                else if (whoRaw == "b") who = "B";
                else return Fail(audit, MultiTheaterImportStatus.Invalid, "第 " + (i + 1) + " 条消息 who 非法");
                if (!item.TryGetValue("content", out contentValue) || !(contentValue is string))
                {
                    return Fail(audit, MultiTheaterImportStatus.Invalid, "第 " + (i + 1) + " 条消息缺少 content");
                }

                var content = (string)contentValue;
                if (content.Length > ChatConfigStore.MaxImportMessageLength)
                {
                    return Fail(audit, MultiTheaterImportStatus.Invalid, "第 " + (i + 1) + " 条消息内容过长");
                }

                messages.Add(new MultiMessage(who, content));
            }

            audit.Status = MultiTheaterImportStatus.Ok;
            audit.ModelAId = modelAId;
            audit.ModelAName = modelAName;
            audit.ModelBId = modelBId;
            audit.ModelBName = modelBName;
            audit.Title = title.Trim();
            audit.ManualTitle = manualTitle;
            audit.World = world;
            audit.Mode = mode;
            audit.ExprControl = exprControl;
            audit.PersonaA = personaA;
            audit.PersonaB = personaB;
            audit.Layout = layout;
            audit.Font = font;
            audit.BgPreset = hasCustom ? MultiBackgroundStore.PresetCustom
                : MultiBackgroundStore.NormalizeBasePreset(bgPresetRaw);
            audit.BgLastPreset = MultiBackgroundStore.NormalizeBasePreset(bgLastRaw);
            audit.Background = sceneBackground;
            audit.HasCustomBackground = hasCustom;
            audit.BackgroundJpeg = jpeg;
            audit.Messages.Clear();
            audit.Messages.AddRange(messages);
            return audit;
        }

        public static bool ApplyImport(string currentId, MultiTheaterImportAudit audit, out string error)
        {
            return ChatConfigStore.ApplyMultiTheaterImport(currentId, audit, out error);
        }

        private static bool ParsePersona(Dictionary<string, object> obj, string label, out ChatPersona persona,
            out string error)
        {
            persona = new ChatPersona();
            error = string.Empty;
            if (obj == null)
            {
                error = label + " 格式不对";
                return false;
            }

            string name;
            string desc;
            string style;
            string greeting;
            string freePrompt;
            if (!ReadString(obj, "name", false, ChatConfigStore.MaxNameLength, out name, out error)
                || !ReadString(obj, "desc", false, ChatConfigStore.MaxTextLength, out desc, out error)
                || !ReadString(obj, "style", false, ChatConfigStore.MaxTextLength, out style, out error)
                || !ReadString(obj, "greeting", false, ChatConfigStore.MaxTextLength, out greeting, out error)
                || !ReadString(obj, "freePrompt", false, ChatConfigStore.MaxFreePromptLength, out freePrompt, out error))
            {
                error = label + "：" + error;
                return false;
            }

            var enabled = false;
            object enabledValue;
            if (obj.TryGetValue("freePromptEnabled", out enabledValue))
            {
                if (!(enabledValue is bool))
                {
                    error = label + ".freePromptEnabled 必须是布尔值";
                    return false;
                }

                enabled = (bool)enabledValue;
            }

            persona = new ChatPersona
            {
                name = name,
                desc = desc,
                style = style,
                greeting = greeting,
                freePrompt = freePrompt,
                freePromptEnabled = enabled
            };
            return true;
        }

        private static bool ParseLayout(Dictionary<string, object> root, out MultiLayout layout, out string error)
        {
            layout = new MultiLayout();
            error = string.Empty;
            object value;
            if (!root.TryGetValue("layout", out value) || !(value is Dictionary<string, object>))
            {
                error = "缺少 layout";
                return false;
            }

            var obj = MiniJson.AsObject(value);
            double aFraction;
            double bFraction;
            double aOffsetY;
            double bOffsetY;
            double scaleA;
            double scaleB;
            if (!ReadNumber(obj, "aFraction", out aFraction, out error)
                || !ReadNumber(obj, "bFraction", out bFraction, out error)
                || !ReadNumber(obj, "aOffsetY", out aOffsetY, out error)
                || !ReadNumber(obj, "bOffsetY", out bOffsetY, out error)
                || !ReadNumber(obj, "scaleA", out scaleA, out error)
                || !ReadNumber(obj, "scaleB", out scaleB, out error))
            {
                error = "layout：" + error;
                return false;
            }

            layout = new MultiLayout
            {
                version = 2,
                aFraction = MultiLayoutMath.ClampFraction((float)aFraction),
                bFraction = MultiLayoutMath.ClampFraction((float)bFraction),
                aOffsetY = MultiLayoutMath.ClampCenterY((float)aOffsetY),
                bOffsetY = MultiLayoutMath.ClampCenterY((float)bOffsetY),
                scaleA = MultiLayoutMath.ClampScaleA((float)scaleA),
                scaleB = MultiLayoutMath.ClampScaleB((float)scaleB)
            };
            return true;
        }

        private static bool ParseFont(Dictionary<string, object> root, out StoryFontSettings font, out string error)
        {
            font = new StoryFontSettings();
            error = string.Empty;
            object value;
            if (!root.TryGetValue("font", out value) || !(value is Dictionary<string, object>))
            {
                error = "缺少 font";
                return false;
            }

            var obj = MiniJson.AsObject(value);
            object familyValue;
            if (!obj.TryGetValue("family", out familyValue) || !(familyValue is string))
            {
                error = "font.family 必须是字符串";
                return false;
            }

            var family = (string)familyValue;
            if (!StoryFonts.IsKnown(family))
            {
                error = "font.family 非法";
                return false;
            }

            double size;
            double line;
            if (!ReadNumber(obj, "size", out size, out error)
                || !ReadNumber(obj, "line", out line, out error))
            {
                error = "font：" + error;
                return false;
            }

            if (float.IsNaN((float)size) || float.IsInfinity((float)size)
                || float.IsNaN((float)line) || float.IsInfinity((float)line))
            {
                error = "font 数值非法";
                return false;
            }

            font = new StoryFontSettings
            {
                family = StoryFonts.Normalize(family),
                size = Mathf.Clamp((float)size, 11f, 24f),
                line = Mathf.Clamp((float)line, 1.2f, 2.6f)
            };
            return true;
        }

        private static bool ReadString(Dictionary<string, object> obj, string key, bool required, int maxLength,
            out string value, out string error)
        {
            value = string.Empty;
            error = string.Empty;
            object raw;
            if (!obj.TryGetValue(key, out raw))
            {
                if (required)
                {
                    error = "缺少 " + key;
                    return false;
                }

                return true;
            }

            if (!(raw is string))
            {
                error = key + " 必须是字符串";
                return false;
            }

            value = (string)raw;
            if (maxLength > 0 && value.Length > maxLength)
            {
                error = key + " 过长";
                return false;
            }

            return true;
        }

        private static bool ReadRequiredString(Dictionary<string, object> obj, string key, out string value,
            out string error)
        {
            value = string.Empty;
            error = string.Empty;
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is string))
            {
                error = "缺少或非法的 " + key;
                return false;
            }

            value = (string)raw;
            return true;
        }

        private static bool ReadNumber(Dictionary<string, object> obj, string key, out double value,
            out string error)
        {
            value = 0d;
            error = string.Empty;
            object raw;
            if (!obj.TryGetValue(key, out raw) || !(raw is double))
            {
                error = key + " 必须是数字";
                return false;
            }

            value = (double)raw;
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                error = key + " 非法";
                return false;
            }

            return true;
        }

        private static bool ContainsModel(string[] ids, string id)
        {
            for (var i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i] ?? string.Empty, id ?? string.Empty, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static MultiTheaterImportAudit Fail(MultiTheaterImportAudit audit,
            MultiTheaterImportStatus status, string error)
        {
            audit.Status = status;
            audit.Error = error ?? string.Empty;
            return audit;
        }
    }
}
