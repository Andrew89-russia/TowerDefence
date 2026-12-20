
using System;
using System.Collections.Generic;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace TowerDefence;

public sealed class ZoneBoundaryVisuals : MonoBehaviour
{
    private const float FadeStart = 10f;
    private const float FadeFull = 2f;
    private const float MaxAlpha = 0.24f;
    private const float WallHeight = 4f;
    private const float SegmentSize = 2f;

    private Player? player;
    private Func<bool>? isBound;
    private Func<bool>? canShow;

    private Mesh? mesh;
    private Material? material;
    private MeshRenderer? wallRenderer;

    private Vector3[] vertices = Array.Empty<Vector3>();
    private Color[] colors = Array.Empty<Color>();

    internal static void TryCreate(
        Player player,
        Vector3[] points,
        Func<bool> isBound,
        Func<bool> canShow)
    {
        GameObject? root = null;

        try
        {
            root = new GameObject("TD_BoundaryVisuals");

            var visual = root.AddComponent<ZoneBoundaryVisuals>();

            visual.Initialize(
                player, points, isBound, canShow);

            TowerDefencePlugin.LogInfoStatic(
                "[TD Boundary Visuals] READY");
        }
        catch (Exception ex)
        {
            if (root != null)
                UnityEngine.Object.Destroy(root);

            TowerDefencePlugin.LogInfoStatic(
                "[TD Boundary Visuals] ERROR: " + ex);
        }
    }

    private void Initialize(
        Player localPlayer,
        Vector3[] points,
        Func<bool> boundCheck,
        Func<bool> visibilityCheck)
    {
        player = localPlayer;
        isBound = boundCheck;
        canShow = visibilityCheck;

        var shader = Shader.Find("Sprites/Default");

        if (shader == null || !shader.isSupported)
            throw new InvalidOperationException(
                "Transparent shader unavailable.");

        material = new Material(shader);
        material.color = Color.white;
        material.mainTexture = Texture2D.whiteTexture;

        var verts = new List<Vector3>();
        var triangles = new List<int>();

        for (int i = 0; i < points.Length; i++)
        {
            Vector3 a = points[i];
            Vector3 b = points[(i + 1) % points.Length];

            float length = Vector3.Distance(a, b);

            int steps = Mathf.Max(
                1, Mathf.CeilToInt(length / SegmentSize));

            int first = verts.Count;

            for (int j = 0; j <= steps; j++)
            {
                Vector3 p = Vector3.Lerp(
                    a, b, (float)j / steps);

                verts.Add(p + Vector3.down * 1.5f);
                verts.Add(p + Vector3.up * 0.8f);
                verts.Add(p + Vector3.up * WallHeight);

                if (j == 0)
                    continue;

                int left = first + (j - 1) * 3;
                int right = first + j * 3;

                for (int row = 0; row < 2; row++)
                {
                    triangles.Add(left + row);
                    triangles.Add(right + row);
                    triangles.Add(left + row + 1);

                    triangles.Add(right + row);
                    triangles.Add(right + row + 1);
                    triangles.Add(left + row + 1);
                }
            }
        }

        vertices = verts.ToArray();
        colors = new Color[vertices.Length];

        mesh = new Mesh();
        mesh.name = "TD_BoundaryMesh";
        mesh.MarkDynamic();

        if (vertices.Length > 65535)
            mesh.indexFormat = IndexFormat.UInt32;

        mesh.vertices = vertices;
        mesh.triangles = triangles.ToArray();
        mesh.colors = colors;
        mesh.uv = new Vector2[vertices.Length];

        mesh.RecalculateBounds();

        var filter = gameObject.AddComponent<MeshFilter>();
        filter.sharedMesh = mesh;

        wallRenderer = gameObject.AddComponent<MeshRenderer>();
        wallRenderer.sharedMaterial = material;

        wallRenderer.shadowCastingMode = ShadowCastingMode.Off;
        wallRenderer.receiveShadows = false;
        wallRenderer.enabled = false;
    }

    private void LateUpdate()
    {
        try
        {
            if (isBound == null || !isBound() || player == null)
            {
                Destroy(gameObject);
                return;
            }

            if (wallRenderer == null || mesh == null)
                return;

            if (canShow == null || !canShow() ||
                player.HealthController == null ||
                !player.HealthController.IsAlive)
            {
                wallRenderer.enabled = false;
                return;
            }

            Vector3 position = player.Position;

            bool visible = false;

            for (int i = 0; i < vertices.Length; i += 3)
            {
                float x = vertices[i].x - position.x;
                float z = vertices[i].z - position.z;

                float distance = Mathf.Sqrt(x * x + z * z);

                float t = Mathf.Clamp01(
                    (FadeStart - distance) /
                    (FadeStart - FadeFull));

                float alpha = Mathf.SmoothStep(
                    0f, MaxAlpha, t);

                colors[i] = new Color(
                    0.95f, 0.14f, 0.12f, alpha * 0.65f);

                colors[i + 1] = new Color(
                    0.95f, 0.14f, 0.12f, alpha);

                colors[i + 2] = new Color(
                    0.95f, 0.14f, 0.12f, 0f);

                if (alpha > 0.001f)
                    visible = true;
            }

            wallRenderer.enabled = visible;

            if (visible)
                mesh.colors = colors;
        }
        catch (Exception ex)
        {
            TowerDefencePlugin.LogInfoStatic(
                "[TD Boundary Visuals] UPDATE_ERROR: " + ex);

            Destroy(gameObject);
        }
    }

    private void OnDestroy()
    {
        if (mesh != null)
            Destroy(mesh);

        if (material != null)
            Destroy(material);
    }
}
