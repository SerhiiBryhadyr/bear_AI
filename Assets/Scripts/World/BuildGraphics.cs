using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// =====================================================================
// BuildGraphics — перемикачі графіки просто в білді (25.12, для замірів).
// ---------------------------------------------------------------------
//   R — Render Scale: у якій частці роздільності малюється гра
//       (0.7 → 1 → 0.85 → 0.7). Менше число — легше відеочипу, але
//       картинка м'якша. Екран і написи лишаються в повній роздільності.
//   V — VSync (на старті увімкнено): кадр чекає на екран, тому не
//       рветься при повороті.
//       Ціна: якщо FPS нижчий за 60, він може впасти до 30.
//
// Після натискання — напис на 3 с і рядок [Build] у лозі з годинником,
// щоб зіставити з рекордером FPS.
//
// У редакторі не працює: там зміна Render Scale записалась би в
// URP Asset назавжди. У білді вона живе лише до виходу з гри.
// =====================================================================
public class BuildGraphics : MonoBehaviour
{
    const KeyCode ScaleKey = KeyCode.R;
    const KeyCode VSyncKey = KeyCode.V;
    const float MessageSeconds = 3f;

    static readonly float[] Scales = { 0.7f, 1f, 0.85f };   // перше — стартове

    int scaleIndex;
    float messageUntil;
    string message = "";
    GUIStyle style;

    // ===== Старт: сам створює собі об'єкт, у сцену нічого не ставимо =====
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (Application.isEditor)
            return;

        var holder = new GameObject("BuildGraphics");
        DontDestroyOnLoad(holder);
        holder.AddComponent<BuildGraphics>();
    }

    void Start()
    {
        QualitySettings.vSyncCount = 1;             // 25.12: розриви зникли, FPS на тому ж місці не впав
        ApplyScale();
        Announce();
    }

    void Update()
    {
        if (Input.GetKeyDown(ScaleKey))
        {
            scaleIndex = (scaleIndex + 1) % Scales.Length;
            ApplyScale();
            Announce();
        }

        if (Input.GetKeyDown(VSyncKey))
        {
            QualitySettings.vSyncCount = QualitySettings.vSyncCount == 0 ? 1 : 0;
            Announce();
        }
    }

    // ===== Render Scale живе в налаштуваннях URP =====
    void ApplyScale()
    {
        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            urp.renderScale = Scales[scaleIndex];
        else
            Debug.LogWarning("[Build] no URP asset - render scale does nothing");
    }

    // ===== Напис на екрані + рядок у лог =====
    void Announce()
    {
        float scale = Scales[scaleIndex];
        message = "Render Scale " + scale.ToString("0.00", CultureInfo.InvariantCulture) +
                  " (" + Mathf.RoundToInt(Screen.width * scale) + "x" + Mathf.RoundToInt(Screen.height * scale) + ")" +
                  "   |   VSync " + (QualitySettings.vSyncCount > 0 ? "on" : "off");
        messageUntil = Time.unscaledTime + MessageSeconds;

        Debug.Log("[Build] " + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " | " + message);
    }

    void OnGUI()
    {
        if (Time.unscaledTime > messageUntil)
            return;

        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperCenter };
            style.normal.textColor = Color.white;
        }
        style.fontSize = Mathf.Max(16, Screen.height / 45);     // Retina: дрібний шрифт не прочитати

        GUI.Label(new Rect(0f, Screen.height * 0.08f, Screen.width, style.fontSize * 2f), message, style);
    }
}
