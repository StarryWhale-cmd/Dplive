using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace DeskPet
{
    /// <summary>导出 profile.json：Android 走 SAF ACTION_CREATE_DOCUMENT，只在编辑/无插件时明确报错。</summary>
    public static class InteractionProfileExporter
    {
        public static string BuildJson(string modelId, string modelName, InteractionProfileData profile)
        {
            var data = profile != null ? profile.Clone() : new InteractionProfileData();
            data.modelId = modelId ?? string.Empty;
            return InteractionProfileStore.SerializeForExport(data, modelName);
        }

        public static string BuildFileName(string modelName, DateTime now)
        {
            var raw = string.IsNullOrWhiteSpace(modelName)
                ? InteractionProfileTexts.BrowserFallbackModel
                : modelName.Trim();
            var sb = new StringBuilder();
            for (var i = 0; i < raw.Length && sb.Length < 32; i++)
            {
                var c = raw[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            var safe = sb.ToString().Trim('_', '-', '.');
            if (string.IsNullOrEmpty(safe))
            {
                safe = InteractionProfileTexts.BrowserFallbackModel;
            }

            return "profile-" + safe + "-" + now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + ".json";
        }

        public static void Export(string fileName, string content, Action<string> onDone,
            Action onCancelled, Action<string> onError)
        {
            var safeName = string.IsNullOrEmpty(fileName) ? "profile.json" : fileName;
            var body = content ?? string.Empty;
#if UNITY_EDITOR
            var hook = TestHandler;
            if (hook != null)
            {
                LastTestFileName = safeName;
                LastTestContent = body;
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
                var bridge = ProfileExportBridge.Ensure();
                bridge.SetHandlers(onDone, onCancelled, onError);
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
        public static Func<string, string, string> TestHandler;
        public static string LastTestFileName = string.Empty;
        public static string LastTestContent = string.Empty;

        public static void ResetTestHooks()
        {
            TestHandler = null;
            LastTestFileName = string.Empty;
            LastTestContent = string.Empty;
        }
#endif
    }

    public sealed class ProfileExportBridge : MonoBehaviour
    {
        private static ProfileExportBridge _instance;
        private Action<string> _onDone;
        private Action _onCancelled;
        private Action<string> _onError;

        public static ProfileExportBridge Ensure()
        {
            if (_instance != null) return _instance;
            var existing = UnityEngine.Object.FindObjectOfType<ProfileExportBridge>();
            if (existing != null)
            {
                _instance = existing;
                return _instance;
            }

            var go = new GameObject("DeskPetProfileExportBridge");
            UnityEngine.Object.DontDestroyOnLoad(go);
            _instance = go.AddComponent<ProfileExportBridge>();
            return _instance;
        }

        public void SetHandlers(Action<string> onDone, Action onCancelled, Action<string> onError)
        {
            _onDone = onDone;
            _onCancelled = onCancelled;
            _onError = onError;
        }

        public void Clear()
        {
            _onDone = null;
            _onCancelled = null;
            _onError = null;
        }

        public void OnExportDone(string uri)
        {
            var callback = _onDone;
            Clear();
            callback?.Invoke(uri ?? string.Empty);
        }

        public void OnExportError(string code)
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
    }
}
