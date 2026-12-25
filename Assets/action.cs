using System.Globalization;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

public class action : MonoBehaviour
{
    [Header("シリアル通信設定")]
    public string portName = "COM6";
    public int baudRate = 115200;

    // Arduinoとのシリアル通信
    private SerialPort serial;

    // 受信スレッド
    private Thread receiveThread;
    private volatile bool running = false;

    // 最新データと受信フラグ（スレッド間で受け渡し）
    private string latestData = null;
    private readonly object dataLock = new object();
    private bool caughtSignal = false;
    private bool vibrationStarted = false;       // 状態2で振動開始を受け取ったか（判定用）
    private bool vibrationAudioPending = false;  // メインスレッドで暴れ音を始める合図

    // Unityで傾ける物体
    [Header("竿の回転設定")]
    public Transform targetObject;
    public float rotationMultiplier = 1.0f;
    public float smoothSpeed = 10.0f;

    [Header("釣りシステム連携")]
    public FishingManager fishingManager;
    [Min(0f)]
    public float state3Cooldown = 1.0f;          // 状態3→1にすぐ戻る誤判定を防ぐ秒数（元と同じにするなら 0）

    [Header("ルアー着水音の設定")]
    public AudioSource audioSource;              // 1つ目の Audio Source
    public AudioClip splashSound;                // ルアー着水音
    [Range(0f, 1f)]
    public float splashVolume = 1.0f;
    public bool allowSplashTestKey = true;       // キーボード確認用（本番ではオフ可）
    public KeyCode splashTestKey = KeyCode.C;    // 確認用キー（C = Cast）

    [Header("水面で暴れる音の設定（状態2・振動中）")]
    public AudioSource struggleAudioSource;      // 2つ目の Audio Source（着水音とは別にする）
    public AudioClip struggleSound;              // バシャバシャ音
    [Range(0f, 1f)]
    public float struggleVolume = 1.0f;
    public bool syncStruggleWithVibration = true;// オンなら VIBRATION_STARTED 受信で開始／オフなら状態2突入で開始
    [Min(0f)]
    public float struggleStartDelay = 0.0f;      // 開始を遅らせる秒数（着水音と被るなら 0.5 などに調整）
    public bool struggleLoop = true;             // 引き上げるまでループ再生するか
    public bool allowStruggleTestKey = true;     // キーボード確認用（本番ではオフ可）
    public KeyCode struggleTestKey = KeyCode.V;  // 確認用キー（押すたびに再生／停止）

    // 初期回転
    private Quaternion initialRotation;
    private Quaternion targetRotation;

    // 加速度データ
    private float accX;
    private float accY;
    private float accZ;

    // 状態管理
    // 1：自由に回転
    // 2：水中で固定
    // 3：つり上げ
    private int currentState = 1;
    private float state3StartTime = 0f;

    // 最後にESP32へ送信した状態
    private int lastSentState = -1;

    // 暴れ音の遅延再生用
    private bool strugglePending = false;
    private float struggleDelayTimer = 0f;
    private bool enteredState2ThisFrame = false;

    // デバッグ表示間隔
    private float debugInterval = 2.0f;
    private float lastDebugTime = 0f;

    // --------------------------------
    // 状態名を取得
    // --------------------------------
    string GetStateName(int state)
    {
        switch (state)
        {
            case 1:
                return "状態1：自由に回転";

            case 2:
                return "状態2：水中で固定";

            case 3:
                return "状態3：つり上げ（振動OFF）";

            default:
                return "不明な状態";
        }
    }

    // --------------------------------
    // 状態変更
    // --------------------------------
    void ChangeState(int newState)
    {
        if (currentState != newState)
        {
            int oldState = currentState;
            currentState = newState;

            // 状態2になったら振動開始待ち＆古いフラグをリセット
            if (newState == 2)
            {
                lock (dataLock)
                {
                    vibrationStarted = false;
                    vibrationAudioPending = false;
                }
                enteredState2ThisFrame = true;
            }

            // 状態3に入った時刻を記録（すぐ状態1へ戻る誤判定防止）
            if (newState == 3)
            {
                state3StartTime = Time.time;
            }

            Debug.Log(
                "\n========== 状態変化 ==========\n" +
                GetStateName(oldState) +
                "\n       ↓\n" +
                GetStateName(currentState) +
                "\n=============================="
            );

            // 状態1（自由）→ 状態2（水中）の瞬間にルアー着水音を鳴らす
            if (oldState == 1 && newState == 2)
            {
                PlaySplashSound();
            }

            // 暴れ音の制御
            if (newState == 2)
            {
                if (!syncStruggleWithVibration)
                {
                    BeginStruggleSound();
                }
            }
            else if (oldState == 2)
            {
                StopStruggleSound();
            }

            // 状態2（水中）→ 状態3（つり上げ）の瞬間に釣り演出を開始
            if (oldState == 2 && newState == 3 && fishingManager != null)
            {
                fishingManager.TryCatch();
            }
        }
    }

