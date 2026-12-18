using UnityEngine;

public class FishCatch : MonoBehaviour
{
    [Header("釣り上げ先の設定")]
    public Transform targetCamera;
    public float distanceInFront = 10.0f;
    public float jumpHeight = 8.0f;
    [Min(0.01f)]
    public float duration = 1.2f;

    [Header("カメラ追尾の設定")]
    public bool trackWithCamera = true;
    [Min(0f)]
    public float cameraTurnSpeed = 6.0f;

    // 管理役（FishingManager）から状態を確認するためのプロパティ
    public bool CanBeCaught => !isCatching && !isCaught;
    public bool IsCatching => isCatching || isCameraSettling;

    private bool isCatching = false;
    private bool isCaught = false;
    private bool isCameraSettling = false;
    private float timer = 0f;
    private Vector3 startPos;
    private Vector3 endPos;
    private FishSwim swimScript;

    void Start()
    {
        swimScript = GetComponent<FishSwim>();
        if (targetCamera == null && Camera.main != null)
        {
            targetCamera = Camera.main.transform;
        }
    }

    void Update()
    {
        if (isCatching)
        {
            timer += Time.deltaTime;
            float t = Mathf.Clamp01(timer / Mathf.Max(0.01f, duration));

            Vector3 currentPos = Vector3.Lerp(startPos, endPos, t);
            currentPos.y += Mathf.Sin(t * Mathf.PI) * jumpHeight;
            transform.position = currentPos;

            transform.Rotate(0f, 360f * Time.deltaTime, 0f, Space.World);

            if (trackWithCamera && targetCamera != null)
            {
                LookCameraTowardFish();
            }

            if (t >= 1f)
            {
                isCatching = false;
                isCaught = true;
                isCameraSettling = trackWithCamera;

                if (targetCamera != null)
                {
                    Vector3 lookDir = targetCamera.position - transform.position;
                    lookDir.y = 0f;
                    if (lookDir.sqrMagnitude > 0.001f)
                    {
                        transform.rotation = Quaternion.LookRotation(lookDir);
                    }
                    transform.Rotate(0f, 90f, 0f, Space.World);
                }
            }
        }
        else if (isCaught)
        {
            if (isCameraSettling && trackWithCamera && targetCamera != null)
            {
                float angleLeft = LookCameraTowardFish();
                if (angleLeft <= 0.1f)
                {
                    isCameraSettling = false;
                }
            }
            else
            {
                isCameraSettling = false;
            }

            transform.Rotate(0f, 40f * Time.deltaTime, 0f, Space.World);
        }
    }

    float LookCameraTowardFish()
    {
        if (cameraTurnSpeed <= 0f)
        {
            return 0f;
        }

        Vector3 lookDir = transform.position - targetCamera.position;
        if (lookDir.sqrMagnitude <= 0.01f)
        {
            return 0f;
        }

        Quaternion targetRot = Quaternion.LookRotation(lookDir);
        float t = 1f - Mathf.Exp(-cameraTurnSpeed * Time.deltaTime);
        targetCamera.rotation = Quaternion.Slerp(targetCamera.rotation, targetRot, t);
        return Quaternion.Angle(targetCamera.rotation, targetRot);
    }

    public void StartCatch()
    {
        if (targetCamera == null)
        {
            if (Camera.main != null)
            {
                targetCamera = Camera.main.transform;
            }
            else
            {
                Debug.LogWarning("FishCatch: targetCamera が設定されていません。");
                return;
            }
        }

        if (swimScript != null)
        {
            swimScript.enabled = false;
        }

        startPos = transform.position;
        endPos = targetCamera.position + targetCamera.forward * distanceInFront;

        timer = 0f;
        isCatching = true;
        isCaught = false;
        isCameraSettling = false;
    }
}