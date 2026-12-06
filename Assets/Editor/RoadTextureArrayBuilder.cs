using UnityEditor;
using UnityEngine;

public class RoadTextureArrayBuilder : EditorWindow
{
    private Texture2D slice0;
    private Texture2D slice1;
    private Texture2D slice2;
    private string assetName = "RoadBaseArray";

    [MenuItem("Tools/Road Texture Array Builder")]
    private static void Open()
    {
        GetWindow<RoadTextureArrayBuilder>("Road Array Builder");
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField(
            "Assign textures in array slice order:",
            EditorStyles.boldLabel
        );

        slice0 = (Texture2D)EditorGUILayout.ObjectField(
            "Slice 0 - Main Road",
            slice0,
            typeof(Texture2D),
            false
        );

        slice1 = (Texture2D)EditorGUILayout.ObjectField(
            "Slice 1 - Accessory A",
            slice1,
            typeof(Texture2D),
            false
        );

        slice2 = (Texture2D)EditorGUILayout.ObjectField(
            "Slice 2 - Accessory B",
            slice2,
            typeof(Texture2D),
            false
        );

        assetName = EditorGUILayout.TextField("Array Asset Name", assetName);

        EditorGUILayout.Space();

        EditorGUILayout.HelpBox(
            "All three source textures must have matching dimensions, " +
            "format, and mipmap settings. Create separate arrays for " +
            "base color, normals, and RMAO.",
            MessageType.Info
        );

        using (new EditorGUI.DisabledScope(
            slice0 == null || slice1 == null || slice2 == null
        ))
        {
            if (GUILayout.Button("Create Texture2DArray"))
            {
                CreateArray();
            }
        }
    }

    private void CreateArray()
    {
        Texture2D[] sources = { slice0, slice1, slice2 };

        if (!ValidateSources(sources))
            return;

        string path = EditorUtility.SaveFilePanelInProject(
            "Save Texture2DArray",
            assetName,
            "asset",
            "Choose where to save the texture array."
        );

        if (string.IsNullOrEmpty(path))
            return;

        TextureImporter importer =
            AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(slice0))
            as TextureImporter;

        // Color textures are normally sRGB. Normal/data maps are normally linear.
        bool linear = importer != null && !importer.sRGBTexture;

        bool hasMipmaps = slice0.mipmapCount > 1;

        Texture2DArray array = new Texture2DArray(
            slice0.width,
            slice0.height,
            3,
            slice0.format,
            hasMipmaps,
            linear
        );

        array.name = assetName;
        array.wrapMode = slice0.wrapMode;
        array.filterMode = slice0.filterMode;
        array.anisoLevel = slice0.anisoLevel;

        for (int slice = 0; slice < sources.Length; slice++)
        {
            for (int mip = 0; mip < slice0.mipmapCount; mip++)
            {
                Graphics.CopyTexture(
                    sources[slice],
                    0,
                    mip,
                    array,
                    slice,
                    mip
                );
            }
        }

        AssetDatabase.CreateAsset(array, path);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        EditorGUIUtility.PingObject(array);
        Selection.activeObject = array;

        Debug.Log($"Created texture array: {path}", array);
    }

    private bool ValidateSources(Texture2D[] sources)
    {
        Texture2D reference = sources[0];

        for (int i = 0; i < sources.Length; i++)
        {
            Texture2D source = sources[i];

            if (source.width != reference.width ||
                source.height != reference.height)
            {
                Debug.LogError(
                    "All slices in an array must have the same width and height."
                );
                return false;
            }

            if (source.format != reference.format)
            {
                Debug.LogError(
                    "All slices in an array must use the same texture format. " +
                    "Check their import settings."
                );
                return false;
            }

            if (source.mipmapCount != reference.mipmapCount)
            {
                Debug.LogError(
                    "All slices in an array must have matching mipmap settings."
                );
                return false;
            }

            TextureImporter importer =
                AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(source))
                as TextureImporter;

            if (importer == null)
            {
                Debug.LogError(
                    $"Could not read texture import settings for {source.name}."
                );
                return false;
            }

            TextureImporter referenceImporter =
                AssetImporter.GetAtPath(
                    AssetDatabase.GetAssetPath(reference)
                ) as TextureImporter;

            if (importer.sRGBTexture != referenceImporter.sRGBTexture)
            {
                Debug.LogError(
                    "All slices in an array must use matching sRGB/linear settings."
                );
                return false;
            }
        }

        return true;
    }
}