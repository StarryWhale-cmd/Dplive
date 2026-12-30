using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>剧情场景图多选：Android 使用 StoryImagePicker 原生插件（SAF 多选）。</summary>
    public static class StoryImagePicker
    {
        public static void PickImages(Action<List<string>> onPicked, Action onCancelled, Action<string> onError)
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
                var bridge = StoryImagePickerBridge.Ensure();
                bridge.SetHandlers(onPicked, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.StoryImagePicker"))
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
        public static Action<Action<List<string>>, Action, Action<string>> TestPickHandler;

        public static void ResetTestHooks()
        {
            TestPickHandler = null;
        }
#endif
    }

    public sealed class StoryImagePickerBridge : MonoBehaviour
    {
        private static StoryImagePickerBridge _instance;
        private Action<List<string>> _onPicked;
        private Action _onCancelled;
        private Action<string> _onError;

        public static StoryImagePickerBridge Ensure()
        {
            if (_instance != null) return _instance;
            var existing = UnityEngine.Object.FindObjectOfType<StoryImagePickerBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetStoryImagePickerBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<StoryImagePickerBridge>();
            return _instance;
        }

        public void SetHandlers(Action<List<string>> onPicked, Action onCancelled, Action<string> onError)
        {
            _onPicked = onPicked;
            _onCancelled = onCancelled;
            _onError = onError;
        }

        public void OnImagesPicked(string joinedPaths)
        {
            var picked = _onPicked;
            var paths = new List<string>();
            if (!string.IsNullOrEmpty(joinedPaths))
            {
                var parts = joinedPaths.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i < parts.Length; i++)
                {
                    var p = parts[i].Trim();
                    if (p.Length > 0) paths.Add(p);
                }
            }

            Clear();
            picked?.Invoke(paths);
        }

        public void OnImagesError(string code)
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
