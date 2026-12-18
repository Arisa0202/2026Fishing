
using System.Collections.Generic;
using UnityEngine;

public class FishingManager : MonoBehaviour
{
    void Update()
    {
        if (Input.GetKeyDown(KeyCode.Space))
        {
            CatchRandomFish();
        }
    }

    void CatchRandomFish()
    {
        // シーン内のすべてのFishCatchを探す
        FishCatch[] allFish = FindObjectsOfType<FishCatch>();
        List<FishCatch> availableFish = new List<FishCatch>();

        // まだ釣られていない魚だけリストに入れる
        foreach (FishCatch fish in allFish)
        {
            if (fish.CanBeCaught)
            {
                availableFish.Add(fish);
            }
        }

        // 釣れる魚がいれば、ランダムで1匹だけ選んで釣り上げる
        if (availableFish.Count > 0)
        {
            int randomIndex = Random.Range(0, availableFish.Count);
            availableFish[randomIndex].StartCatch();
        }
    }
}