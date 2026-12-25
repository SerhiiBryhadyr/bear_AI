using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
// BearSceneLoader — у білді довантажує сцену з ведмедем (25.12).
// ---------------------------------------------------------------------
// Навіщо: Unity кладе в білд усі сцени зі списку Build Settings, але
// запускає лише першу (SampleScene). Решта чекає, поки код скаже
// «завантаж». У редакторі це робиш ти, коли відкриваєш BearAI через
// Open Scene Additive, тому там скрипт нічого не робить.
//
// На об'єкт вішати не треба: Unity сама викликає LoadBear() один раз,
// щойно завантажилась перша сцена.
// =====================================================================
public static class BearSceneLoader
{
    const string BearScene = "BearAI";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void LoadBear()
    {
        if (Application.isEditor)
            return;                                         // у редакторі сцени відкриті вручну

        if (SceneManager.GetSceneByName(BearScene).isLoaded)
            return;                                         // вже є — другого ведмедя не треба

        if (!Application.CanStreamedLevelBeLoaded(BearScene))
        {
            Debug.LogError("[Build] scene " + BearScene + " is not in Build Settings - the game runs without the bear");
            return;
        }

        SceneManager.sceneLoaded += Report;
        SceneManager.LoadScene(BearScene, LoadSceneMode.Additive);      // Additive = поруч із картою, а не замість неї
    }

    // Рядок у лог білда: сцена справді завантажилась
    static void Report(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != BearScene)
            return;

        SceneManager.sceneLoaded -= Report;
        Debug.Log("[Build] scene " + BearScene + " loaded, " + scene.rootCount + " root objects");
    }
}
