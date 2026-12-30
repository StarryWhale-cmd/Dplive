using UnityEngine;

namespace DeskPet
{
    public static class UiClipboard
    {
        public static void Copy(string text)
        {
            text = text ?? string.Empty;
            if (text.Length == 0) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var clipboard = activity.Call<AndroidJavaObject>("getSystemService", "clipboard"))
                using (var clipClass = new AndroidJavaClass("android.content.ClipData"))
                using (var clip = clipClass.CallStatic<AndroidJavaObject>("newPlainText", "deskpet", text))
                {
                    if (clipboard != null && clip != null)
                    {
                        clipboard.Call("setPrimaryClip", clip);
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[UiClipboard] Android copy failed: " + e.Message);
            }
#endif
            try
            {
                GUIUtility.systemCopyBuffer = text;
            }
            catch (System.Exception)
            {
                // 系统剪贴板不可用时仅保留应用内操作结果
            }
        }

        public static string Paste()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var clipboard = activity.Call<AndroidJavaObject>("getSystemService", "clipboard"))
                using (var clip = clipboard != null
                    ? clipboard.Call<AndroidJavaObject>("getPrimaryClip") : null)
                {
                    if (clip != null && clip.Call<int>("getItemCount") > 0)
                    {
                        using (var item = clip.Call<AndroidJavaObject>("getItemAt", 0))
                        using (var text = item != null ? item.Call<AndroidJavaObject>("getText") : null)
                        {
                            if (text != null)
                            {
                                var value = text.Call<string>("toString");
                                if (!string.IsNullOrEmpty(value)) return value;
                            }
                        }
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[UiClipboard] Android paste failed: " + e.Message);
            }
#endif
            try
            {
                return GUIUtility.systemCopyBuffer ?? string.Empty;
            }
            catch (System.Exception)
            {
                return string.Empty;
            }
        }
    }
}
