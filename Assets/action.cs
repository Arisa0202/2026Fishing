using UnityEngine;
using System.IO.Ports;
using System.Threading;
using System.Globalization;

public class action : MonoBehaviour
{
    // Arduinoとのシリアル通信
    private SerialPort serial;

    // 受信スレッド
    private Thread receiveThread;
    private volatile bool running = false;

    // 最新データだけを保存
    private string latestData = null;
    private readonly object dataLock = new object();

    // Unityで傾ける物体（Main Camera ではなく竿などを入れる）
    public Transform targetObject;

    // FishingManager連携（空欄なら Start で自動検索）
    public FishingManager fishingManager;

    // 状態3に入ってから状態1へ戻るまでの最低待機時間（秒）
    [Min(0f)]
    public float state3Cooldown = 1.0f;
    private float state3StartTime = 0f;

    // 初期回転
    private Quaternion initialRotation;
    private Quaternion targetRotation;

    // 回転設定
    public float rotationMultiplier = 1.0f;
    public float smoothSpeed = 10.0f;

    // 加速度データ
    private float accX;
    private float accY;
    private float accZ;

    // 状態管理
    // 1：自由に回転
    // 2：水中で固定
    // 3：つり上げ
    private int currentState = 1;

    // 最後にESP32へ送信した状態
    private int lastSentState = -1;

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
                return "状態2：水中で固定（振動ON）";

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

            // 状態2（水中）から状態3（つり上げ）に変わった瞬間に釣る
            if (oldState == 2 && newState == 3)
            {
                state3StartTime = Time.time;

                if (fishingManager != null)
                {
                    fishingManager.TryCatch();
                }
                else
                {
                    Debug.LogWarning("action: fishingManager が設定されていません。");
                }
            }

            Debug.Log(
                "\n========== 状態変化 ==========\n" +
                GetStateName(oldState) +
                "\n       ↓\n" +
                GetStateName(currentState) +
                "\n=============================="
            );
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
    // 初期設定
    // --------------------------------
    void Start()
    {
        if (fishingManager == null)
        {
            fishingManager = FindObjectOfType<FishingManager>();
        }

        if (targetObject != null)
        {
            initialRotation = targetObject.localRotation;
            targetRotation = initialRotation;
        }

        try
        {
            serial = new SerialPort("COM6", 115200);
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
        while (running)
        {
            try
            {
                string data = serial.ReadLine();

                // 最新データだけを保存
                lock (dataLock)
                {
                    latestData = data.Trim();
                }
            }
            catch (System.TimeoutException)
            {
                // タイムアウトは無視
            }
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

        // 最新データを取得
        lock (dataLock)
        {
            if (latestData != null)
            {
                data = latestData;
                latestData = null;
            }
        }

        // 最新データだけ解析
        if (data != null)
        {
            ParseData(data);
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

        // ----------------------------
        // 状態1：自由に回転
        // ----------------------------
        if (currentState == 1)
        {
            if (x < -1.0f && z < 0.4f)
            {
                ChangeState(2);

                // 水中で固定
                accX = -2.0f;
                accZ = 0.2f;
            }
        }

        // ----------------------------
        // 状態2：水中で固定
        // ----------------------------
        else if (currentState == 2)
        {
            if (x > -0.5f)
            {
                ChangeState(3);
            }
        }

        // ----------------------------
        // 状態3：つり上げ
        // ----------------------------
        else if (currentState == 3)
        {
            // しきい値の重なりですぐ状態1へ戻るのを防ぐため、一定時間たってから戻す
            if (Time.time - state3StartTime >= state3Cooldown && x <= 0.5f)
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
                accY,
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
            Debug.Log(
                "[センサー情報]\n" +
                "X: " + x.ToString("F2") +
                " Y: " + y.ToString("F2") +
                " Z: " + z.ToString("F2") +
                "\n現在の状態：" +
                GetStateName(currentState)
            );

            lastDebugTime = Time.time;
        }
    }

    // --------------------------------
    // 終了時に通信停止
    // --------------------------------
    void OnDestroy()
    {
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
        }

        Debug.Log("Arduino Disconnected");
    }
}