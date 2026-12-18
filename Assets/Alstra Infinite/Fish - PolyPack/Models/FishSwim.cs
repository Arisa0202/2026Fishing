using UnityEngine;

public class FishSwim : MonoBehaviour
{
    [Header("泳ぐ設定")]
    public float moveSpeed = 3.0f;       // 泳ぐ速さ
    public float turnSpeed = 4.0f;       // 回転の滑らかさ（大きいほど素早く曲がる）
    public float minChangeTime = 1.2f;   // 向きを変える最短時間（秒）
    public float maxChangeTime = 2.8f;   // 向きを変える最長時間（秒）

    [Header("泳ぐ範囲（配置した位置が基準）")]
    public float swimRadius = 5.0f;      // 左右・前後の広がり
    [Min(0f)]
    public float verticalRange = 0.5f;   // 上下に動く幅（0にすると高さを固定）

    [Header("体の揺れ（泳ぎ感）")]
    public float wiggleSpeed = 6.0f;     // 揺れる速さ
    public float wiggleAngle = 4.0f;     // 揺れる角度（0にすると揺れない）

    private Vector3 startPos;
    private Vector3 targetPos;
    private float timer;
    private float nextChangeTime;
    private Quaternion baseRotation;

    void Start()
    {
        startPos = transform.position;
        baseRotation = transform.rotation;
        PickNewTarget();
    }

    void Update()
    {
        timer += Time.deltaTime;

        // 目的地に近づくか、ランダムな時間が経ったら次の目的地へ
        if (Vector3.Distance(transform.position, targetPos) < 2.0f || timer >= nextChangeTime)
        {
            PickNewTarget();
        }

        // 目的地の方向へ滑らかに回転（指数関数的な補間でカクつきを抑える）
        Vector3 direction = targetPos - transform.position;
        if (direction.sqrMagnitude > 0.01f)
        {
            Quaternion targetRotation = Quaternion.LookRotation(direction);
            float t = 1f - Mathf.Exp(-turnSpeed * Time.deltaTime);
            baseRotation = Quaternion.Slerp(baseRotation, targetRotation, t);
        }

        // 体の左右の揺れを重ねて適用
        float wiggle = Mathf.Sin(Time.time * wiggleSpeed) * wiggleAngle;
        transform.rotation = baseRotation * Quaternion.Euler(0f, wiggle, 0f);

        // 進行方向（揺れる前の向き）にまっすぐ進む
        transform.position += baseRotation * Vector3.forward * moveSpeed * Time.deltaTime;

        // 慣性で上下の範囲外へはみ出さないように制限
        Vector3 pos = transform.position;
        pos.y = Mathf.Clamp(pos.y, startPos.y - verticalRange, startPos.y + verticalRange);
        transform.position = pos;
    }

    void PickNewTarget()
    {
        float randomX = startPos.x + Random.Range(-swimRadius, swimRadius);
        float randomZ = startPos.z + Random.Range(-swimRadius, swimRadius);
        float randomY = startPos.y + Random.Range(-verticalRange, verticalRange);

        targetPos = new Vector3(randomX, randomY, randomZ);
        timer = 0f;
        nextChangeTime = Random.Range(minChangeTime, maxChangeTime);
    }
}