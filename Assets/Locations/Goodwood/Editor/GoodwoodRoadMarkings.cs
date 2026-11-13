using System;
using UnityEditor;
using UnityEngine;

namespace Perrinn424
{
    static class GoodwoodRoadMarkings
    {
        const string MeshPath = "Assets/Locations/Goodwood/Start Line.asset";
        const string MaterialPath = "Assets/Locations/Goodwood/Road Paint.mat";
        const string LineName = "Painted start line";
        const float LineDepth = .24f;
        const float RoadClearance = .008f;
        const int Segments = 48;

        internal static GameObject AddStartLine(GoodwoodRun run, MeshFilter road)
        {
            var gate = run.gates[0];
            var roadSurface = road.gameObject.AddComponent<MeshCollider>();
            roadSurface.sharedMesh = road.sharedMesh;
            Mesh mesh;
            try
            {
                Physics.SyncTransforms();
                mesh = ProjectLine(gate, run.gateWidths[0], roadSurface);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(roadSurface);
            }

            var savedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (savedMesh)
            {
                EditorUtility.CopySerialized(mesh, savedMesh);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            else
            {
                savedMesh = mesh;
                AssetDatabase.CreateAsset(savedMesh, MeshPath);
            }

            var paint = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (!paint)
            {
                paint = new Material(Shader.Find("Standard")) { color = new Color(.79f, .77f, .71f) };
                paint.SetFloat("_Glossiness", .08f);
                AssetDatabase.CreateAsset(paint, MaterialPath);
            }

            var line = new GameObject(LineName);
            line.transform.SetParent(gate, false);
            line.AddComponent<MeshFilter>().sharedMesh = savedMesh;
            var renderer = line.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = paint;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return line;
        }

        static Mesh ProjectLine(Transform gate, float width, MeshCollider road)
        {
            var vertices = new Vector3[(Segments + 1) * 2];
            var triangles = new int[Segments * 6];
            float near = -LineDepth / 2f;
            float far = LineDepth / 2f;
            float nearLeft = FindRoadEdge(gate, road, -width / 2f, near);
            float nearRight = FindRoadEdge(gate, road, width / 2f, near);
            float farLeft = FindRoadEdge(gate, road, -width / 2f, far);
            float farRight = FindRoadEdge(gate, road, width / 2f, far);
            for (int segment = 0; segment <= Segments; segment++)
            {
                float fraction = (float)segment / Segments;
                int vertex = segment * 2;
                vertices[vertex] = ProjectPoint(gate, road, Mathf.Lerp(nearLeft, nearRight, fraction), near);
                vertices[vertex + 1] = ProjectPoint(gate, road, Mathf.Lerp(farLeft, farRight, fraction), far);
                if (segment == Segments) break;
                int face = segment * 6;
                triangles[face] = vertex;
                triangles[face + 1] = vertex + 1;
                triangles[face + 2] = vertex + 2;
                triangles[face + 3] = vertex + 1;
                triangles[face + 4] = vertex + 3;
                triangles[face + 5] = vertex + 2;
            }
            var mesh = new Mesh { name = LineName, vertices = vertices, triangles = triangles };
            mesh.RecalculateNormals();
            return mesh;
        }

        static float FindRoadEdge(Transform gate, MeshCollider road, float limit, float along)
        {
            if (RaycastRoad(gate, road, limit, along, out _)) return limit;

            float inside = 0f;
            float outside = limit;
            for (int step = 0; step < 12; step++)
            {
                float candidate = (inside + outside) / 2f;
                if (RaycastRoad(gate, road, candidate, along, out _)) inside = candidate;
                else outside = candidate;
            }
            return inside - Mathf.Sign(limit) * .02f;
        }

        static Vector3 ProjectPoint(Transform gate, MeshCollider road, float across, float along)
        {
            if (!RaycastRoad(gate, road, across, along, out var hit))
                throw new InvalidOperationException($"Goodwood start line lies outside the visible road at {across:F2} m.");
            return gate.InverseTransformPoint(hit.point + Vector3.up * RoadClearance);
        }

        static bool RaycastRoad(Transform gate, MeshCollider road, float across, float along, out RaycastHit hit)
        {
            Vector3 point = gate.TransformPoint(across, 0f, along);
            return road.Raycast(new Ray(point + Vector3.up * 3f, Vector3.down), out hit, 6f);
        }
    }
}
