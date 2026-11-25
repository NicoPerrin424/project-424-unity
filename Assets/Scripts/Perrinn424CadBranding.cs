using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Approved Classic artwork on both detail levels of the production 424.</summary>
public class Perrinn424CadBranding : MonoBehaviour
{
    [Serializable] class MeshData
    {
        public Vector3[] vertices;
        public Vector3[] normals;
        public Vector2[] uv;
        public int[] triangles;
    }
    [Serializable] class Variant { public string name; public MeshData[] lods; }
    [Serializable] class Catalog { public Variant[] variants; }

    Mesh[] meshes;
    Material material;
    GameObject visuals;
    bool initialized;
    bool darkPaint;
    public bool DarkPaint => darkPaint;
    public void SetDarkPaint(bool dark)
    {
        darkPaint = dark;
        if (!visuals) return;
        foreach (var renderer in visuals.GetComponentsInChildren<Renderer>(true)) {
            var properties = new MaterialPropertyBlock(); renderer.GetPropertyBlock(properties, 0);
            properties.SetColor("_InkColor", dark ? Color.white : Color.black);
            renderer.SetPropertyBlock(properties, 0);
        }
    }

    void OnEnable() { if (Application.isPlaying) Initialize(); }

    public void Initialize()
    {
        if (initialized) return;
        var text = Resources.Load<TextAsset>("424Branding/Layouts");
        if (text == null) throw new InvalidOperationException("Production branding geometry is missing.");
        var catalog = JsonUtility.FromJson<Catalog>(text.text);
        Resources.UnloadAsset(text);
        if (catalog == null || catalog.variants == null || catalog.variants.Length != 1 ||
            catalog.variants[0].name != "Classic" || catalog.variants[0].lods.Length != 2)
            throw new InvalidOperationException("Expected the approved Classic artwork at both detail levels.");
        var atlas = Resources.Load<Texture2D>("424Branding/BrandingAtlas");
        var shader = Resources.Load<Shader>("424Branding/Branding");
        if (atlas == null || shader == null) throw new InvalidOperationException("Production branding texture or shader is missing.");
        var car = transform.name == "424 Onshape Body" ? transform.parent : transform;
        var body = car.Find("424 Onshape Body");
        var group = body != null ? body.GetComponent<LODGroup>() : null;
        if (group == null || group.GetLODs().Length != 2) throw new InvalidOperationException("Production body detail levels are missing.");
        int layer = body.gameObject.layer;
        material = new Material(shader) { name = "424 Classic branding", mainTexture = atlas };
        material.SetFloat("_Cutoff", .45f);
        SetDarkPaint(darkPaint);
        visuals = new GameObject("424 Classic branding") { layer = layer };
        visuals.transform.SetParent(car, false);
        meshes = new Mesh[2];
        var levels = group.GetLODs();
        for (int level = 0; level < 2; level++)
        {
            var data = catalog.variants[0].lods[level];
            if (data.vertices == null || data.vertices.Length > 50000 || data.normals.Length != data.vertices.Length ||
                data.uv.Length != data.vertices.Length || data.triangles.Length % 3 != 0 ||
                data.triangles.Any(i => i < 0 || i >= data.vertices.Length))
                throw new InvalidOperationException("Invalid production branding mesh.");
            var mesh = new Mesh { name = "424 Classic branding LOD" + level };
            mesh.vertices = data.vertices; mesh.normals = data.normals; mesh.uv = data.uv;
            mesh.triangles = data.triangles; mesh.RecalculateBounds(); mesh.UploadMeshData(true);
            meshes[level] = mesh;
            var child = new GameObject("Branding LOD" + level, typeof(MeshFilter), typeof(MeshRenderer)) { layer = layer };
            child.transform.SetParent(visuals.transform, false);
            child.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            levels[level].renderers = levels[level].renderers.Concat(new Renderer[] { renderer }).ToArray();
        }
        group.SetLODs(levels);
        initialized = true;
        SetDarkPaint(darkPaint);
    }

    void OnDestroy()
    {
        if (meshes != null) foreach (var mesh in meshes) Release(mesh);
        Release(material); Release(visuals);
    }

    static void Release(UnityEngine.Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) Destroy(value); else DestroyImmediate(value);
    }
}
