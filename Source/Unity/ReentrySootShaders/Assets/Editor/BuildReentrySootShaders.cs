#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Open Source/Unity/ReentrySootShaders as a Unity 2019.4 project (matching KSP 1.12),
/// then use menu ReentrySoot → Build Shader Bundle.
/// Packs MottledSoot into ReentrySoot.bundle.
/// Output: GameData/ReentrySoot/Shaders/ReentrySoot.bundle
/// </summary>
public static class BuildReentrySootShaders
{
    // Unity's BuildPipeline always writes lowercase assetBundleName on disk;
    // we rename afterwards so the shipped file is ReentrySoot.bundle.
    private const string BundleName = "ReentrySoot";
    private const string ShaderAsset = "Assets/Shaders/MottledSoot.shader";

    [MenuItem("ReentrySoot/Build Shader Bundle")]
    public static void Build()
    {
        // Assets → ReentrySootShaders → Unity → Source → repo root
        string repoRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", ".."));
        string outDir = Path.Combine(repoRoot, "GameData", "ReentrySoot", "Shaders");
        Directory.CreateDirectory(outDir);

        AssetImporter importer = AssetImporter.GetAtPath(ShaderAsset);
        if (importer == null)
        {
            Debug.LogError("Missing " + ShaderAsset + " — copy MottledSoot.shader into Assets/Shaders/ first.");
            return;
        }

        importer.assetBundleName = BundleName;
        importer.SaveAndReimport();

        AssetBundleBuild[] builds =
        {
            new AssetBundleBuild
            {
                assetBundleName = BundleName + ".bundle",
                assetNames = new[] { ShaderAsset }
            }
        };

        BuildPipeline.BuildAssetBundles(
            outDir,
            builds,
            BuildAssetBundleOptions.None,
            BuildTarget.StandaloneWindows64);

        string desired = Path.Combine(outDir, BundleName + ".bundle");
        string unityLower = Path.Combine(outDir, BundleName.ToLowerInvariant() + ".bundle");
        ForceFileNameCasing(unityLower, desired);

        TryDelete(Path.Combine(outDir, "Shaders"));
        TryDelete(Path.Combine(outDir, "Shaders.manifest"));
        TryDelete(Path.Combine(outDir, BundleName.ToLowerInvariant() + ".bundle.manifest"));
        TryDelete(Path.Combine(outDir, BundleName + ".bundle.manifest"));

        Debug.Log("Built ReentrySoot shader bundle → " + desired);
    }

    /// <summary>
    /// Windows is case-insensitive, so a single Move won't change casing —
    /// go through a temp name first.
    /// </summary>
    private static void ForceFileNameCasing(string unityPath, string desiredPath)
    {
        string source = null;
        if (File.Exists(unityPath))
        {
            source = unityPath;
        }
        else if (File.Exists(desiredPath))
        {
            source = desiredPath;
        }

        if (source == null)
        {
            Debug.LogWarning(
                "Bundle build finished but no .bundle file was found in "
                + Path.GetDirectoryName(desiredPath));
            return;
        }

        string temp = desiredPath + ".rename-tmp";
        TryDelete(temp);
        File.Move(source, temp);
        TryDelete(desiredPath);
        File.Move(temp, desiredPath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // ignore cleanup failures
        }
    }
}
#endif
