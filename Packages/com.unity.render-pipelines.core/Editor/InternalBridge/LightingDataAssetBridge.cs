namespace UnityEditor.Rendering
{
    static class LightingDataAssetBridge
    {
        public static bool GetBakedOutputDividedByPI(LightingDataAsset lightingDataAsset)
            => lightingDataAsset.bakedOutputDividedByPI;
    }
}
