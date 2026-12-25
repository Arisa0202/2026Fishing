using UnityEngine;

public class FishCatch : MonoBehaviour
{
    public enum ExitDirection
    {
        Up = 2,         // 上の画面外へ飛び抜ける
        OverCamera = 3  // カメラの上を飛び越えて後ろへ抜ける
    }

    private enum CatchPhase
    {
        Idle,
        FocusingCamera, // 先にカメラを魚の方へ向けている最中
        FocusHold,      // 中央に捉え終わったあとの一瞬の間
        Pulling         // 引き上げ〜回転〜画面外へ退場中
    }

    [Header("先にカメラを魚へ向ける設定（捉えてから引き上げる）")]
    public bool focusCameraBeforePull = true;  // オンなら、カメラが向き終わってから引き上げ始める
    public bool centerFishOnFocus = true;      // オンなら、引き上げ前の注目時は必ず画面のど真ん中に捉える
    [Min(0f)]
    public float focusTurnSpeed = 10.0f;       // 最初に魚の方へカメラを向ける速さ
    [Min(0.1f)]
    public float focusCompleteAngle = 1.5f;    // 目標角度との差がこの度数以下になったら「捉え終わった」と判定
    [Min(0f)]
    public float focusMaxDuration = 0.8f;      // 注目フェーズの最大待機秒数（無限待ち防止）
    [Min(0f)]
    public float focusHoldDuration = 0.1f;     // 中央に捉え終わってから引き上げ始めるまでの間（秒）

    [Header("飛び上がりの設定（今いる位置が基準）")]
    public Transform targetCamera;
    public float jumpHeight = 8.0f;            // 今いる位置から真上へ飛び上がる高さ（OverCamera＋ShowDuration=0では不使用）
    public float displayYawOffset = 0.0f;      // 到着時の横向き調整（0 / 90 / -90 / 180）
    [Min(0.01f)]
    public float duration = 1.2f;              // 水面から頂点・頭上まで上がる秒数

    [Header("見切れ防止の設定（画面内の余白）")]
    public bool clampToScreen = true;
    [Range(0.05f, 0.45f)]
    public float screenMarginX = 0.2f;         // 左右の端から内側へ確保する割合（大きい魚は 0.25〜0.3）
    [Range(0.05f, 0.45f)]
    public float screenMarginY = 0.2f;         // 上下の端から内側へ確保する割合

    [Header("ぐるぐる回る獲得演出の設定")]
    [Min(0f)]
    public float showDuration = 0.0f;          // 頂点で回して見せる秒数（0なら止まらず抜ける）
    public float spinSpeed = 360f;             // 1秒に回る角度（360で1回転、マイナスで逆回転、0で回転なし）

    [Header("画面外へ抜ける設定")]
    public ExitDirection exitDirection = ExitDirection.OverCamera;
    [Min(0.01f)]
    public float exitDuration = 0.8f;          // 頂点・頭上から画面外へ抜ける秒数
    public float exitDistance = 35.0f;         // 画面外へ移動させる距離
    public float exitHeightOffset = 4.0f;      // 退場時の高さのずれ（OverCameraなら頭上を通る高さ：4〜8推奨）

    [Header("引き上げ中のカメラ追尾設定（注目後の角度が基準）")]
    public bool trackWithCamera = true;               // カメラ制御全体のスイッチ（オフなら一切動かさない）
    [Range(0f, 1f)]
    public float cameraTrackStrength = 0.35f;         // 左右：魚の方向へどれだけ寄せるか
    [Min(0f)]
    public float maxCameraTurnAngle = 20.0f;          // 左右：基準角度から最大何度まで回すか
    [Range(0f, 1f)]
    public float cameraVerticalTrackStrength = 0.15f; // 上下：魚の方向へどれだけ寄せるか（0で固定）
    [Min(0f)]
    public float maxCameraVerticalAngle = 5.0f;       // 上下：基準角度から最大何度まで傾けるか
    [Min(0f)]
    public float cameraTurnSpeed = 3.0f;              // 引き上げ中の追従の滑らかさ
    [Min(0f)]
    public float cameraReturnSpeed = 5.0f;            // 退場中にカメラを元の向きへ戻す速さ

