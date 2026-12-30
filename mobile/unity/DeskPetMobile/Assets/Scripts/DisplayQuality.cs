using UnityEngine;

namespace DeskPet
{
    /// <summary>P1-1：帧率与画质档位（桌面 app.js:1360-1374）。</summary>
    public static class DisplayQuality
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            Apply(SettingsStore.Current);
        }

        public static void Apply(PetSettings settings)
        {
            if (settings == null)
            {
                return;
            }

            // 旧存档 fps=0/非法值时回退 45，避免显示 45 但实际不限帧
            var fps = settings.fps == 30 || settings.fps == 45 || settings.fps == 60 ? settings.fps : 45;
            Application.targetFrameRate = fps;
            QualitySettings.vSyncCount = 0;
            QualitySettings.antiAliasing = settings.quality == 0 ? 0 : (settings.quality == 1 ? 2 : 4);
            QualitySettings.globalTextureMipmapLimit = settings.quality >= 2 ? 0 : 1;

            Debug.Log("CI_DISPLAY fps=" + settings.fps + " quality=" + settings.quality
                + " aa=" + QualitySettings.antiAliasing
                + " mip=" + QualitySettings.globalTextureMipmapLimit);
        }
    }
}
