namespace DeskPet
{
    /// <summary>桌面 SMILE_PRESETS（reference/desktop-renderer/app.js:716-721）。</summary>
    public static class SmilePresets
    {
        public static readonly string[] Names = { "微笑", "大笑", "甜笑", "尬笑" };

        public static bool TryGet(string name, out float mouth, out float eyes, out float brow)
        {
            switch (name)
            {
                case "微笑": mouth = 0.45f; eyes = 0.30f; brow = 0.08f; return true;
                case "大笑": mouth = 1.00f; eyes = 0.85f; brow = 0.45f; return true;
                case "甜笑": mouth = 0.70f; eyes = 0.60f; brow = 0.25f; return true;
                case "尬笑": mouth = 0.20f; eyes = 0.00f; brow = -0.45f; return true;
                default: mouth = 0f; eyes = 0f; brow = 0f; return false;
            }
        }

        public static int IndexOf(string name)
        {
            for (var i = 0; i < Names.Length; i++)
            {
                if (Names[i] == name)
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
