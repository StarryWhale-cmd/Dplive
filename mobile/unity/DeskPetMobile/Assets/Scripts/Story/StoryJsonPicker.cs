using System;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>
    /// 剧情 JSON 导入（SAF ACTION_OPEN_DOCUMENT）与导出（SAF ACTION_CREATE_DOCUMENT）。
    /// Android 走 DeskPetPicker.jar；Editor/其它平台明确报错，测试通过 TestHooks 注入结果。
    /// </summary>
    public static class StoryJsonPicker
    {
        public static void PickImport(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
#if UNITY_EDITOR
            var hook = TestImportHandler;
            if (hook != null)
            {
                hook(onPicked, onCancelled, onError);
                return;
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var bridge = StoryJsonPickerBridge.Ensure();
                bridge.SetImportHandlers(onPicked, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.StoryJsonImportPicker"))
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

        public static void Export(string fileName, string content, Action<string> onDone,
            Action onCancelled, Action<string> onError)
        {
            var safeName = string.IsNullOrEmpty(fileName) ? "story.json" : fileName;
            var body = content ?? string.Empty;
#if UNITY_EDITOR
            var hook = TestExportHandler;
            if (hook != null)
            {
                LastExportFileName = safeName;
                LastExportContent = body;
                string result;
                try
                {
                    result = hook(safeName, body) ?? "OK";
                }
                catch (Exception e)
                {
                    result = "EXCEPTION:" + e.Message;
                }

                if (string.Equals(result, "OK", StringComparison.Ordinal))
                {
                    onDone?.Invoke("editor://" + safeName);
                }
                else if (string.Equals(result, "CANCELLED", StringComparison.Ordinal))
                {
                    onCancelled?.Invoke();
                }
                else
                {
                    onError?.Invoke(result);
                }

                return;
            }
#endif
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                var bridge = StoryJsonPickerBridge.Ensure();
                bridge.SetExportHandlers(onDone, onCancelled, onError);
                using (var picker = new AndroidJavaClass("com.deskpet.picker.ProfileExportPicker"))
                {
                    picker.CallStatic("Open", bridge.gameObject.name, safeName, body);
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
        public static Action<Action<string>, Action, Action<string>> TestImportHandler;
        public static Func<string, string, string> TestExportHandler;
        public static string LastExportFileName = string.Empty;
        public static string LastExportContent = string.Empty;

        public static void ResetTestHooks()
        {
            TestImportHandler = null;
            TestExportHandler = null;
            LastExportFileName = string.Empty;
            LastExportContent = string.Empty;
        }
#endif
    }

    public sealed class StoryJsonPickerBridge : MonoBehaviour
    {
        private static StoryJsonPickerBridge _instance;
        private Action<string> _onImportPicked;
        private Action _onImportCancelled;
        private Action<string> _onImportError;
        private Action<string> _onExportDone;
        private Action _onExportCancelled;
        private Action<string> _onExportError;

        public static StoryJsonPickerBridge Ensure()
        {
            if (_instance != null)
            {
                return _instance;
            }

            var existing = UnityEngine.Object.FindObjectOfType<StoryJsonPickerBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetStoryJsonPickerBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<StoryJsonPickerBridge>();
            return _instance;
        }

        public void SetImportHandlers(Action<string> onPicked, Action onCancelled, Action<string> onError)
        {
            _onImportPicked = onPicked;
            _onImportCancelled = onCancelled;
            _onImportError = onError;
        }

        public void SetExportHandlers(Action<string> onDone, Action onCancelled, Action<string> onError)
        {
            _onExportDone = onDone;
            _onExportCancelled = onCancelled;
            _onExportError = onError;
        }

        public void OnImportPicked(string path)
        {
            var callback = _onImportPicked;
            ClearImport();
            callback?.Invoke(path ?? string.Empty);
        }

        public void OnImportError(string code)
        {
            var error = _onImportError;
            var cancelled = _onImportCancelled;
            ClearImport();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }

            error?.Invoke(code ?? string.Empty);
        }

        public void OnExportDone(string uri)
        {
            var callback = _onExportDone;
            ClearExport();
            callback?.Invoke(uri ?? string.Empty);
        }

        public void OnExportError(string code)
        {
            var error = _onExportError;
            var cancelled = _onExportCancelled;
            ClearExport();
            if (string.Equals(code, "CANCELLED", StringComparison.Ordinal))
            {
                cancelled?.Invoke();
                return;
            }

            error?.Invoke(code ?? string.Empty);
        }

        private void ClearImport()
        {
            _onImportPicked = null;
            _onImportCancelled = null;
            _onImportError = null;
        }

        private void ClearExport()
        {
            _onExportDone = null;
            _onExportCancelled = null;
            _onExportError = null;
        }
    }
}
