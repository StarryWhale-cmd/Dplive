using System;
using UnityEngine;

namespace DeskPet
{
    /// <summary>聊天背景选图：Android 复用 SAF ImagePicker 插件（回调方法名沿用 OnAvatarPicked/OnAvatarError）。</summary>
    public static class ChatBackgroundPicker
    {
        public static void Pick(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
#if UNITY_EDITOR
            var hook = TestPickHandler;
            if (hook != null)
            {
                hook(onPicked, onCancelled, onError);
                return;
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var bridge = ChatBackgroundPickerBridge.Ensure();
                bridge.SetHandlers(onPicked, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.ImagePicker"))
                {
                    picker.CallStatic("Open", bridge.gameObject.name);
                }
            }
            catch (Exception e)
            {
                onError?.Invoke("PLUGIN:" + e.Message);
            }
#else
            onError?.Invoke("UNSUPPORTED");
#endif
        }

#if UNITY_EDITOR
        public static Action<Action<string>, Action, Action<string>> TestPickHandler;

        public static void ResetTestHooks()
        {
            TestPickHandler = null;
        }
#endif
    }

    public sealed class ChatBackgroundPickerBridge : MonoBehaviour
    {
        private static ChatBackgroundPickerBridge _instance;
        private Action<string> _onPicked;
        private Action _onCancelled;
        private Action<string> _onError;

        public static ChatBackgroundPickerBridge Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = UnityEngine.Object.FindObjectOfType<ChatBackgroundPickerBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetChatBackgroundPickerBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<ChatBackgroundPickerBridge>();
            return _instance;
        }

        public void SetHandlers(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
            _onPicked = onPicked;
            _onCancelled = onCancelled;
            _onError = onError;
        }

        public void OnAvatarPicked(string path)
        {
            var callback = _onPicked;
            Clear();
            callback?.Invoke(path ?? string.Empty);
        }

        public void OnAvatarError(string code)
        {
            var error = _onError;
            var cancelled = _onCancelled;
            Clear();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }

            error?.Invoke(code ?? string.Empty);
        }

        private void Clear()
        {
            _onPicked = null;
            _onCancelled = null;
            _onError = null;
        }
    }
}