    [Header("釣り上げ音の設定")]
    public AudioSource audioSource;            // action.cs と同じオブジェクト等を指定（空欄なら自分から取得）
    public AudioClip pullSound;                // 飛び上がる瞬間に鳴らす効果音
    [Range(0f, 1f)]
    public float pullVolume = 1.0f;

    [Header("水しぶき演出の設定")]
    public GameObject splashPrefab;            // 水しぶきのPrefab
    public bool useFixedWaterY = true;         // オンなら海面の高さに固定して出す
    public float waterSurfaceY = 0.0f;         // 海面（Sea）のY座標
    public float splashYOffset = 0.2f;         // 海面から少し上にずらす微調整
    public float splashLifetime = 2.5f;        // 水しぶきを自動削除する秒数
    public float splashBaseDistance = 10.0f;   // 倍率1.0になる基準の距離（カメラからの距離）
    public float minSplashScale = 0.8f;        // 近いときの最小倍率
    public float maxSplashScale = 3.5f;        // 遠いときの最大倍率

    public bool CanBeCaught => !isCatching && !isCaught;
    public bool IsCaught => isCaught;                 // 画面外へ抜け終わったときに true になる
    public bool IsCatching => isCatching;

    private CatchPhase phase = CatchPhase.Idle;
    private bool isCatching = false;
    private bool isCaught = false;
    private bool didMoveCamera = false;
    private float timer = 0f;
    private float focusTimer = 0f;
    private float holdTimer = 0f;

    private Vector3 startPos;
    private Vector3 passPos;
    private Vector3 exitPos;
    private Vector3 approachStartTangent;
    private Vector3 passTangent;
    private Vector3 exitStartTangent;
    private Vector3 exitEndTangent;
    private Quaternion startRot;
    private Quaternion targetDisplayRot;
    private Quaternion focusTargetRot;
    private Quaternion pullBaseRot;
    private bool hasPullBaseRot = false;

    private float safeDuration = 1.2f;
    private float safeShowDuration = 0.0f;
    private float safeExitDuration = 0.8f;
    private float safeFocusMaxDuration = 0.8f;
    private float safeFocusHoldDuration = 0.1f;

    private FishSwim swimScript;

    // 最初の状態を覚えておく変数
    private Vector3 initialPos;
    private Quaternion initialRot;
    private Quaternion initialCameraRot;
    private bool hasInitialTransform = false;
    private bool hasInitialCameraRot = false;
    private bool wasSwimEnabled = true;

    void Start()
    {
        swimScript = GetComponent<FishSwim>();
        if (targetCamera == null && Camera.main != null)
        {
            targetCamera = Camera.main.transform;
        }

        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
        }

        initialPos = transform.position;
        initialRot = transform.rotation;
        hasInitialTransform = true;

        if (swimScript != null)
        {
            wasSwimEnabled = swimScript.enabled;
        }

