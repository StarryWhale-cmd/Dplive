using System;
using UnityEngine;

namespace DeskPet.Import
{
    public enum ModelPickerError
    {
        None = 0,
        Cancelled,
        UnsupportedPlatform,
        PluginMissing,
        ActivityMissing,
        CopyFailed,
        NotZip,
        TooLarge,
        TooManyFiles,
        UnsafePath,
        Unknown
    }

    /// <summary>选压缩包/文件夹的平台抽象：Android 走 SAF 插件，Editor 走文件/目录面板。</summary>
    public interface IModelFilePicker
    {
        void PickZip(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null);

        void PickFolder(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null);

        void Cancel();
    }

    public static class ModelFilePickerFactory
    {
        public static IModelFilePicker Create()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return new AndroidModelFilePicker();
#elif UNITY_EDITOR
            return new EditorModelFilePicker();
#else
            return new UnsupportedModelFilePicker();
#endif
        }
    }

    /// <summary>没有插件/平台不支持时明确报错，不假装成功。</summary>
    public sealed class UnsupportedModelFilePicker : IModelFilePicker
    {
        public void PickZip(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            onError?.Invoke(ModelPickerError.UnsupportedPlatform, "当前平台不支持选择文件");
        }

        public void PickFolder(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress = null)
        {
            onError?.Invoke(ModelPickerError.UnsupportedPlatform, "当前平台不支持选择文件夹");
        }

        public void Cancel()
        {
        }
    }
}
