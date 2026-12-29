using UnityEngine;
using UnityEngine.Rendering;

/// <summary>每颗下坠球复用一个独立地面网格，外圈固定，内盘按半径增长。</summary>
internal sealed class DropWarning
{
    private const int Sides = 80;
    private readonly GameObject root;
    private readonly Mesh mesh;
    private readonly Material material;
    private readonly Vector3[] points = new Vector3[Sides * 3 + 1];
    private float inner;
    private float lastProgress = -1f;

    public DropWarning(Transform pool)
    {
        root = new GameObject("Drop Warning");
        root.transform.SetParent(pool, false);
        mesh = new Mesh { name = "Drop Warning" };
        mesh.MarkDynamic();
        var colors = new Color[points.Length];
        var indices = new int[Sides * 9];
        var fill = new Color(0.12f, 0.12f, 0.12f, 0.5f);
        colors[3 * Sides] = fill;
        for (int i = 0; i < Sides; i++)
        {
            float angle = 2f * Mathf.PI * i / Sides;
            points[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            colors[i] = colors[Sides + i] = Color.black;
            colors[2 * Sides + i] = fill;
            int next = (i + 1) % Sides;
            int j = 9 * i;
            indices[j] = i;
            indices[j + 1] = Sides + i;
            indices[j + 2] = next;
            indices[j + 3] = next;
            indices[j + 4] = Sides + i;
            indices[j + 5] = Sides + next;
            indices[j + 6] = 3 * Sides;
            indices[j + 7] = 2 * Sides + next;
            indices[j + 8] = 2 * Sides + i;
        }
        mesh.vertices = points;
        mesh.colors = colors;
        mesh.triangles = indices;
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = root.AddComponent<MeshRenderer>();
        material = new Material(Shader.Find("Sprites/Default"));
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    public void Show(Vector3 position, Vector3 normal, float radius, float progress)
    {
        if (radius <= 0f) { Hide(); return; }
        root.transform.SetPositionAndRotation(position + normal * 0.018f,
            Quaternion.FromToRotation(Vector3.up, normal));
        root.transform.localScale = Vector3.one * radius;
        float nextInner = 1f - Mathf.Min(0.1f, 0.04f / radius);
        if (inner != nextInner)
        {
            inner = nextInner;
            for (int i = 0; i < Sides; i++) points[Sides + i] = points[i] * inner;
            lastProgress = -1f;
        }
        SetProgress(progress);
        if (!root.activeSelf) root.SetActive(true);
    }

    public void SetProgress(float progress)
    {
        progress = Mathf.Clamp01(progress);
        if (progress == lastProgress) return;
        lastProgress = progress;
        for (int i = 0; i < Sides; i++)
            points[2 * Sides + i] = points[Sides + i] * progress;
        mesh.vertices = points;
    }

    public void Hide()
    {
        if (root != null && root.activeSelf) root.SetActive(false);
    }

    public void Dispose()
    {
        Object.Destroy(root);
        Object.Destroy(mesh);
        Object.Destroy(material);
    }
}
