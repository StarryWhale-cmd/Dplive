#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>
    /// Android SAF 选压缩包/文件夹：调用 Java 插件 com.deskpet.picker.ZipPicker。
    /// 插件把 content:// 或目录树拷到 cache/import-<唯一前缀>/<安全原名>（保留 SAF 原名），再回传本地路径。
    /// </summary>
    public sealed class AndroidModelFilePicker : IModelFilePicker
    {
        private const string PickerClass = "com.deskpet.picker.ZipPicker";

        public void PickZip(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            if (onPicked == null && onError == null)
            {
                return;
            }

            var bridge = ModelImportBridge.Ensure();
            bridge.SetHandlers(onPicked, onError, onProgress);

            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity == null)
                    {
                        onError?.Invoke(ModelPickerError.ActivityMissing, "currentActivity 为空");
                        return;
                    }

                    using (var picker = new AndroidJavaClass(PickerClass))
                    {
                        picker.CallStatic("Open", bridge.gameObject.name);
                    }
                }
            }
            catch (Exception e)
            {
                onError?.Invoke(ModelPickerError.PluginMissing, e.Message);
            }
        }

        public void PickFolder(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            if (onPicked == null && onError == null)
            {
                return;
            }

            var bridge = ModelImportBridge.Ensure();
            bridge.SetHandlers(onPicked, onError, onProgress);

            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity == null)
                    {
                        onError?.Invoke(ModelPickerError.ActivityMissing, "currentActivity 为空");
                        return;
                    }

                    using (var picker = new AndroidJavaClass(PickerClass))
                    {
                        picker.CallStatic("OpenFolder", bridge.gameObject.name);
                    }
                }
            }
            catch (Exception e)
            {
                onError?.Invoke(ModelPickerError.PluginMissing, e.Message);
            }
        }

        public void Cancel()
        {
            var bridge = UnityEngine.Object.FindObjectOfType<ModelImportBridge>();
            if (bridge == null)
            {
                return;
            }

            try
            {
                using (var picker = new AndroidJavaClass(PickerClass))
                {
                    picker.CallStatic("Cancel", bridge.gameObject.name);
                }
            }
            catch (Exception)
            {
                // 取消失败不阻断调用方；用户返回文件选择器即可
            }
        }
    }
}
#endif
