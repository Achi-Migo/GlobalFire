using UnityEditor;
using UnityEngine;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// 经典模式环境美术（Assets/Art/Environment/，Poly Haven CC0 派生）导入设置：
    /// *_normal → Normal Map；地表 / 道具贴图重复平铺；精灵贴图 alpha 透明 + Clamp；天空图横向重复；FBX 不导入材质 / 动画。
    /// </summary>
    public sealed class EnvAssetImporter : AssetPostprocessor
    {
        const string Root = "Assets/Art/Environment/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root)) return;
            var ti = (TextureImporter)assetImporter;
            string name = System.IO.Path.GetFileNameWithoutExtension(assetPath);
            bool normal = name.EndsWith("_normal");
            ti.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            ti.sRGBTexture = !normal;
            ti.mipmapEnabled = true;
            ti.isReadable = false;
            ti.anisoLevel = 4;
            ti.textureCompression = TextureImporterCompression.Compressed;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            if (assetPath.Contains("/Sprites/"))
            {
                ti.alphaIsTransparency = !normal;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.maxTextureSize = 512;
            }
            else if (assetPath.Contains("/Sky/"))
            {
                ti.wrapModeU = TextureWrapMode.Repeat;
                ti.wrapModeV = TextureWrapMode.Clamp;
                ti.maxTextureSize = 512;
                ti.mipmapEnabled = false;
            }
            else
            {
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.maxTextureSize = 1024;
            }
        }

        void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Root)) return;
            var mi = (ModelImporter)assetImporter;
            mi.materialImportMode = ModelImporterMaterialImportMode.None;
            mi.importAnimation = false;
            mi.animationType = ModelImporterAnimationType.None;
            mi.importCameras = false;
            mi.importLights = false;
            mi.isReadable = false;
            mi.importNormals = ModelImporterNormals.Import;
            mi.importTangents = ModelImporterTangents.CalculateMikk;
            mi.meshCompression = ModelImporterMeshCompression.Off;
            mi.addCollider = false;
            mi.bakeAxisConversion = true;
        }
    }
}
