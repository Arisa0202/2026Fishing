using UnityEngine;

public class SimpleWave : MonoBehaviour
{
    public float waveHeight = 0.15f; // 波の高さ
    public float waveSpeed = 1.5f;   // 波の速さ
    public float waveScale = 0.5f;   // 波の細かさ

    private Mesh mesh;
    private Vector3[] baseVertices;
    private Vector3[] displacedVertices;

    void Start()
    {
        mesh = GetComponent<MeshFilter>().mesh;
        baseVertices = mesh.vertices;
        displacedVertices = new Vector3[baseVertices.Length];
    }

    void Update()
    {
        float time = Time.time * waveSpeed;
        for (int i = 0; i < baseVertices.Length; i++)
        {
            Vector3 v = baseVertices[i];
            // XとZの座標から波の高さを計算
            v.y = Mathf.Sin(v.x * waveScale + time) * Mathf.Cos(v.z * waveScale + time) * waveHeight;
            displacedVertices[i] = v;
        }
        mesh.vertices = displacedVertices;
        mesh.RecalculateNormals(); // 光の反射を波に合わせて更新
    }
}