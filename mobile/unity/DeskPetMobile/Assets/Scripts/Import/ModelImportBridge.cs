using System;
using System.Globalization;
using UnityEngine;

namespace DeskPet.Import
{
    /// <summary>
    /// Java 插件 UnitySendMessage 的接收端（Scene 里常驻一个同名 GameObject）。
    /// 方法名固定：OnZipPicked / OnZipError / OnZipProgress。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ModelImportBridge : MonoBehaviour
    {
        private static ModelImportBridge _instance;

        private Action<string> _onPicked;
        private Action<ModelPickerError, string> _onError;
        private Action<float> _onProgress;

        public static ModelImportBridge Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = UnityEngine.Object.FindObjectOfType<ModelImportBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetImportBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<ModelImportBridge>();
            return _instance;
        }

        public void SetHandlers(Action<string> onPicked, Action<ModelPickerError, string> onError,
            Action<float> onProgress)
        {
            _onPicked = onPicked;
            _onError = onError;
            _onProgress = onProgress;
        }

        public void OnZipPicked(string path)
        {
            var callback = _onPicked;
            Clear();
            callback?.Invoke(path);
        }

        public void OnZipError(string code)
        {
            var callback = _onError;
            Clear();

            var mapped = MapError(code);
            callback?.Invoke(mapped, code ?? string.Empty);
        }

        public void OnZipProgress(string percent)
        {
            if (_onProgress == null)
            {
                return;
            }

            if (float.TryParse(percent, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
            {
                _onProgress(Mathf.Clamp01(value / 100f));
            }
        }

        private void Clear()
        {
            _onPicked = null;
            _onError = null;
            _onProgress = null;
        }

        private static ModelPickerError MapError(string code)
        {
            switch (code)
            {
                case "CANCELLED":
                    return ModelPickerError.Cancelled;
                case "NO_ACTIVITY":
                    return ModelPickerError.ActivityMissing;
                case "COPY_FAILED":
                case "OPEN_STREAM_FAILED":
                    return ModelPickerError.CopyFailed;
                case "NOT_ZIP":
                    return ModelPickerError.NotZip;
                case "TOO_LARGE":
                    return ModelPickerError.TooLarge;
                case "TOO_MANY":
                    return ModelPickerError.TooManyFiles;
                case "UNSAFE_PATH":
                    return ModelPickerError.UnsafePath;
                case "PICK_FAILED":
                    return ModelPickerError.Unknown;
                default:
                    return ModelPickerError.Unknown;
            }
        }
    }
}
