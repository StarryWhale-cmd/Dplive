using System;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>剧情自定义背景选图：Android 复用 SAF ImagePicker 插件（回调方法名沿用 OnAvatarPicked/OnAvatarError）。</summary>
    public static class StoryBackgroundPicker
    {
        public static void PickImage(Action<string> onPicked, Action onCancelled, Action<string> onError)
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
                var bridge = StoryBackgroundPickerBridge.Ensure();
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

    public sealed class StoryBackgroundPickerBridge : MonoBehaviour
    {
        private static StoryBackgroundPickerBridge _instance;
        private Action<string> _onPicked;
        private Action _onCancelled;
        private Action<string> _onError;

        public static StoryBackgroundPickerBridge Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = UnityEngine.Object.FindObjectOfType<StoryBackgroundPickerBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetStoryBackgroundPickerBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<StoryBackgroundPickerBridge>();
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
