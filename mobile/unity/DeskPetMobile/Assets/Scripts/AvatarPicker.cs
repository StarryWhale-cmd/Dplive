using System;
using UnityEngine;

namespace DeskPet
{
    /// <summary>头像图片选择：Android 走 SAF 插件（ImagePicker），其它平台明确报错不假装成功。</summary>
    public static class AvatarPicker
    {
        public static void Pick(string key, Action<string, string> onPicked,
            Action<string> onCancelled, Action<string, string> onError)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            var bridge = AvatarPickerBridge.Ensure();
            bridge.SetHandlers(
                path => onPicked?.Invoke(key, path),
                () => onCancelled?.Invoke(key),
                code => onError?.Invoke(key, code));
            try
            {
                using (var picker = new AndroidJavaClass("com.deskpet.picker.ImagePicker"))
                {
                    picker.CallStatic("Open", bridge.gameObject.name);
                }
            }
            catch (Exception e)
            {
                bridge.Clear();
                onError?.Invoke(key, "PLUGIN:" + e.Message);
            }
#else
            onError?.Invoke(key, "UNSUPPORTED");
#endif
        }
    }

    public sealed class AvatarPickerBridge : MonoBehaviour
    {
        private static AvatarPickerBridge _instance;
        private Action<string> _onPicked;
        private Action _onCancelled;
        private Action<string> _onError;

        public static AvatarPickerBridge Ensure()
        {
            if (_instance != null) return _instance;
            var existing = UnityEngine.Object.FindObjectOfType<AvatarPickerBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }
            var go = new GameObject("DeskPetAvatarPickerBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<AvatarPickerBridge>();
            return _instance;
        }

        public void SetHandlers(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
            _onPicked = onPicked;
            _onCancelled = onCancelled;
            _onError = onError;
        }

        public void Clear()
        {
            _onPicked = null;
            _onCancelled = null;
            _onError = null;
        }

        public void OnAvatarPicked(string path)
        {
            var callback = _onPicked;
            Clear();
            callback?.Invoke(path ?? string.Empty);
        }

        public void OnAvatarError(string code)
        {
            var pickedError = _onError;
            var cancelled = _onCancelled;
            Clear();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }
            pickedError?.Invoke(code ?? string.Empty);
        }
    }
}
