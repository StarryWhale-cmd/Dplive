using System;
using System.Collections.Generic;
using UnityEngine;

namespace DeskPet
{
    /// <summary>多人剧场用户可见文案集中处（中文集中管理）。</summary>
    public static class MultiTexts
    {
        public const string EntryButton = "多人剧场";
        public const string NoSecondTitle = "没有可用的第二模型";
        public const string NoSecondMessage = "多人剧场需要第二模型：请先在「皮套（模型）」导入至少两个外部模型（当前主模型占一个），再点「多人剧场」。";
        public const string ImportAction = "去导入皮套";
        public const string CloseAction = "知道了";
        public const string TheaterTitle = "剧场";
        public const string SettingsTitle = "剧场设置";
        public const string BackGlyph = "✕";
        public const string SettingsGlyph = "⋯";
        public const string ExitButton = "退出";
        public const string Send = "发送";
        public const string Cancel = "取消";
        public const string InputPlaceholder = "和大家说点什么…";
        public const string EmptyHint = "剧场里还没有对话，先说点什么吧";
        public const string EmptyReply = "……";
        public const string ErrorFormat = "（出错了：{0}）";
        public const string UnknownError = "未知";
        public const string LoadOlder = "加载更早的消息";
        public const string ConfirmCancel = "取消";
        public const string ConfirmOk = "确认";
        public const string ClearConfirmTitle = "清空当前剧场";
        public const string ClearConfirmBody = "确定清空当前剧场的全部记录（含更早归档）吗？人设、API、布局和设置不会受影响。";
        public const string SavedToast = "已保存";
        public const string KeyClearedToast = "密钥已清除";
        public const string KeyClearFailedToast = "密钥清除失败，请重试";
        public const string KeyFollowsGlobal = "当前跟随全局 API；全局密钥请在单人聊天设置中清除";
        public const string ExprToggleLabel = "让模型用〔动作〕按剧情控制表情";
        public const string GazeToggleLabel = "对话时自动对视";
        public const string GazeToggleHint = "提到对方或自动接话时双方对视；关闭后对话不对视，表情/动作/场景背景不受影响";
        public const string SceneBgLabel = "场景背景";
        public const string SceneBgImageLibrary = "图片库…";
        public const string SceneBgAiToggle = "让 AI 按剧情切换场景图";
        public const string SaveSettings = "保存设置";
        public const string HistorySection = "剧场记录";
        public const string NewTheater = "新建剧场";
        public const string ClearHistory = "清空当前";
        public const string ExportRecord = "导出剧场";
        public const string ImportRecord = "导入剧场";
        public const string PairMismatchTitle = "角色对不匹配";
        public const string RenameTheater = "重命名";
        public const string RenameTheaterTitle = "重命名剧场";
        public const string RenameTheaterPlaceholder = "输入剧场名称";
        public const string RenameTheaterHintFormat = "最多 {0} 字（{1}/{0}）";
        public const string RenameTheaterEmpty = "标题不能为空";
        public const string RenameTheaterTooLongFormat = "标题过长（最多 {0} 字）";
        public const string RenameTheaterConfirm = "确认";
        public const string RenameTheaterCancel = "取消";
        public const string RenameTheaterDoneToast = "已重命名剧场";
        public const string RenameTheaterCancelledToast = "已取消重命名";
        public const string RenameTheaterSaveFailed = "保存失败，请重试";
        public const string RenameTheaterLoading = "正在加载剧场/模型，暂不能重命名";
        public const string DeleteTheater = "删除";
        public const string SwitchTheater = "切换";
        public const string CurrentTheaterTag = "当前";
        public const string DeleteTheaterConfirmTitle = "删除剧场";
        public const string DeleteTheaterConfirmBodyFormat = "确定删除剧场「{0}」吗？该剧场的场景、记录和自定义背景会一起删除，其它剧场、API 配置和密钥不受影响。";
        public const string DeleteTheaterConfirmOk = "删除";
        public const string TheaterCreatedToast = "已新建剧场";
        public const string TheaterSwitchedToast = "已切换剧场";
        public const string TheaterDeletedToast = "已删除剧场";
        public const string TheaterSwitching = "正在切换剧场…";
        public const string TheaterLoading = "正在加载剧场/模型…";
        public const string TheaterLoadFailedTitle = "加载剧场失败";
        public const string TheaterSwitchFailedTitle = "切换剧场失败";
        public const string TheaterCreateFailedTitle = "新建剧场失败";
        public const string TheaterDeleteFailedTitle = "删除剧场失败";
        public const string TheaterLimitErrorFormat = "剧场数量已达上限（{0}），请先删除不用的剧场";
        public const string TheaterModelsInvalid = "角色 A 与角色 B 不能是同一个模型";
        public const string TheaterModelUnavailable = "模型不存在或不可用";
        public const string TheaterBackgroundFailed = "背景图片保存失败";
        public const string TheaterBackgroundCorrupt = "背景图损坏或缺失，已回退预设背景";
        public const string TheaterBackgroundLabelCustom = "自定义";
        public const string ImportConfirmTitle = "替换当前剧场";
        public const string ImportConfirmBody = "确定用导入的剧场场景、背景图和记录替换当前剧场吗？当前会话 id 保留；当前 API 配置与密钥不会被覆盖。";
        public const string ImportConfirmOk = "替换";
        public const string ImportDoneToast = "已导入并替换剧场";
        public const string ImportCancelledToast = "已取消导入";
        public const string ImportErrorTitle = "导入剧场失败";
        public const string ExportErrorTitle = "导出剧场失败";
        public const string ExportDoneToast = "已导出剧场";
        public const string ExportCancelledToast = "已取消导出";
        public const string TheaterTitleFormat = "剧场 · {0} · {1} × {2}";
        public const string CurrentTheaterInfoFormat = "当前：{0} · {1} × {2} · 独立场景与记录";
        public const string SwitchBLoading = "正在切换第二模型…";
        public const string SwitchBFailed = "第二模型切换失败，已回退单模型";
        public const string LoadBFailed = "第二模型加载失败，请返回主界面重试";
        public const string LoadingSecond = "正在加载第二模型…";
        public const string RoleAName = "角色 A";
        public const string RoleBName = "角色 B";
        public const string ModeRandom = "随机";
        public const string ModeRound = "轮流";
        public const string ModeDirector = "导演";
        public const string ModeDirectorHint = "导演：调用角色 A 的 API 让大模型决定本轮谁回复（失败回退随机）";
        public const string ModeLabel = "回复方式";
        public const string PositionLabel = "位置";
        public const string SecondModelLabel = "第二模型";
        public const string ModelALabel = "A 模型";
        public const string ModelBLabel = "B 模型";
        public const string ModelPickerATitle = "选择角色 A 模型";
        public const string ModelPickerBTitle = "选择角色 B 模型";
        public const string ModelPickerBuiltIn = "内置模型";
        public const string SwitchBButton = "切换";
        public const string ScaleLabel = "缩放";
        public const string OffsetLabel = "上下";
        public const string BackgroundLabel = "背景";
        public const string FontLabel = "字体";
        public const string FontSizeLabel = "字号";
        public const string LineLabel = "行距";
        public const string WorldLabel = "世界设定";
        public const string WorldPlaceholder = "世界观/故事背景，会拼进 A、B 两人的提示词";
        public const string RoleASection = "角色 A（主模型）";
        public const string RoleBSection = "角色 B（第二模型）";
        public const string ApiSection = "独立 API（可选；留空跟随全局，仅剧场生效）";
        public const string PersonaSection = "人设";
        public const string ApiBaseLabel = "地址";
        public const string ApiBasePlaceholder = "留空跟随全局；如 https://api.deepseek.com";
        public const string ApiModelLabel = "模型";
        public const string ApiModelPlaceholder = "留空跟随全局；如 deepseek-chat";
        public const string ApiKeyLabel = "密钥";
        public const string ApiKeyPlaceholder = "留空跟随全局；本地模型可留空";
        public const string ApiKeyClear = "✕";
        public const string ApiFetchModels = "获取模型";
        public const string PersonaNameLabel = "名字";
        public const string PersonaNamePlaceholder = "剧场里的显示名（不可为空、不可重名）";
        public const string PersonaDescLabel = "身份性格";
        public const string PersonaDescPlaceholder = "她是谁、什么性格";
        public const string PersonaStyleLabel = "说话风格";
        public const string PersonaStylePlaceholder = "说话的口吻与习惯";
        public const string PersonaGreetingLabel = "开场白";
        public const string PersonaGreetingPlaceholder = "首次进入剧场时的第一句（可选）";
        public const string PersonaFreePromptLabel = "自由提示";
        public const string PersonaFreePromptPlaceholder = "开启后整段替换自动人设提示词（世界设定也不拼）";
        public const string PersonaFreePromptToggle = "自由编辑 system prompt";
        public const string LoadingBackIgnored = "正在加载剧场/模型，请稍候";
        public const string AvatarSection = "头像";
        public const string AvatarA = "A 头像";
        public const string AvatarB = "B 头像";
        public const string AvatarUser = "我的头像";
        public const string AvatarChoose = "选图";
        public const string AvatarClear = "默认";
        public const string AvatarDefault = "默认头像";
        public const string AvatarCustom = "已自定义";
        public const string AvatarBroken = "图片损坏/缺失";
        public const string QualityLabel = "画质";
        public const string QualityLow = "低";
        public const string QualityMid = "中";
        public const string QualityHigh = "高";
        public const string QualityLowDetail = "低（1024）";
        public const string QualityMidDetail = "中（2048）";
        public const string QualityHighDetail = "高（2048封顶）";
        public const string QualityFixedLow = "低（1024，8GB 默认）";
        public const string QualityHighFallback = "高（2048封顶）";
        public const string PhysicsLabel = "B 物理";
        public const string PhysicsOn = "开";
        public const string PhysicsOff = "关";
        public const string On = "开";
        public const string Off = "关";
        public const string SettingsDragHint = "按住标题拖动面板";
        public const string SelectModelButton = "选择模型";
        public const string ModelPickerTitle = "选择第二模型";
        public const string ModelPickerCurrent = "当前";
        public const string ModelPickerEmpty = "没有其它可切换的第二模型";
        public const string RoleLabel = "角色";
        public const string RoleAButton = "选 A";
        public const string RoleBButton = "选 B";
        public const string ScaleHint = "双指捏合或拖动角色；按选中角色保存";
        public const string OffsetHint = "仅上下移动";
        public const string GlobalApiFormat = "全局默认 API：{0} · {1}（在单人聊天设置里修改）";
        public const string NameEmptyError = "角色名字不能为空";
        public const string NameDuplicateError = "角色 A 与角色 B 的名字不能相同";
        public const string FetchingModels = "获取中…";
        public const string ModelsCountFormat = "可用模型 {0} 个";
        public const string FetchFailedFormat = "获取失败：{0}";
        public const string TypingFormat = "{0} 正在输入…";
        public const string PairFormat = "{0} × {1}";
        public const string SpeakerUser = "我";
        public const string SelectRoleA = "A";
        public const string SelectRoleB = "B";
        public const string PosLeft = "左";
        public const string PosCenter = "中";
        public const string PosRight = "右";
    }

