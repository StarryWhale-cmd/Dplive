namespace DeskPet
{
    /// <summary>M6 自定义预设的用户可见文案集中处。</summary>
    public static class PresetTexts
    {
        public const string GroupName = "预设";
        public const string GroupGlyph = "预";

        public const string ActiveApplyingFormat = "正在应用：{0} · 剩余 {1} 秒";
        public const string ActiveEndingFormat = "正在结束：{0}";
        public const string ActiveEnd = "结束";
        public const string FromCurrentSave = "从当前状态保存";
        public const string NewPreset = "新建预设";
        public const string CurrentModelFormat = "当前皮套：{0} · 预设 {1} 个";
        public const string NoModelName = "无模型";
        public const string BuiltInName = "内置模型";

        public const string EmptyTitle = "还没有预设";
        public const string EmptyHint = "点「从当前状态保存」把当前表情、动作和关键参数存下来";
        public const string UnavailableAll = "不可用：当前皮套缺少预设的全部内容";
        public const string MissingPrefix = "缺失：";
        public const string MissingExprFormat = "表情「{0}」";
        public const string MissingMotionFormat = "动作「{0}」";
        public const string MissingParamFormat = "参数「{0}」";
        public const string MissingJoin = " · ";

        public const string RowApply = "应用";
        public const string RowEdit = "编辑";
        public const string RowDelete = "删除";
        public const string RowActive = "应用中";
        public const string IdleToggleOff = "加入待机";
        public const string IdleToggleOn = "已加入待机";
        public const string IdleToggleHint = "开启后，自动模式下待机会随机应用该预设，结束后恢复正常待机。";
        public const string SummaryExprFormat = "表情 {0}";
        public const string SummaryParamsFormat = "参数 {0}";
        public const string SummaryMotionFormat = "动作 {0}";
        public const string SummaryNoMotion = "无动作";
        public const string SummaryDurationFormat = "{0} 秒";
        public const string SummaryManual = "手动结束";
        public const string SummaryJoin = " · ";

        public const string DeleteConfirmTitleFormat = "删除预设「{0}」？";
        public const string DeleteConfirmBody = "删除正在应用的预设会先恢复应用前的状态。";
        public const string Cancel = "取消";
        public const string ConfirmDelete = "删除";

        public const string WizardTitleNew = "新建预设";
        public const string WizardTitleEdit = "编辑预设";
        public const string WizardStepFormat = "步骤 {0}/{1}";
        public const string StepExpr = "选择表情";
        public const string StepParams = "调整关键参数";
        public const string StepMotion = "可选动作";
        public const string StepTiming = "时长与淡出";
        public const string StepName = "命名与预览";
        public const string StepExprHint = "可多选当前皮套已有的表情；也可以跳过。";
        public const string StepExprEmpty = "当前皮套无表情，可跳过此步";
        public const string StepParamsHint = "只保存你调整过的参数，未调整的参数不会写入预设";
        public const string ParamCommonSection = "常用 11 项";
        public const string ParamMoreSection = "更多参数";
        public const string ParamAdvancedSection = "高级参数（可能无明显视觉变化）";
        public const string ParamAdvancedWarning = "以下参数在当前皮套可能没有明显视觉变化，调整前建议先点「预览」确认";
        public const string ParamAdvancedRowWarning = "可能无明显视觉变化";
        public const string ParamAdvancedExpand = "展开";
        public const string ParamAdvancedCollapse = "收起";
        public const string ParamSupportFormat = "当前皮套支持 {0}/{1} 个标准参数";
        public const string ParamNone = "当前皮套没有可调的标准参数";
        public const string StepParamDisabled = "当前模型无此参数";
        public const string StepParamPartialFormat = "当前模型缺 {0}，仅调整存在的参数";
        public const string StepParamUntouched = "未记录";
        public const string StepParamTouched = "已记录";
        public const string StepParamClear = "清除";
        public const string StepMotionHint = "可选一个动作；不选则保持当前动作状态。";
        public const string StepMotionEmpty = "当前皮套无动作，可跳过此步";
        public const string StepMotionNone = "不选动作";
        public const string StepTimingDuration = "自动恢复时长";
        public const string StepTimingFade = "淡入淡出";
        public const string StepTimingHint = "到时会恢复应用前的表情、动作和参数；睡觉时睡姿优先，醒后如果还在时长内会继续。";
        public const string Duration5 = "5 秒";
        public const string Duration10 = "10 秒";
        public const string Duration20 = "20 秒";
        public const string Duration30 = "30 秒";
        public const string DurationManual = "手动结束";
        public const string Fade0 = "0 秒";
        public const string Fade025 = "0.25 秒";
        public const string Fade05 = "0.5 秒";
        public const string Fade1 = "1 秒";
        public const string StepNameLabel = "预设名称";
        public const string NamePlaceholder = "输入 1~20 个字符";
        public const string NameErrorEmpty = "请输入预设名称";
        public const string NameErrorTooLong = "名称不能超过 20 个字符";
        public const string NameErrorDuplicate = "已有同名预设";
        public const string ContentError = "至少选择一项表情、动作或调整一个参数";
        public const string SummaryTitle = "将保存的内容";
        public const string SummaryExprLine = "表情：";
        public const string SummaryMotionLine = "动作：";
        public const string SummaryParamsLine = "参数：";
        public const string SummaryDurationLine = "时长：";
        public const string SummaryFadeLine = "淡出：";
        public const string SummaryExprEmpty = "表情：无";
        public const string SummaryMotionEmpty = "动作：不选";
        public const string SummaryParamsEmpty = "参数：未调整";
        public const string SummaryDurationValueFormat = "{0} 秒";
        public const string SummaryFadeValueFormat = "{0} 秒";
        public const string SummaryValueJoin = "、";
        public const string MissingNoticeFormat = "原预设中以下内容当前皮套不可用，保存将移除：{0}";
        public const string Preview = "预览";
        public const string PreviewInvalid = "至少选择一项表情、动作或调整一个参数后再预览";
        public const string PreviewApplyFailed = "预览失败：当前皮套没有可应用的内容";
        public const string PreviewingFormat = "预览中：{0} · 剩余 {1} 秒";
        public const string PreviewingManual = "预览中：{0}";
        public const string PreviewEnd = "结束预览";
        public const string PreviewEnding = "正在结束预览…";

        public const string Prev = "上一步";
        public const string Next = "下一步";
        public const string SaveOnly = "仅保存";
        public const string SaveAndApply = "保存并应用";
        public const string DiscardTitle = "放弃此次编辑？";
        public const string DiscardBody = "当前修改还没有保存。";
        public const string DiscardConfirm = "放弃";
        public const string DiscardCancel = "继续编辑";

        public static string Format(string template, params object[] args)
        {
            return string.Format(template, args);
        }
    }
}
