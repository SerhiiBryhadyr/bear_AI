using UnityEngine;

// =====================================================================
// RoadSurface (31.12) - a piece of the road made as a mesh wears the shader of the terrain.
// Some numbers of that shader (colour and bump of a layer) are given by the Terrain itself and
// are not kept in a material: without them the ground is black. Here they are given by hand.
// =====================================================================
[ExecuteAlways]
[RequireComponent(typeof(MeshRenderer))]
public class RoadSurface : MonoBehaviour
{
    [Tooltip("Up to four layers of the terrain, in the order of the channels of the paint picture")]
    public TerrainLayer[] layers;

    private void OnEnable() => Apply();

    private void OnValidate() => Apply();

    public void Apply()
    {
        if (layers == null || layers.Length == 0)
            return;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetFloat("_NumLayersCount", layers.Length);
        for (int i = 0; i < layers.Length && i < 4; i++)
        {
            if (layers[i] == null)
                continue;
            block.SetVector("_DiffuseRemapScale" + i, layers[i].diffuseRemapMax - layers[i].diffuseRemapMin);
            block.SetVector("_MaskMapRemapOffset" + i, layers[i].maskMapRemapMin);
            block.SetVector("_MaskMapRemapScale" + i, layers[i].maskMapRemapMax - layers[i].maskMapRemapMin);
            block.SetFloat("_NormalScale" + i, layers[i].normalScale);
            block.SetFloat("_LayerHasMask" + i, 0f);
        }
        GetComponent<MeshRenderer>().SetPropertyBlock(block);
    }
}