    // --------------------------------
    // ESP32へ状態番号を送信
    // --------------------------------
    void SendState(int state)
    {
        if (serial == null || !serial.IsOpen)
            return;

        if (lastSentState != state)
        {
            try
            {
                serial.WriteLine(state.ToString());

                lastSentState = state;

                Debug.Log(
                    "[ESP32送信] 状態番号：" + state +
                    " / " + GetStateName(state)
                );

                if (state == 2)
                {
                    Debug.Log("★ 振動開始指示を送信");
                }
                else
                {
                    Debug.Log("振動停止指示を送信");
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError(
                    "[ESP32送信エラー] " + e.Message
                );
            }
        }
    }

    // --------------------------------
    // ルアー着水音を再生
    // --------------------------------
    void PlaySplashSound()
    {
        if (audioSource != null && splashSound != null)
        {
            audioSource.PlayOneShot(splashSound, splashVolume);
        }
    }

    // --------------------------------
    // 水面で暴れる音（バシャバシャ）の開始・停止
    // --------------------------------
    void BeginStruggleSound()
    {
        struggleDelayTimer = 0f;

        if (struggleStartDelay <= 0f)
        {
            strugglePending = false;
            PlayStruggleSoundNow();
        }
        else
        {
            strugglePending = true;
        }
    }

    void PlayStruggleSoundNow()
    {
        if (struggleAudioSource == null || struggleSound == null)
            return;

        struggleAudioSource.clip = struggleSound;
        struggleAudioSource.volume = struggleVolume;
        struggleAudioSource.loop = struggleLoop;
        struggleAudioSource.Play();
    }

    void StopStruggleSound()
    {
        strugglePending = false;
        struggleDelayTimer = 0f;

        if (struggleAudioSource != null && struggleAudioSource.isPlaying)
        {
            struggleAudioSource.Stop();
        }
    }

    // --------------------------------
    // 初期設定
    // --------------------------------
    void Start()
    {
        if (fishingManager == null)
        {
            fishingManager = FindObjectOfType<FishingManager>();
        }

        // 着水音用と暴れ音用で別々の Audio Source が自動割り当てされるようにする
        AudioSource[] sources = GetComponents<AudioSource>();
        if (audioSource == null)
        {
            foreach (AudioSource src in sources)
            {
                if (src != struggleAudioSource)
                {
                    audioSource = src;
                    break;
                }
            }
        }
        if (struggleAudioSource == null)
        {
            foreach (AudioSource src in sources)
            {
                if (src != audioSource)
                {
                    struggleAudioSource = src;
                    break;
                }
            }
        }

        if (targetObject != null)
        {
            initialRotation = targetObject.localRotation;
            targetRotation = initialRotation;
        }

        try
        {
            serial = new SerialPort(portName, baudRate);
            serial.ReadTimeout = 100;
            serial.WriteTimeout = 100;
            serial.NewLine = "\n";
            serial.Open();

            running = true;

            receiveThread = new Thread(ReceiveData);
            receiveThread.IsBackground = true;
            receiveThread.Start();

            Debug.Log("Arduino Connected");
            Debug.Log(GetStateName(currentState));

            // 初期状態をESP32へ送信
            SendState(currentState);
        }
        catch (System.Exception e)
        {
            Debug.LogError(
                "Arduino接続エラー：" + e.Message
            );
        }
    }

    // --------------------------------
    // Arduinoからデータ受信
    // --------------------------------
    void ReceiveData()
    {
        while (running && serial != null && serial.IsOpen)
        {
            try
            {
                string raw = serial.ReadLine();
                if (string.IsNullOrEmpty(raw))
                    continue;

                string data = raw.Trim();

                lock (dataLock)
                {
                    if (data == "VIBRATION_STARTED")
                    {
                        vibrationStarted = true;
                        vibrationAudioPending = true;
                    }
                    else if (data == "CAUGHT")
                    {
                        caughtSignal = true;
                    }
                    else if (data.StartsWith("X:"))
                    {
                        latestData = data;
                    }
                }
            }
            catch (System.TimeoutException) { }
            catch
            {
                break;
            }
        }
    }

    // --------------------------------
    // Unityメイン処理
    // --------------------------------
    void Update()
    {
        string data = null;
        bool gotCaught = false;
        bool gotVibrationAudio = false;

        // 最新データと受信フラグをまとめて取得
        lock (dataLock)
        {
            if (latestData != null)
            {
                data = latestData;
                latestData = null;
            }
            if (caughtSignal)
            {
                gotCaught = true;
                caughtSignal = false;
            }
            if (vibrationAudioPending)
            {
                gotVibrationAudio = true;
                vibrationAudioPending = false;
            }
        }

        enteredState2ThisFrame = false;

        // 最新データだけ解析
        if (data != null)
        {
            ParseData(data);
        }

        // 魚が釣れた信号を受信した場合
        if (gotCaught)
        {
            Debug.Log("★ 魚が釣れました！");

            ChangeState(3);
            SendState(3);
        }

        // VIBRATION_STARTED を受け取ったら暴れ音を開始（状態2のときのみ）
        if (gotVibrationAudio && syncStruggleWithVibration && !enteredState2ThisFrame && currentState == 2)
        {
            BeginStruggleSound();
        }

        // 遅延再生タイマー
        if (strugglePending)
        {
            if (currentState == 2)
            {
                struggleDelayTimer += Time.deltaTime;
                if (struggleDelayTimer >= struggleStartDelay)
                {
                    strugglePending = false;
                    PlayStruggleSoundNow();
                }
            }
            else
            {
                strugglePending = false;
            }
        }

        // キーボードで着水音を確認する用（不要なら Inspector でオフ）
        if (allowSplashTestKey && Input.GetKeyDown(splashTestKey))
        {
            PlaySplashSound();
        }

        // キーボードで暴れ音を確認する用（Vキーで再生／停止を切り替え）
        if (allowStruggleTestKey && Input.GetKeyDown(struggleTestKey))
        {
            if (strugglePending || (struggleAudioSource != null && struggleAudioSource.isPlaying))
            {
                StopStruggleSound();
            }
            else
            {
                strugglePending = false;
                PlayStruggleSoundNow();
            }
        }

        // 状態2以外では回転
        if (currentState != 2 && targetObject != null)
        {
            targetObject.localRotation = Quaternion.Slerp(
                targetObject.localRotation,
                targetRotation,
                Time.deltaTime * smoothSpeed
            );
        }
    }

    // --------------------------------
    // 加速度データ解析
    // --------------------------------
    void ParseData(string data)
    {
        if (!data.StartsWith("X:"))
            return;

        string[] values = data.Split(
            new char[] { ' ', '\t' },
            System.StringSplitOptions.RemoveEmptyEntries
        );

        if (values.Length < 6)
            return;

        float x = 0f;
        float y = 0f;
        float z = 0f;

        bool valid =
            float.TryParse(
                values[1],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out x
            ) &&
            float.TryParse(
                values[3],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out y
            ) &&
            float.TryParse(
                values[5],
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out z
            );

        if (!valid)
            return;

        accX = x;
        accY = y;
        accZ = z;

        bool vibStartedNow;
        lock (dataLock)
        {
            vibStartedNow = vibrationStarted;
        }

        // ----------------------------
        // 状態1：自由に回転
        // ----------------------------
        if (currentState == 1)
        {
            if (targetObject != null)
            {
                float angleX = targetObject.localEulerAngles.x;
                if (70.0f < angleX && angleX < 85.0f)
                {
                    ChangeState(2);
                }
            }
        }
        // ----------------------------
        // 状態2：水中で固定
        // ----------------------------
        else if (currentState == 2)
        {
            if (accX >= 0.5f && vibStartedNow)
            {
                Debug.Log(
                    "★ 魚が釣れました！\n" +
                    "振り上げ時の加速度 X=" + accX.ToString("F2") +
                    " Y=" + accY.ToString("F2") +
                    " Z=" + accZ.ToString("F2")
                );

                ChangeState(3);
            }
        }
        // ----------------------------
        // 状態3：つり上げ
        // ----------------------------
        else if (currentState == 3)
        {
            if (Time.time - state3StartTime >= state3Cooldown && accX <= 0.5f)
            {
                ChangeState(1);
            }
        }

        // 状態変化時にESP32へ送信
        SendState(currentState);

        // ----------------------------
        // 回転角度の計算
        // ----------------------------
        if (currentState != 2)
        {
            float pitch = Mathf.Atan2(
                -accX,
                Mathf.Sqrt(
                    accY * accY + accZ * accZ
                )
            ) * Mathf.Rad2Deg;

            float roll = Mathf.Atan2(
                -accY,
                accZ
            ) * Mathf.Rad2Deg;

            targetRotation = initialRotation *
                Quaternion.Euler(
                    pitch * rotationMultiplier,
                    0,
                    roll * rotationMultiplier
                );
        }

        // ----------------------------
        // 2秒に1回デバッグ表示
        // ----------------------------
        if (Time.time - lastDebugTime >= debugInterval)
        {
            if (targetObject != null)
            {
                Vector3 angles = targetObject.localEulerAngles;

                Debug.Log(
                    "現在の状態：" + GetStateName(currentState) + "\n" +
                    "加速度 X: " + x.ToString("F2") +
                    " Y: " + y.ToString("F2") +
                    " Z: " + z.ToString("F2") +

                    "\n\n[Unity物体の回転角度]\n" +
                    "X軸: " + angles.x.ToString("F2") + "°\n" +
                    "Y軸: " + angles.y.ToString("F2") + "°\n" +
                    "Z軸: " + angles.z.ToString("F2") + "°\n"
                );
            }

            lastDebugTime = Time.time;
        }
    }

    // --------------------------------
    // 終了時に通信停止
    // --------------------------------
    void OnDestroy()
    {
        serial.WriteLine("1");
        serial.BaseStream.Flush();
        running = false;

        if (receiveThread != null && receiveThread.IsAlive)
        {
            receiveThread.Join(500);
        }

        if (serial != null)
        {
            try
            {
                if (serial.IsOpen)
                    serial.Close();

                serial.Dispose();
            }
            catch (System.Exception e)
            {
                Debug.LogWarning(e.Message);
            }
            finally
            {
                serial = null;
            }
        }

        Debug.Log("Arduino Disconnected");
    }
}