    /// <summary>剧场全局设置（mode/world/exprControl/双模型降级开关；multiStory.on 不持久化）。</summary>
    [Serializable]
    public sealed class MultiSettings
    {
        public int version = 1;
        public string mode = "random";
        public bool exprControl = true;
        public string world = string.Empty;
        public string lastBModelId = string.Empty;
        public int multiQuality = 0;
        public bool physicsEnabled = true;
        public bool bgAi = false;
        public bool gazeAi = true;
    }

    /// <summary>每个第二模型（B modelId）独立保存的布局：位置（中心 X/Y 视口比例）/缩放；version 2 起 Y 为绝对中心。</summary>
    [Serializable]
    public sealed class MultiLayout
    {
        public int version = 2;
        public string bModelId = string.Empty;
        public float aFraction = MultiLayoutMath.LeftAnchor;
        public float bFraction = MultiLayoutMath.RightAnchor;
        public float aOffsetY = MultiLayoutMath.DefaultCenterY;
        public float bOffsetY = MultiLayoutMath.DefaultCenterY;
        public float scaleA = 1f;
        public float scaleB = 1f;
    }

    [Serializable]
    public sealed class MultiMessage
    {
        public string who = "user";
        public string content = string.Empty;

        public MultiMessage()
        {
        }

        public MultiMessage(string who, string content)
        {
            this.who = who ?? string.Empty;
            this.content = content ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class MultiHistoryFile
    {
        public string pairKey = string.Empty;
        public List<MultiMessage> messages = new List<MultiMessage>();
    }

    [Serializable]
    public sealed class MultiRecordExportFile
    {
        public int version = 1;
        public string modelAId = string.Empty;
        public string modelBId = string.Empty;
        public string modelAName = string.Empty;
        public string modelBName = string.Empty;
        public string exportedAt = string.Empty;
        public List<MultiMessage> messages = new List<MultiMessage>();
    }

    public enum MultiImportStatus
    {
        Ok = 0,
        Invalid = 1,
        TooLarge = 2,
        ModelMismatch = 3
    }

    public sealed class MultiImportAudit
    {
        public MultiImportStatus Status;
        public string Error = string.Empty;
        public string ModelAId = string.Empty;
        public string ModelBId = string.Empty;
        public readonly List<MultiMessage> Messages = new List<MultiMessage>();
    }

    /// <summary>运行时剧场会话标志（不持久化；启动恒为 false）。</summary>
    public static class MultiTheaterSession
    {
        public static bool Active;
        public static bool PendingEntry;
        public static string PendingBModelId = string.Empty;
        public static string PendingAModelId = string.Empty;
        public static string PendingBGuardReason = string.Empty;

        public static void BeginPending(string aModelId, string bModelId, string bGuardReason = "")
        {
            PendingEntry = true;
            PendingAModelId = aModelId ?? string.Empty;
            PendingBModelId = bModelId ?? string.Empty;
            PendingBGuardReason = bGuardReason ?? string.Empty;
        }

        public static void Entered()
        {
            PendingEntry = false;
            Active = true;
        }

        public static void Leave()
        {
            PendingEntry = false;
            Active = false;
            PendingBModelId = string.Empty;
            PendingAModelId = string.Empty;
            PendingBGuardReason = string.Empty;
        }

        public static void ResetRuntimeForTest()
        {
            Leave();
        }
    }

    /// <summary>多人剧场双模型贴图预算策略：低 1024 / 中 2048 / 高在剧场内封顶 2048；8GB 机强制低档。
    /// 单模型/普通模式高画质仍走 RuntimeModelLoader.BudgetFor（≥10GB 给 4096），不受 MultiBudget 影响。</summary>
    public static class MultiBudget
    {
        public const int LowBudget = 1024;
        public const int MidBudget = 2048;
        public const int DualModelHighCap = 2048;
        public const int SingleModelHighBudget = 4096;

        public static bool Active;
        public static int Budget = LowBudget;

        public static bool IsLowMemoryDevice(int systemMemoryMb)
        {
            return systemMemoryMb > 0 && systemMemoryMb < 8192;
        }

        public static int ResolveBudget(int requestedQuality, int systemMemoryMb)
        {
            if (IsLowMemoryDevice(systemMemoryMb)) return LowBudget;
            var quality = Mathf.Clamp(requestedQuality, 0, 2);
            if (quality <= 0) return LowBudget;
            return MidBudget;
        }

        public static int ResolveBudget(int requestedQuality)
        {
            return ResolveBudget(requestedQuality, SystemInfo.systemMemorySize);
        }

        public static void Activate(int requestedQuality, int systemMemoryMb)
        {
            Active = true;
            Budget = ResolveBudget(requestedQuality, systemMemoryMb);
            Debug.Log("CI_MULTI_BUDGET active=1 quality=" + Mathf.Clamp(requestedQuality, 0, 2)
                + " budget=" + Budget + " memoryMb=" + systemMemoryMb);
        }

        public static void Deactivate()
        {
            if (!Active) return;
            Active = false;
            Budget = LowBudget;
            Debug.Log("CI_MULTI_BUDGET active=0");
        }

        public static void ResetForTest()
        {
            Active = false;
            Budget = LowBudget;
        }
    }

    /// <summary>进剧场/切 B 的模型防护：第二模型不能与当前主模型相同（A/B 配置与历史按模型 id 共用）。</summary>
    public static class MultiModelGuard
    {
        public const string ReasonSameAsA = "sameAsA";
        public const string ReasonMissing = "missing";
        public const string ReasonEmpty = "empty";
        public const string ReasonNoOther = "noOther";

        public static string ResolveInitialB(string[] allIds, string mainId, string savedId, out string reason)
        {
            reason = string.Empty;
            var ids = allIds ?? new string[0];
            var main = mainId ?? string.Empty;
            var saved = savedId ?? string.Empty;
            if (saved.Length > 0 && !string.Equals(saved, main, StringComparison.Ordinal) && Contains(ids, saved))
            {
                return saved;
            }

            if (saved.Length == 0) reason = ReasonEmpty;
            else if (string.Equals(saved, main, StringComparison.Ordinal)) reason = ReasonSameAsA;
            else reason = ReasonMissing;

            for (var i = 0; i < ids.Length; i++)
            {
                if (!string.IsNullOrEmpty(ids[i]) && !string.Equals(ids[i], main, StringComparison.Ordinal))
                {
                    return ids[i];
                }
            }

            reason = ReasonNoOther;
            return string.Empty;
        }

        public static string ResolveEntryB(string[] candidates, string mainId, string lastB, out string reason)
        {
            reason = string.Empty;
            var list = candidates ?? new string[0];
            if (list.Length == 0) return string.Empty;
            var saved = lastB ?? string.Empty;
            if (saved.Length == 0)
            {
                reason = ReasonEmpty;
                return list[0];
            }

            if (Contains(list, saved))
            {
                return saved;
            }

            reason = string.Equals(saved, mainId ?? string.Empty, StringComparison.Ordinal)
                ? ReasonSameAsA
                : ReasonMissing;
            return list[0];
        }

        public static bool IsSelectableAsB(string id, string mainId)
        {
            return !string.IsNullOrEmpty(id)
                && !string.Equals(id, mainId ?? string.Empty, StringComparison.Ordinal);
        }

        public static string GuardToast(string reason, string bName)
        {
            var name = bName ?? string.Empty;
            if (reason == ReasonSameAsA)
            {
                return "第二模型不能与主模型相同，已自动切换为「" + name + "」";
            }

            if (reason == ReasonMissing)
            {
                return "原第二模型不可用，已自动切换为「" + name + "」";
            }

            return string.Empty;
        }

        private static bool Contains(string[] ids, string id)
        {
            for (var i = 0; i < ids.Length; i++)
            {
                if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
            }

            return false;
        }
    }

    /// <summary>剧场布局纯几何：A/B 按各自水平位置在中点两侧分槽，保证不裁切不重叠。</summary>
    public static class MultiLayoutMath
    {
        public const float MinFraction = 0.05f;
        public const float MaxFraction = 0.95f;
        public const float LeftAnchor = 0.15f;
        public const float CenterAnchor = 0.50f;
        public const float RightAnchor = 0.85f;
        public const float AnchorSwapTolerance = 0.06f;
        public const float DefaultCenterY = 0.6975f;
        public const float MinCenterY = -0.25f;
        public const float MaxCenterY = 1.25f;
        public const float MinScaleA = 0.20f;
        public const float MaxScaleA = 9.00f;
        public const float MinScaleB = 0.20f;
        public const float MaxScaleB = 9.00f;
        public const float BaseStageHeight = 0.80f;
        public const float EdgeMargin = 0.01f;

        public static float ClampFraction(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 0.5f;
            return Mathf.Clamp(value, MinFraction, MaxFraction);
        }

        public static float ClampCenterY(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return DefaultCenterY;
            return Mathf.Clamp(value, MinCenterY, MaxCenterY);
        }

        public static float ClampOffsetY(float value)
        {
            return ClampCenterY(value);
        }

        public static float ClampScaleA(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 1f;
            return Mathf.Clamp(value, MinScaleA, MaxScaleA);
        }

        public static float ClampScaleB(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 1f;
            return Mathf.Clamp(value, MinScaleB, MaxScaleB);
        }

        public static float ClampScale(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return 1f;
            return Mathf.Clamp(value, MinScaleA, MaxScaleA);
        }

        /// <summary>左/中/右站位：左靠近屏幕左边、中居中、右靠近右边。</summary>
        public static float FractionForSlot(int slot)
        {
            return slot <= 0 ? LeftAnchor : (slot >= 2 ? RightAnchor : CenterAnchor);
        }

        /// <summary>按水平区域判定站位（左 <0.40，中 0.40~0.60，右 >0.60）。</summary>
        public static int SlotForFraction(float fraction)
        {
            var f = ClampFraction(fraction);
            if (f < 0.4f) return 0;
            if (f > 0.6f) return 2;
            return 1;
        }

        /// <summary>左/中/右站位：目标锚点被另一角色占用（贴近该锚点）时两角色对换；否则选中角色移到该锚点。
        /// 自由拖动到其它位置不影响站位按钮，点左/中/右始终把选中角色移到对应锚点。</summary>
        public static bool ApplySlotMove(MultiLayout layout, int role, int slot, out bool swapped)
        {
            swapped = false;
            if (layout == null) return false;
            role = role == 1 ? 1 : 0;
            slot = Mathf.Clamp(slot, 0, 2);
            var target = FractionForSlot(slot);
            var other = role == 0 ? 1 : 0;
            var selfFrac = ClampFraction(role == 0 ? layout.aFraction : layout.bFraction);
            var otherFrac = ClampFraction(other == 0 ? layout.aFraction : layout.bFraction);
            var selfCenterY = ClampCenterY(role == 0 ? layout.aOffsetY : layout.bOffsetY);
            var otherCenterY = ClampCenterY(other == 0 ? layout.aOffsetY : layout.bOffsetY);
            if (Mathf.Abs(otherFrac - target) <= AnchorSwapTolerance)
            {
                swapped = true;
                if (role == 0)
                {
                    layout.aFraction = target;
                    layout.aOffsetY = otherCenterY;
                    layout.bFraction = selfFrac;
                    layout.bOffsetY = selfCenterY;
                }
                else
                {
                    layout.bFraction = target;
                    layout.bOffsetY = otherCenterY;
                    layout.aFraction = selfFrac;
                    layout.aOffsetY = selfCenterY;
                }

                return true;
            }

            if (role == 0)
            {
                layout.aFraction = target;
            }
            else
            {
                layout.bFraction = target;
            }

            return true;
        }

        /// <summary>
        /// 单个角色在视口中的自由摆放：高度 = 舞台高 × 0.80 × 缩放（0.2x~9.0x）；
        /// 水平中心 fraction、垂直中心 centerY 都是视口比例（不强制整只模型留在屏幕内，放大后可拖看任意部位）。
        /// </summary>
        public static void ComputeRoleRect(float fraction, float centerY, float scale, float modelAspect,
            float viewportAspect, float topBarFraction, float chatTopFraction, out Rect viewportRect)
        {
            var stageBottom = Mathf.Clamp(chatTopFraction, 0.05f, 0.9f);
            var stageTop = Mathf.Clamp(1f - Mathf.Clamp(topBarFraction, 0f, 0.3f), stageBottom + 0.05f, 0.98f);
            var stageH = stageTop - stageBottom;
            var h = stageH * BaseStageHeight * ClampScale(scale);
            var aspect = modelAspect > 0.0001f ? modelAspect : 0.5f;
            var vpAspect = viewportAspect > 0.0001f ? viewportAspect : 2.2f;
            var w = h * aspect / vpAspect;
            var cx = ClampFraction(fraction);
            var cy = ClampCenterY(centerY);
            viewportRect = Rect.MinMaxRect(cx - w * 0.5f, cy - h * 0.5f, cx + w * 0.5f, cy + h * 0.5f);
        }

        public static bool IsOnScreen(Rect rect, float tolerance = 0.002f)
        {
            return rect.xMin >= -tolerance && rect.xMax <= 1f + tolerance
                && rect.yMin >= -tolerance && rect.yMax <= 1f + tolerance;
        }
    }
}
