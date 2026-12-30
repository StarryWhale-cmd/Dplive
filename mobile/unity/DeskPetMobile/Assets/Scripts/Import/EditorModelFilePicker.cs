#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>Editor 调试用：直接打开文件面板选 zip（不需要 Android 插件）。</summary>
    public sealed class EditorModelFilePicker : IModelFilePicker
    {
        public void PickZip(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            var path = EditorUtility.OpenFilePanel("选择模型压缩包（zip/rar/7z）", string.Empty, "zip,rar,7z");
            if (string.IsNullOrEmpty(path))
            {
                onError?.Invoke(ModelPickerError.Cancelled, "用户取消");
                return;
            }

            onProgress?.Invoke(1f);
            onPicked?.Invoke(path);
        }

        public void PickFolder(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            var path = EditorUtility.OpenFolderPanel("选择已解压的模型文件夹", string.Empty, string.Empty);
            if (string.IsNullOrEmpty(path))
            {
                onError?.Invoke(ModelPickerError.Cancelled, "用户取消");
                return;
            }

            onProgress?.Invoke(1f);
            onPicked?.Invoke(path);
        }

        public void Cancel()
        {
            // Editor 文件面板是阻塞调用，无法中途取消
        }
    }
}
#endif
