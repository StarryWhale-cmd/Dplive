using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DeskPet.EditorTools
{
    public static class AppIconSetup
    {
        private const string IconDir = "Assets/Art/AppIcon/generated/";

        public static void Inspect()
        {
            foreach (var kind in PlayerSettings.GetSupportedIconKindsForPlatform(BuildTargetGroup.Android))
            {
                Debug.Log("CI_ICON_KIND " + kind.GetType().FullName + " value=" + kind);
                var icons = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, kind);
                foreach (var icon in icons)
                {
                    Debug.Log("CI_ICON_SLOT kind=" + kind + " w=" + icon.width + " h=" + icon.height
                        + " min=" + icon.minLayerCount + " max=" + icon.maxLayerCount);
                }
            }
        }

        public static void Apply()
        {
            AssetDatabase.Refresh();
            foreach (var kind in PlayerSettings.GetSupportedIconKindsForPlatform(BuildTargetGroup.Android))
            {
                var kindName = kind.ToString() ?? string.Empty;
                var icons = PlayerSettings.GetPlatformIcons(BuildTargetGroup.Android, kind);
                var adaptive = kindName.StartsWith("Adaptive", StringComparison.Ordinal);
                var round = kindName.StartsWith("Round", StringComparison.Ordinal);
                foreach (var icon in icons)
                {
                    if (adaptive)
                    {
                        var bg = Load("adaptive_bg_" + icon.width + ".png");
                        var fg = Load("adaptive_fg_" + icon.width + ".png");
                        if (bg == null || fg == null)
                        {
                            throw new InvalidOperationException("missing adaptive texture for " + icon.width);
                        }

                        // Unity Android adaptive icon layer 0 = background, layer 1 = foreground.
                        icon.SetTextures(new[] { bg, fg });
                    }
                    else
                    {
                        var tex = Load((round ? "round_" : "legacy_") + icon.width + ".png");
                        if (tex == null)
                        {
                            throw new InvalidOperationException("missing icon texture for " + kindName + " " + icon.width);
                        }

                        icon.SetTexture(tex, 0);
                    }

                    Debug.Log("CI_ICON_SET kind=" + kindName + " size=" + icon.width + " layers=" + icon.layerCount);
                }

                PlayerSettings.SetPlatformIcons(BuildTargetGroup.Android, kind, icons);
            }

            PlayerSettings.productName = MobileCi.AppDisplayName;
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, MobileCi.AndroidPackageName);
            AssetDatabase.SaveAssets();
            Debug.Log("CI_ICON_APPLY_DONE product=" + PlayerSettings.productName
                + " package=" + PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android));
        }

        private static Texture2D Load(string file)
        {
            return AssetDatabase.LoadAssetAtPath<Texture2D>(IconDir + file);
        }
    }
}
