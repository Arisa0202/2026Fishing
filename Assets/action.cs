using System;
using System.Globalization;
using System.IO.Ports;
using System.Threading;
using UnityEngine;

public class action : MonoBehaviour
{
    [Header("シリアル通信設定")]
    public string portName = "COM6";
    public int baudRate = 115200;

    [Header("竿の回転設定")]
    public Transform targetObject;
    public float smoothSpeed = 10.0f;

    [Header("釣りシステム連携")]
    public FishingManager fishingManager;
    public float state3Cooldown = 1.0f;

    [Header("ルアー着水音の設定")]
    public AudioSource audioSource;
    public AudioClip splashSound;
    [Range(0f, 1f)]
    public float splashVolume = 1.0f;
    public bool allowSplashTestKey = true;     // キーボード確認用（本番ではオフ可）
    public KeyCode splashTestKey = KeyCode.C;  // 確認用キー（C = Cast）

    [Header("デバッグ設定")]
    public float debugInterval = 2.0f;

    private SerialPort serial;
    private Thread receiveThread;
    private volatile bool running = false;

    private readonly object dataLock = new object();
    private string latestData = null;

    private Quaternion initialRotation = Quaternion.identity;
    private Quaternion targetRotation = Quaternion.identity;

    private int currentState = 1;
    private int lastSentState = -1;
    private float state3StartTime = 0f;

    private float accX = 0f;
    private float accY = 0f;
    private float accZ = 0f;

    private float debugTimer = 0f;

    void Start()
    {
        if (fishingManager == null)
        {
            fishingManager = FindObjectOfType<FishingManager>();
        }

        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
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

            SendState(currentState);
        }
        catch (Exception e)
        {
            Debug.LogError("Arduino接続エラー：" + e.Message);
        }
    }

    void ReceiveData()
    {
        while (running && serial != null && serial.IsOpen)
        {
            try
            {
                string line = serial.ReadLine();
                if (!string.IsNullOrEmpty(line))
                {
                    lock (dataLock)
                    {
                        latestData = line;
                    }
                }
            }
            catch (TimeoutException)
            {
                // タイムアウト時はループを継続して終了フラグを確認する
            }
            catch (Exception)
            {
                // 切断・終了時の例外は無視して安全に抜ける
            }
        }
    }

    void Update()
    {
        string dataToParse = null;
        lock (dataLock)
        {
            if (!string.IsNullOrEmpty(latestData))
            {
                dataToParse = latestData;
                latestData = null;
            }
        }

        if (dataToParse != null)
        {
            ParseData(dataToParse);
        }

        // キーボードで着水音を確認する用（不要なら Inspector でオフ）
        if (allowSplashTestKey && Input.GetKeyDown(splashTestKey))
        {
            PlaySplashSound();
        }

        if (targetObject != null && currentState != 2)
        {
            targetObject.localRotation = Quaternion.Slerp(
                targetObject.localRotation,
                targetRotation,
                Time.deltaTime * smoothSpeed
            );
        }

        debugTimer += Time.deltaTime;
        if (debugTimer >= debugInterval)
        {
            debugTimer = 0f;
            Debug.Log($"X:{accX:F2} Y:{accY:F2} Z:{accZ:F2} | 状態: {GetStateName(currentState)}");
        }
    }

    void ParseData(string line)
    {
        line = line.Trim();
        if (!line.StartsWith("X:"))
        {
            return;
        }

        string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6)
        {
            return;
        }

        if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
            !float.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
            !float.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
        {
            return;
        }

        accX = x;
        accY = y;
        accZ = z;

        if (currentState == 1)
        {
            if (x < -1.0f && z < 0.4f)
            {
                ChangeState(2);
                accX = -2.0f;
                accZ = 0.2f;
            }
        }
        else if (currentState == 2)
        {
            if (x > -0.5f)
            {
                ChangeState(3);
            }
        }
        else if (currentState == 3)
        {
            if (Time.time - state3StartTime >= state3Cooldown && x <= 0.5f)
            {
                ChangeState(1);
            }
        }

        if (currentState != 2)
        {
            float pitch = Mathf.Atan2(-accX, Mathf.Sqrt(accY * accY + accZ * accZ)) * Mathf.Rad2Deg;
            float roll = Mathf.Atan2(accY, accZ) * Mathf.Rad2Deg;
            targetRotation = initialRotation * Quaternion.Euler(pitch, 0f, roll);
        }
    }

    void ChangeState(int newState)
    {
        if (currentState == newState)
        {
            return;
        }

        int oldState = currentState;
        currentState = newState;

        // 状態1（自由）から状態2（水中）に変わった瞬間にルアー着水音を鳴らす
        if (oldState == 1 && newState == 2)
        {
            PlaySplashSound();
        }

        // 状態2（水中）から状態3（つり上げ）に変わった瞬間に釣りを開始する
        if (oldState == 2 && newState == 3)
        {
            state3StartTime = Time.time;
            if (fishingManager != null)
            {
                fishingManager.TryCatch();
            }
        }

        SendState(newState);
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

    void SendState(int state)
    {
        if (lastSentState == state)
        {
            return;
        }

        if (serial != null && serial.IsOpen)
        {
            try
            {
                serial.WriteLine(state.ToString());
                lastSentState = state;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Arduino送信エラー：" + e.Message);
            }
        }
    }

    string GetStateName(int state)
    {
        switch (state)
        {
            case 1: return "自由に回転";
            case 2: return "水中で固定・振動ON";
            case 3: return "つり上げ・振動OFF";
            default: return "不明";
        }
    }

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
                {
                    serial.Close();
                }
            }
            catch (Exception)
            {
            }
            finally
            {
                serial.Dispose();
                serial = null;
            }
        }

        Debug.Log("Arduino Disconnected");
    }
}