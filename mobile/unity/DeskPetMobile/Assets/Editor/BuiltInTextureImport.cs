using UnityEditor;

namespace DeskPet.EditorTools
{
    /// <summary>
    /// 内置开发贴图（仅 Dev 构建带内置模型，Release 不含内置）按最长边 4096、开 mipmap 导入；
    /// 低/中画质由 QualitySettings.globalTextureMipmapLimit 选择 mip 层级降级。
    /// </summary>
    public sealed class BuiltInTextureImport : AssetPostprocessor
    {
        private const string BuiltInTextureDir = "/Live2D/Model/DaFeiYu/大肥鱼.4096/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').Contains(BuiltInTextureDir))
            {
                return;
            }

            var importer = (TextureImporter)assetImporter;
            if (importer.maxTextureSize != 4096)
            {
                importer.maxTextureSize = 4096;
            }

            if (!importer.mipmapEnabled)
            {
                importer.mipmapEnabled = true;
            }
        }
    }
}
