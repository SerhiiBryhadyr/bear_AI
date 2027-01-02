using System.Collections.Generic;
using UnityEngine;

// =====================================================================
// GroundOnePass — земля terrain з багатьма шарами малюється один раз,
// а не по разу на кожні 4 шари (FPS, 1.01.2027).
// ---------------------------------------------------------------------
// Навіщо: 28 шарів = 7 проходів по всій землі, і кожен рахує місяць і
// ліхтарик заново. Шейдер Bear/Terrain One Pass бере ті самі шари, ті
// самі картинки й карти малювання, але освітлює піксель один раз.
//
// Нічого не запікає: шари й карти беруться з самого terrain, тому
// малювати землю пензлем і міняти шари можна, як завжди.
//
// Знята галочка Use One Pass (або клавіша J у Play) — рівно старий
// матеріал: зручно стати на місце, натиснути J і порівняти вигляд і FPS.
// Ставити на Terrain.
// =====================================================================
[ExecuteAlways]
[RequireComponent(typeof(Terrain))]
public class GroundOnePass : MonoBehaviour
{
    private const int MostLayers = 32, MostBumps = 6, MostMasks = 4;       // ті самі числа, що в шейдері (його пише Map_Tools/plans/ground_one_pass.py)

    [Tooltip("Знято — старий матеріал землі, як було")]
    public bool useOnePass = true;
    [Tooltip("Клавіша в Play: увімкнути / вимкнути, щоб порівняти на тому самому місці")]
    public KeyCode toggleKey = KeyCode.J;
    [Tooltip("Матеріал із шейдером Bear/Terrain One Pass")]
    public Material onePass;
    [Tooltip("Старий матеріал землі: він повертається, коли галочку знято")]
    public Material usual;

    private Terrain land;
    private int seen;

    private void OnEnable() => Apply();

    private void OnDisable()
    {
        if (land != null && usual != null)
        {
            land.materialTemplate = usual;
            land.SetSplatMaterialPropertyBlock(null);
        }
    }

    private void OnValidate()
    {
        if (isActiveAndEnabled)
            Apply();
    }

    private void Update()
    {
        if (Application.isPlaying && Input.GetKeyDown(toggleKey))
        {
            useOnePass = !useOnePass;
            Apply();
            Debug.Log("[Ground] " + (useOnePass ? "one pass" : "the usual material") + " (" + toggleKey + ")");
        }
        else if (!Application.isPlaying && land != null && seen != Stamp())      // у редакторі додали шар або terrain перечитав карти
            Apply();
    }

    private int Stamp()
    {
        TerrainData d = land.terrainData;
        int s = d.terrainLayers.Length * 397 ^ d.alphamapTextureCount;
        foreach (Texture2D t in d.alphamapTextures)
            s = s * 31 ^ t.GetInstanceID();
        foreach (TerrainLayer l in d.terrainLayers)
            if (l != null)
                s = s * 31 ^ l.GetInstanceID() ^ l.tileSize.GetHashCode() ^ l.diffuseRemapMax.GetHashCode();
        return s;
    }

    public void Apply()
    {
        land = GetComponent<Terrain>();
        if (land == null || land.terrainData == null || onePass == null || usual == null)
            return;
        TerrainData d = land.terrainData;
        TerrainLayer[] layers = d.terrainLayers;
        seen = Stamp();
        if (!useOnePass || layers.Length > MostLayers)
        {
            if (useOnePass)
                Debug.LogWarning("[Ground] " + name + ": " + layers.Length + " layers, one pass takes " + MostLayers + " - the usual material stays");
            land.materialTemplate = usual;
            land.SetSplatMaterialPropertyBlock(null);
            return;
        }

        MaterialPropertyBlock block = new MaterialPropertyBlock();
        Vector4[] tiling = new Vector4[MostLayers], tint = new Vector4[MostLayers], info = new Vector4[MostLayers], low = new Vector4[MostLayers], high = new Vector4[MostLayers];
        List<Texture2D> bumps = new List<Texture2D>(), masks = new List<Texture2D>();
        for (int i = 0; i < layers.Length; i++)
        {
            TerrainLayer l = layers[i];
            if (l == null)
                continue;
            block.SetTexture("_A" + i, l.diffuseTexture != null ? l.diffuseTexture : Texture2D.grayTexture);
            tiling[i] = new Vector4(d.size.x / l.tileSize.x, d.size.z / l.tileSize.y, l.tileOffset.x / l.tileSize.x, l.tileOffset.y / l.tileSize.y);
            tint[i] = l.diffuseRemapMax - l.diffuseRemapMin;
            tint[i].w = l.metallic;
            info[i] = new Vector4(Number(bumps, l.normalMapTexture, MostBumps), Number(masks, l.maskMapTexture, MostMasks), l.normalScale, l.smoothness);
            low[i] = l.maskMapRemapMin;
            high[i] = l.maskMapRemapMax - l.maskMapRemapMin;
        }
        for (int i = 0; i < bumps.Count; i++)
            block.SetTexture("_N" + i, bumps[i]);
        for (int i = 0; i < masks.Count; i++)
            block.SetTexture("_M" + i, masks[i]);
        Texture2D[] paint = d.alphamapTextures;
        for (int i = 0; i < paint.Length; i++)
            block.SetTexture("_C" + i, paint[i]);
        block.SetVector("_C0_TexelSize", new Vector4(1f / paint[0].width, 1f / paint[0].height, paint[0].width, paint[0].height));
        block.SetFloat("_LayerCount", layers.Length);
        block.SetVectorArray("_LayerST", tiling);
        block.SetVectorArray("_LayerTint", tint);
        block.SetVectorArray("_LayerInfo", info);
        block.SetVectorArray("_LayerMaskMin", low);
        block.SetVectorArray("_LayerMaskMax", high);
        land.materialTemplate = onePass;
        land.SetSplatMaterialPropertyBlock(block);
    }

    // 0 — картинки немає, інакше її номер + 1; однакові картинки — один номер.
    private static float Number(List<Texture2D> list, Texture2D t, int most)
    {
        if (t == null)
            return 0f;
        int at = list.IndexOf(t);
        if (at < 0)
        {
            if (list.Count == most)
                return 0f;
            at = list.Count;
            list.Add(t);
        }
        return at + 1f;
    }
}
