using UnityEngine;

namespace DeskPet
{
    /// <summary>羁绊等级/升级表情，对照 app.js:1935-2042 的 BOND_LEVELS / gainBond。</summary>
    public static class PetBond
    {
        public const string NoExpression = "不做表情";

        private static readonly int[] Thresholds = { 0, 20, 60, 140, 300 };
        private static readonly string[] Names = { "初识", "磨合", "同频", "默契", "羁绊" };

        public static int LevelIndex
        {
            get
            {
                var points = SettingsStore.Current != null ? SettingsStore.Current.bondPts : 0;
                var level = 0;
                for (var i = 0; i < Thresholds.Length; i++)
                {
                    if (points >= Thresholds[i])
                    {
                        level = i;
                    }
                }

                return level;
            }
        }

        public static string Summary
        {
            get
            {
                var points = SettingsStore.Current != null ? SettingsStore.Current.bondPts : 0;
                var level = LevelIndex;
                var next = level < Thresholds.Length - 1 ? Thresholds[level + 1] : Thresholds[level];
                return Names[level] + " · " + points + "/" + next;
            }
        }

        public static float Progress01
        {
            get
            {
                var points = SettingsStore.Current != null ? SettingsStore.Current.bondPts : 0;
                var level = LevelIndex;
                if (level >= Thresholds.Length - 1)
                {
                    return 1f;
                }

                var from = Thresholds[level];
                var to = Thresholds[level + 1];
                return Mathf.Clamp01((points - from) / (float)(to - from));
            }
        }

        /// <summary>加羁绊；升级时按设置播放表情。</summary>
        public static void Add(int delta, PetExpressions expressions)
        {
            if (delta <= 0 || SettingsStore.Current == null)
            {
                return;
            }

            var before = LevelIndex;
            SettingsStore.AddBond(delta);
            var after = LevelIndex;
            if (after <= before)
            {
                return;
            }

            var settings = SettingsStore.Current;
            settings.bondLevelSeen = Mathf.Max(settings.bondLevelSeen, after);
            SettingsStore.Save();

            var expression = settings.bondExpr;
            if (expressions != null && !string.IsNullOrEmpty(expression) && expression != NoExpression)
            {
                expressions.PlayFor(expression, 3f);
            }

            if (expressions != null)
            {
                expressions.LogDiagnostics("bond.level=" + after);
            }

            Debug.Log("CI_BOND level=" + after + " " + Summary + " expr=" + expression);
        }
    }
}
