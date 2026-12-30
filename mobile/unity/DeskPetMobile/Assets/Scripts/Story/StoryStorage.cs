using System;
using System.IO;
using UnityEngine;

namespace DeskPet.Story
{
    /// <summary>
    /// 剧情用户数据目录：Application.persistentDataPath/story/。
    /// 用户故事、背景元数据与背景图都在这里，不写 settings.json / PlayerPrefs / 日志内容。
    /// </summary>
    public static class StoryStorage
    {
        private static string _rootOverride;

        public static string DataRoot
        {
            get
            {
                return string.IsNullOrEmpty(_rootOverride)
                    ? Path.Combine(Application.persistentDataPath, "story")
                    : _rootOverride;
            }
        }

        public static string UserStoriesPath
        {
            get { return Path.Combine(DataRoot, "user-stories.json"); }
        }

        public static string BackgroundMetadataPath
        {
            get { return Path.Combine(DataRoot, "backgrounds.json"); }
        }

        public static string BackgroundsDir
        {
            get { return Path.Combine(DataRoot, "backgrounds"); }
        }

        public static void SetDataRootForTest(string root)
        {
            _rootOverride = root;
            StoryBackgroundStore.ClearCache();
        }

        public static void ResetDataRootForTest()
        {
            _rootOverride = null;
            StoryBackgroundStore.ClearCache();
        }

        public static string SafeFileToken(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "empty";
            }

            uint hash = 2166136261u;
            var token = new System.Text.StringBuilder();
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                hash ^= c;
                hash *= 16777619u;
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-' || c == '_')
                {
                    if (token.Length < 24)
                    {
                        token.Append(c);
                    }
                }
            }

            if (token.Length == 0)
            {
                token.Append("item");
            }

            return token + "_" + hash.ToString("x8");
        }

        internal static bool WriteBytesAtomic(string path, byte[] bytes)
        {
            if (string.IsNullOrEmpty(path) || bytes == null)
            {
                return false;
            }

            var tmp = path + ".tmp";
            var old = path + ".old";
            try
            {
                MaybeFailPath("writeTmp", path);
                MaybeFailStep("writeTmp");
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }

                if (!File.Exists(path))
                {
                    MaybeFailStep("moveNew");
                    File.Move(tmp, path);
                    return true;
                }

                TryDelete(old);
                try
                {
                    MaybeFailStep("replace");
                    File.Replace(tmp, path, old, true);
                }
                catch (Exception)
                {
                    if (File.Exists(old))
                    {
                        TryDelete(old);
                    }

                    MaybeFailStep("moveOld");
                    File.Move(path, old);
                    try
                    {
                        MaybeFailStep("moveMain");
                        File.Move(tmp, path);
                    }
                    catch (Exception)
                    {
                        if (!File.Exists(path) && File.Exists(old))
                        {
                            try
                            {
                                File.Move(old, path);
                            }
                            catch (Exception)
                            {
                                // 回滚失败保留 old 供人工恢复，不覆盖原异常
                            }
                        }

                        throw;
                    }
                }

                TryDelete(old);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryStorage] 原子写失败：" + e.GetType().Name + ": " + e.Message);
                TryDelete(tmp);
                TryDelete(old);
                return false;
            }
        }

        internal static void TryDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[StoryStorage] 删除文件失败：" + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void MaybeFailStep(string step)
        {
#if UNITY_EDITOR
            var hook = TestFailStep;
            if (hook != null && hook(step))
            {
                throw new IOException("StoryStorage 注入失败: " + step);
            }
#endif
        }

        private static void MaybeFailPath(string step, string path)
        {
#if UNITY_EDITOR
            var hook = TestFailPath;
            if (hook != null && hook(step, path ?? string.Empty))
            {
                throw new IOException("StoryStorage 注入失败: " + step + " " + path);
            }
#endif
        }

#if UNITY_EDITOR
        public static Func<string, bool> TestFailStep;
        public static Func<string, string, bool> TestFailPath;

        public static void ResetTestHooks()
        {
            TestFailStep = null;
            TestFailPath = null;
        }
#endif
    }
}
