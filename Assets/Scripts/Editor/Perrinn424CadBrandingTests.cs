using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class Perrinn424CadBrandingTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void RearMarksStayWhiteWhilePaintedPanelInkFollowsPaint(bool darkPaint)
    {
        // Samples lie inside opaque artwork used by both production LODs.
        var material = new Material(Resources.Load<Shader>("424Branding/Branding"));
        material.mainTexture = Resources.Load<Texture2D>("424Branding/BrandingAtlas");
        material.SetColor("_InkColor", darkPaint ? Color.white : Color.black);
        try
        {
            var rearPlate = RenderInk(material, new Vector2(.59423828125f, .62353515625f));
            var rearWing = RenderInk(material, new Vector2(.39111328125f, .77880859375f));
            var nose = RenderInk(material, new Vector2(.20361328125f, .62353515625f));
            var accent = RenderInk(material, new Vector2(.89013671875f, .55615234375f));
            AssertWhite(rearPlate, "Rear wheel-plate 424");
            AssertWhite(rearWing, "Rear-wing PERRINN");
            if (darkPaint) AssertWhite(nose, "Painted-panel 424 on dark paint");
            else Assert.That(Mathf.Max(nose.r, nose.g, nose.b), Is.LessThan(.45f),
                "Painted-panel 424 must retain black ink on light paint.");
            Assert.That(accent.g - accent.r, Is.GreaterThan(.2f), "Cyan artwork must keep its colour.");
            Assert.That(accent.b - accent.r, Is.GreaterThan(.2f), "Cyan artwork must keep its colour.");
        }
        finally { Object.DestroyImmediate(material); }
    }

    static void AssertWhite(Color colour, string label)
    {
        Assert.That(Mathf.Min(colour.r, colour.g, colour.b), Is.GreaterThan(.6f), label);
        Assert.That(Mathf.Max(colour.r, colour.g, colour.b) - Mathf.Min(colour.r, colour.g, colour.b),
            Is.LessThan(.05f), label);
    }

    static Color RenderInk(Material material, Vector2 uv)
    {
        var preview = new PreviewRenderUtility();
        var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var mesh = Object.Instantiate(quad.GetComponent<MeshFilter>().sharedMesh);
        Texture2D image = null;
        try
        {
            var coordinates = new Vector2[mesh.vertexCount];
            for (int i = 0; i < coordinates.Length; i++) coordinates[i] = uv;
            mesh.uv = coordinates;
            quad.GetComponent<MeshFilter>().sharedMesh = mesh;
            quad.GetComponent<Renderer>().sharedMaterial = material;
            preview.AddSingleGO(quad);
            preview.camera.transform.SetPositionAndRotation(new Vector3(0, 0, -2), Quaternion.identity);
            preview.camera.orthographic = true;
            preview.camera.orthographicSize = .6f;
            preview.camera.nearClipPlane = .1f;
            preview.camera.farClipPlane = 10;
            preview.lights[0].intensity = 1;
            preview.lights[0].transform.rotation = Quaternion.identity;
            preview.lights[1].intensity = 0;
            preview.ambientColor = Color.white;
            preview.BeginStaticPreview(new Rect(0, 0, 32, 32));
            preview.Render();
            image = preview.EndStaticPreview();
            return image.GetPixel(16, 16);
        }
        finally
        {
            if (image) Object.DestroyImmediate(image);
            preview.Cleanup();
            Object.DestroyImmediate(mesh);
        }
    }
}
