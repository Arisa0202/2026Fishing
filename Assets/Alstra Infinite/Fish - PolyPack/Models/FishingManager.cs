using System.Collections.Generic;
using UnityEngine;

public class FishingManager : MonoBehaviour
{
    [Header("次の釣りへの移行設定")]
    public bool allowSpaceKey = true;    // true: スペースキーでも釣れる（テスト用）
    public bool autoCatchNext = false;   // true: 画面外へ出たら自動で次の魚を釣る / false: 次の入力を待つ
    public KeyCode resetKey = KeyCode.R; // 手動リセットキー

    private FishCatch activeFish;
    private FishCatch lastCaughtFish;

    void Update()
    {
        // Rキーでいつでもリセット
        if (Input.GetKeyDown(resetKey))
        {
            ResetCaughtFish();
            return;
        }

        // 画面外へ抜け終わったら、待ち時間なしで即リセットして次の釣りへ移る
        if (activeFish != null)
        {
            if (activeFish.IsCaught)
            {
                lastCaughtFish = activeFish;
                ResetCaughtFish();

                if (autoCatchNext)
                {
                    CatchRandomFish(lastCaughtFish);
                }
            }
            else if (!activeFish.isActiveAndEnabled || activeFish.CanBeCaught)
            {
                activeFish = null;
            }
        }

        // スペースキー（テスト用）
        if (allowSpaceKey && Input.GetKeyDown(KeyCode.Space))
        {
            TryCatch();
        }
    }

    // スペースキーと竿の振りの両方から呼ぶ
    public void TryCatch()
    {
        // 注目中〜引き上げ中〜画面外へ退場中は二重起動を防ぐ
        if (activeFish != null && activeFish.IsCatching)
        {
            return;
        }

        CatchRandomFish(lastCaughtFish);
    }

    void CatchRandomFish(FishCatch excludeFish = null)
    {
        FishCatch[] allFish = FindObjectsOfType<FishCatch>();
        List<FishCatch> availableFish = new List<FishCatch>();

        foreach (FishCatch fish in allFish)
        {
            if (fish.isActiveAndEnabled && fish.IsCatching)
            {
                activeFish = fish;
                return;
            }

            if (fish.isActiveAndEnabled && fish.CanBeCaught)
            {
                availableFish.Add(fish);
            }
        }

        // 全員が釣られ済みなら自動でリセットして選び直す
        if (availableFish.Count == 0)
        {
            ResetCaughtFish();
            foreach (FishCatch fish in allFish)
            {
                if (fish.isActiveAndEnabled && fish.CanBeCaught)
                {
                    availableFish.Add(fish);
                }
            }
        }

        if (availableFish.Count == 0)
        {
            Debug.Log("釣れる魚がいません。");
            return;
        }

        // 2匹以上いるときは直前と同じ魚を避けて次を選ぶ
        if (excludeFish != null && availableFish.Count > 1)
        {
            availableFish.Remove(excludeFish);
        }

        int randomIndex = Random.Range(0, availableFish.Count);
        activeFish = availableFish[randomIndex];
        activeFish.StartCatch();
        Debug.Log(activeFish.name + " を釣り上げ開始！");
    }

    public void ResetCaughtFish()
    {
        FishCatch[] allFish = FindObjectsOfType<FishCatch>(true);
        foreach (FishCatch fish in allFish)
        {
            if (fish.IsCaught || fish.IsCatching)
            {
                fish.ResetFish();
            }
        }
        activeFish = null;
        Debug.Log("魚をリセットしました。");
    }
}