        if (targetCamera != null)
        {
            initialCameraRot = targetCamera.rotation;
            hasInitialCameraRot = true;
        }
    }

    void Update()
    {
        if (!isCatching)
        {
            return;
        }

        switch (phase)
        {
            case CatchPhase.FocusingCamera:
                focusTimer += Time.deltaTime;
                RotateCameraToward(focusTargetRot, focusTurnSpeed);

                if (Quaternion.Angle(targetCamera.rotation, focusTargetRot) <= focusCompleteAngle
                    || focusTimer >= safeFocusMaxDuration)
                {
                    if (safeFocusHoldDuration > 0f)
                    {
                        holdTimer = 0f;
                        phase = CatchPhase.FocusHold;
                    }
                    else
                    {
                        BeginPullUp();
                    }
                }
                break;

            case CatchPhase.FocusHold:
                holdTimer += Time.deltaTime;
                RotateCameraToward(focusTargetRot, focusTurnSpeed);

                if (holdTimer >= safeFocusHoldDuration)
                {
                    BeginPullUp();
                }
                break;

            case CatchPhase.Pulling:
                UpdatePulling();
                break;
        }
    }

    void UpdatePulling()
    {
        timer += Time.deltaTime;
        float showEndTime = safeDuration + safeShowDuration;
        float totalDuration = showEndTime + safeExitDuration;

        if (timer < safeDuration)
        {
            // 1. 水面から頂点（OverCamera＋ShowDuration=0のときはカメラの頭上）へ移動
            float u = Mathf.Clamp01(timer / safeDuration);
            transform.position = EvaluateHermite(startPos, passPos, approachStartTangent, passTangent, u);
            transform.rotation = Quaternion.Slerp(startRot, targetDisplayRot, u);

            if (trackWithCamera && targetCamera != null)
            {
                LookCameraTowardFish();
            }
        }
        else if (timer < showEndTime)
        {
            // 2. 頂点でぐるぐる回る獲得演出（showDuration が 0 のときはスキップ）
            float spinTime = timer - safeDuration;
            transform.position = passPos;
            transform.rotation = Quaternion.AngleAxis(spinSpeed * spinTime, Vector3.up) * targetDisplayRot;

            if (trackWithCamera && targetCamera != null)
            {
                LookCameraTowardFish();
            }
        }
        else if (timer < totalDuration)
        {
            // 3. 回りながら画面外（exitPos）へ抜ける
            float v = Mathf.Clamp01((timer - showEndTime) / safeExitDuration);
            transform.position = EvaluateHermite(passPos, exitPos, exitStartTangent, exitEndTangent, v);

            float spinTime = timer - safeDuration;
            transform.rotation = Quaternion.AngleAxis(spinSpeed * spinTime, Vector3.up) * targetDisplayRot;

            if (trackWithCamera && didMoveCamera && targetCamera != null && hasInitialCameraRot)
            {
                ReturnCameraToInitial();
            }
        }
        else
        {
            // 画面外へ抜け終わった
            transform.position = exitPos;
            isCatching = false;
            isCaught = true;
            phase = CatchPhase.Idle;
        }
    }

    static Vector3 EvaluateHermite(Vector3 p0, Vector3 p1, Vector3 m0, Vector3 m1, float t)
    {
        float t2 = t * t;
        float t3 = t2 * t;
        float h00 = 2f * t3 - 3f * t2 + 1f;
        float h10 = t3 - 2f * t2 + t;
        float h01 = -2f * t3 + 3f * t2;
        float h11 = t3 - t2;
        return h00 * p0 + h10 * m0 + h01 * p1 + h11 * m1;
    }

    Quaternion ComputeCameraTargetRotation(
        Vector3 targetWorldPos,
        Quaternion baseRot,
        float yawStrength,
        float maxYaw,
        float pitchStrength,
        float maxPitch)
    {
        bool canTrackYaw = yawStrength > 0f && maxYaw > 0f;
        bool canTrackPitch = pitchStrength > 0f && maxPitch > 0f;
        if (!canTrackYaw && !canTrackPitch)
        {
            return baseRot;
        }

        Vector3 lookDir = targetWorldPos - targetCamera.position;
        if (lookDir.sqrMagnitude <= 0.01f)
        {
            return baseRot;
        }

        Vector3 baseForward = baseRot * Vector3.forward;
        Vector3 baseFlat = new Vector3(baseForward.x, 0f, baseForward.z);
        Vector3 lookFlat = new Vector3(lookDir.x, 0f, lookDir.z);

        // 左右（Yaw）
        float appliedYaw = 0f;
        if (canTrackYaw && baseFlat.sqrMagnitude > 0.001f && lookFlat.sqrMagnitude > 0.001f)
        {
            float yawDelta = Vector3.SignedAngle(baseFlat, lookFlat, Vector3.up);
            appliedYaw = Mathf.Clamp(yawDelta * yawStrength, -maxYaw, maxYaw);
        }

        // 上下（Pitch）
        float appliedPitch = 0f;
        if (canTrackPitch)
        {
            float basePitch = Mathf.Atan2(baseForward.y, baseFlat.magnitude) * Mathf.Rad2Deg;
            float lookPitch = Mathf.Atan2(lookDir.y, lookFlat.magnitude) * Mathf.Rad2Deg;
            float pitchDelta = lookPitch - basePitch;
            appliedPitch = Mathf.Clamp(pitchDelta * pitchStrength, -maxPitch, maxPitch);

            // 真上・真下を超えてひっくり返らないように制限
            float clampedTargetPitch = Mathf.Clamp(basePitch + appliedPitch, -85f, 85f);
            appliedPitch = clampedTargetPitch - basePitch;
        }

        // 左右をワールドY軸で回し、上下をカメラのローカルX軸で傾ける（横傾きを防ぐ）
        Quaternion targetRot = Quaternion.AngleAxis(appliedYaw, Vector3.up) * baseRot;
        targetRot = targetRot * Quaternion.Euler(-appliedPitch, 0f, 0f);
        return targetRot;
    }

    void RotateCameraToward(Quaternion targetRot, float turnSpeed)
    {
        if (targetCamera == null || turnSpeed <= 0f)
        {
            return;
        }

        didMoveCamera = true;
        float t = 1f - Mathf.Exp(-turnSpeed * Time.deltaTime);
        targetCamera.rotation = Quaternion.Slerp(targetCamera.rotation, targetRot, t);
    }

    void LookCameraTowardFish()
    {
        if (cameraTurnSpeed <= 0f)
        {
            return;
        }

        bool canTrackYaw = cameraTrackStrength > 0f && maxCameraTurnAngle > 0f;
        bool canTrackPitch = cameraVerticalTrackStrength > 0f && maxCameraVerticalAngle > 0f;
        if (!canTrackYaw && !canTrackPitch)
        {
            return;
        }

        Quaternion baseRot = hasPullBaseRot
            ? pullBaseRot
            : (hasInitialCameraRot ? initialCameraRot : targetCamera.rotation);

        Quaternion targetRot = ComputeCameraTargetRotation(
            transform.position,
            baseRot,
            cameraTrackStrength,
            maxCameraTurnAngle,
            cameraVerticalTrackStrength,
            maxCameraVerticalAngle);

        RotateCameraToward(targetRot, cameraTurnSpeed);
    }

    void ReturnCameraToInitial()
    {
        if (cameraReturnSpeed <= 0f)
        {
            return;
        }

        float t = 1f - Mathf.Exp(-cameraReturnSpeed * Time.deltaTime);
        targetCamera.rotation = Quaternion.Slerp(targetCamera.rotation, initialCameraRot, t);
    }

    public void StartCatch()
    {
        if (targetCamera == null)
        {
            if (Camera.main != null)
            {
                targetCamera = Camera.main.transform;
                if (!hasInitialCameraRot)
                {
                    initialCameraRot = targetCamera.rotation;
                    hasInitialCameraRot = true;
                }
            }
            else
            {
                Debug.LogWarning("FishCatch: targetCamera が設定されていません。");
                return;
            }
        }

        if (swimScript != null)
        {
            if (!isCatching && !isCaught)
            {
                wasSwimEnabled = swimScript.enabled;
            }
            swimScript.enabled = false;
        }

        startPos = transform.position;
        startRot = transform.rotation;

        safeDuration = Mathf.Max(0.01f, duration);
        safeShowDuration = Mathf.Max(0f, showDuration);
        safeExitDuration = Mathf.Max(0.01f, exitDuration);
        safeFocusMaxDuration = Mathf.Max(0f, focusMaxDuration);
        safeFocusHoldDuration = Mathf.Max(0f, focusHoldDuration);

        timer = 0f;
        focusTimer = 0f;
        holdTimer = 0f;
        hasPullBaseRot = false;
        didMoveCamera = false;
        isCatching = true;
        isCaught = false;

        // 先にカメラを魚の方へ向け終わってから引き上げる
        if (trackWithCamera && focusCameraBeforePull && safeFocusMaxDuration > 0f && focusTurnSpeed > 0f)
        {
            Quaternion baseRot = hasInitialCameraRot ? initialCameraRot : targetCamera.rotation;
            if (centerFishOnFocus)
            {
                focusTargetRot = ComputeCameraTargetRotation(startPos, baseRot, 1f, 180f, 1f, 180f);
            }
            else
            {
                focusTargetRot = ComputeCameraTargetRotation(
                    startPos,
                    baseRot,
                    cameraTrackStrength,
                    maxCameraTurnAngle,
                    cameraVerticalTrackStrength,
                    maxCameraVerticalAngle);
            }

            phase = CatchPhase.FocusingCamera;
        }
        else
        {
            BeginPullUp();
        }
    }

    // カメラが魚を捉え終わったタイミングで、その向きを基準に引き上げ軌道を計算して開始する
    void BeginPullUp()
    {
        if (audioSource != null && pullSound != null)
        {
            audioSource.PlayOneShot(pullSound, pullVolume);
        }

        SpawnSplash();

        pullBaseRot = targetCamera.rotation;
        hasPullBaseRot = true;

        Vector3 flatForward = targetCamera.forward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 0.001f)
        {
            flatForward = Vector3.forward;
        }
        flatForward.Normalize();
        Vector3 flatRight = Vector3.Cross(Vector3.up, flatForward);

        // OverCamera（または未設定の旧値）かつ Show Duration が 0 のときは、真上に跳ねず一気に頭上へ引き上げる
        bool directOverCamera = (exitDirection != ExitDirection.Up && safeShowDuration <= 0f);

        if (directOverCamera)
        {
            float currentSide = Vector3.Dot(startPos - targetCamera.position, flatRight);
            float overHeight = Mathf.Max(2.0f, exitHeightOffset);
            passPos = targetCamera.position + flatRight * currentSide + Vector3.up * overHeight;
            exitPos = passPos - flatForward * exitDistance;
        }
        else
        {
            // 画面中央へ寄せず、今いる位置からそのまま真上へ持ち上げる
            passPos = startPos + Vector3.up * jumpHeight;

            // 見切れ防止：画面の端ギリギリ〜外側になる魚だけ、少し内側へ寄せる
            if (clampToScreen)
            {
                Camera cam = targetCamera.GetComponent<Camera>();
                if (cam == null) cam = Camera.main;

                if (cam != null)
                {
                    Vector3 vp = cam.WorldToViewportPoint(passPos);
                    if (vp.z > Mathf.Max(0.1f, cam.nearClipPlane))
                    {
                        float minX = Mathf.Min(screenMarginX, 0.49f);
                        float minY = Mathf.Min(screenMarginY, 0.49f);
                        vp.x = Mathf.Clamp(vp.x, minX, 1f - minX);
                        vp.y = Mathf.Clamp(vp.y, minY, 1f - minY);
                        passPos = cam.ViewportToWorldPoint(vp);
                    }
                }
            }

            // 退場点（画面外）
            switch (exitDirection)
            {
                case ExitDirection.Up:
                    exitPos = passPos + Vector3.up * exitDistance;
                    break;
                case ExitDirection.OverCamera:
                default:
                    {
                        // 補正後の左右位置を保ったままカメラの後ろへ抜ける
                        float currentSide = Vector3.Dot(passPos - targetCamera.position, flatRight);
                        Vector3 behindCamera = targetCamera.position - flatForward * exitDistance + flatRight * currentSide;
                        exitPos = new Vector3(behindCamera.x, passPos.y + exitHeightOffset, behindCamera.z);
                        break;
                    }
            }
        }

        // 到着時にカメラの方へ側面を向ける（水平を保つ）
        Vector3 lookDir = directOverCamera
            ? (targetCamera.position - startPos)
            : (targetCamera.position - passPos);
        lookDir.y = 0f;
        if (lookDir.sqrMagnitude > 0.001f)
        {
            targetDisplayRot = Quaternion.LookRotation(lookDir) * Quaternion.Euler(0f, displayYawOffset, 0f);
        }
        else
        {
            targetDisplayRot = Quaternion.LookRotation(-flatForward) * Quaternion.Euler(0f, displayYawOffset, 0f);
        }

        Vector3 riseVec = passPos - startPos;
        Vector3 exitVec = exitPos - passPos;

        if (directOverCamera)
        {
            // 魚の位置から頭上・後ろへ、止まらず一気に滑らかな放物線でつなぐ
            float exitSpeed = exitVec.magnitude / safeExitDuration;
            float approachSpeed = riseVec.magnitude / safeDuration;
            float passSpeed = Mathf.Min(approachSpeed, exitSpeed * 1.5f);
            Vector3 passDir = Vector3.Dot(riseVec, -flatForward) > 0f && riseVec.sqrMagnitude > 0.001f
                ? riseVec.normalized
                : -flatForward;

            approachStartTangent = riseVec;
            passTangent = passDir * (passSpeed * safeDuration);
            exitStartTangent = passDir * (passSpeed * safeExitDuration);
            exitEndTangent = exitVec * 2f - exitStartTangent;
        }
        else if (safeShowDuration <= 0f && exitDirection == ExitDirection.Up && riseVec.y > 0f && exitVec.y > 0f)
        {
            // 真上へそのまま抜け続ける場合は、途中の減速を入れず滑らかにつなぐ
            float desiredExitStartY = riseVec.y * (safeExitDuration / safeDuration);
            float safeExitStartY = Mathf.Min(desiredExitStartY, exitVec.y * 2f);
            float matchedApproachEndY = safeExitStartY * (safeDuration / safeExitDuration);

            approachStartTangent = riseVec;
            passTangent = Vector3.up * matchedApproachEndY;
            exitStartTangent = Vector3.up * safeExitStartY;
            exitEndTangent = exitVec * 2f - exitStartTangent;
        }
        else
        {
            // 今いる位置から真上へ飛び上がり、そのまま画面外へ加速して抜ける
            approachStartTangent = riseVec * 2f;
            passTangent = Vector3.zero;
            exitStartTangent = Vector3.zero;
            exitEndTangent = exitVec * 2f;
        }

        timer = 0f;
        phase = CatchPhase.Pulling;
    }

    // シーンを再読み込みせず、魚と（動かした場合のみ）カメラを元に戻す
    public void ResetFish()
    {
        isCatching = false;
        isCaught = false;
        phase = CatchPhase.Idle;
        timer = 0f;
        focusTimer = 0f;
        holdTimer = 0f;
        hasPullBaseRot = false;

        if (hasInitialTransform)
        {
            transform.position = initialPos;
            transform.rotation = initialRot;
        }

        if (didMoveCamera && targetCamera != null && hasInitialCameraRot)
        {
            targetCamera.rotation = initialCameraRot;
        }
        didMoveCamera = false;

        if (swimScript != null)
        {
            swimScript.enabled = wasSwimEnabled;
        }
    }
    void SpawnSplash()
    {
        if (splashPrefab == null)
        {
            return;
        }

        Vector3 splashPos = startPos;
        if (useFixedWaterY)
        {
            splashPos.y = waterSurfaceY;
        }
        splashPos.y += splashYOffset;

        GameObject splash = Instantiate(splashPrefab, splashPos, Quaternion.identity);

        // ★カメラからの距離に応じてサイズを拡大する
        if (targetCamera != null && splashBaseDistance > 0.01f)
        {
            float distance = Vector3.Distance(targetCamera.position, splashPos);
            float scale = Mathf.Clamp(distance / splashBaseDistance, minSplashScale, maxSplashScale);
            splash.transform.localScale = Vector3.one * scale;
        }

        Destroy(splash, splashLifetime);
    }
}