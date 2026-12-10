#if URP_SHADOW_CACHING
using System;
using System.Collections.Generic;
using Unity.Profiling;

namespace UnityEngine.Rendering.Universal
{
    internal struct ShadowMapCacheTrackedLight
    {
        public Light light;
        public UniversalAdditionalLightData lightData;
        public EntityId lightId;
        public LightType type;
        public bool castsRealtimeShadows;
        public int requestedResolution;
        public int sliceCount;
        public Hash128 lightVolumeHash;
        public Hash128 shadowSettingsHash;
        public int cullingMask;
        public bool useShadowMatrixOverride;
    }

    internal sealed class ShadowMapCacheLightTracker : IDisposable
    {
        struct KnownLightData
        {
            public UniversalAdditionalLightData lightData;
            public EntityId lightDataId;
            public EntityId lightId;
            public int settingsVersion;
        }

        internal const int k_IdleFramesBeforeSourceRelease = 32;
        internal const string k_NoDispatcherMessage = "ShadowMapCacheLightTracker could not create an ObjectDispatcher because every dispatcher is in use. It finds shadow-cached lights by scanning the scene every frame instead.";
        const int k_ScanUpdatesBeforeDispatcherRetry = 32;
        const string k_SnapshotMismatchMessage = "ShadowMapCacheLightTracker holds a snapshot that does not match the light. A light input changed without a change the tracker sees.";
        const string k_MembershipMismatchMessage = "ShadowMapCacheLightTracker does not track the lights that use cached shadows. A light changed without a change the tracker sees.";
        static readonly ProfilerMarker k_UpdateMarker = new("ShadowMapCacheLightTracker.Update");

        readonly ShadowMapCacheLightChangeSet m_Changes = new();
        readonly List<ShadowMapCacheTrackedLight> m_Lights = new();
        readonly Dictionary<EntityId, int> m_LightIndexById = new();
        readonly List<KnownLightData> m_KnownLightData = new();
        readonly Dictionary<EntityId, int> m_KnownLightDataIndexById = new();
        readonly HashSet<EntityId> m_DirtyLights = new();
        readonly List<EntityId> m_DirtyLightOrder = new();
        static readonly Func<ShadowMapCacheLightChangeSource> k_CreateChangeSource = () => new ShadowMapCacheLightChangeSource();

        readonly Func<ShadowMapCacheLightChangeSource> m_CreateChangeSource;
        readonly Func<Light, bool> m_IncludesLight;
        ShadowMapCacheLightChangeSource m_Source;
        bool m_ScansScene;
        int m_ScanUpdateCount;
        int m_LastUpdateFrame;
        bool m_HasRemovedLights;
        bool m_HasForgottenLightData;
        Hash128 m_PipelineSettingsKey;
        bool m_HasPipelineSettingsKey;

        internal ShadowMapCacheLightTracker()
            : this(k_CreateChangeSource)
        {
        }

        internal ShadowMapCacheLightTracker(Func<ShadowMapCacheLightChangeSource> createChangeSource)
            : this(createChangeSource, null)
        {
        }

        internal ShadowMapCacheLightTracker(Func<ShadowMapCacheLightChangeSource> createChangeSource, Func<Light, bool> includesLight)
        {
            m_CreateChangeSource = createChangeSource;
            m_IncludesLight = includesLight;
        }

        internal IReadOnlyList<ShadowMapCacheTrackedLight> lights => m_Lights;
        internal bool validateSnapshots { get; set; }
        internal int snapshotRebuildCount { get; private set; }
        internal int knownLightDataCount => m_KnownLightData.Count;
        internal bool hasChangeSource => m_Source != null;
        internal bool isDisposed { get; private set; }

        internal void Update(UniversalRenderPipelineAsset asset)
        {
            if (isDisposed)
                return;
            using (k_UpdateMarker.Auto())
            {
                m_LastUpdateFrame = Time.frameCount;
                CollectChanges();
                Apply(m_Changes, asset);
            }
        }

        internal void ReleaseSourceIfIdle(int frameIndex)
        {
            if (frameIndex < m_LastUpdateFrame)
                m_LastUpdateFrame = frameIndex;
            if (m_Source == null || frameIndex - m_LastUpdateFrame <= k_IdleFramesBeforeSourceRelease)
                return;
            m_Source.Dispose();
            m_Source = null;
            ForgetEveryLight();
        }

        void CollectChanges()
        {
            if (m_Source == null && (!m_ScansScene || ++m_ScanUpdateCount > k_ScanUpdatesBeforeDispatcherRetry))
                RequestChangeSource();

            if (m_Source != null)
                m_Source.Collect(m_Changes);
            else
                CollectEveryLight(m_Changes);
        }

        void RequestChangeSource()
        {
            m_Source = m_CreateChangeSource();
            if (m_Source.isValid)
            {
                m_ScansScene = false;
                return;
            }
            m_Source.Dispose();
            m_Source = null;
            if (!m_ScansScene)
                Debug.LogError(k_NoDispatcherMessage);
            m_ScansScene = true;
            m_ScanUpdateCount = 0;
        }

        void CollectEveryLight(ShadowMapCacheLightChangeSet changes)
        {
            changes.Clear();
            foreach (var light in Object.FindObjectsByType<Light>())
                changes.changedLights.Add(light.GetEntityId());
            foreach (var tracked in m_Lights)
            {
                if (tracked.light == null)
                    changes.destroyedLights.Add(tracked.lightId);
                else
                    changes.changedLights.Add(tracked.lightId);
            }
            foreach (var known in m_KnownLightData)
            {
                if (known.lightData == null)
                    changes.destroyedLightData.Add(known.lightDataId);
            }
            changes.changedLights.Sort();
        }

        internal void Apply(ShadowMapCacheLightChangeSet changes, UniversalRenderPipelineAsset asset)
        {
            if (isDisposed)
                return;
            foreach (var lightId in changes.destroyedLights)
                RemoveLight(lightId);
            foreach (var lightDataId in changes.destroyedLightData)
                ForgetLightData(lightDataId);
            CompactRemovedEntries();
            foreach (var lightId in changes.changedLights)
                MarkDirty(lightId);
            foreach (var lightDataId in changes.changedLightData)
                MarkLightOfLightDataDirty(lightDataId);
            foreach (var lightId in changes.movedLights)
            {
                if (m_LightIndexById.ContainsKey(lightId))
                    MarkDirty(lightId);
            }
            MarkLightsWithNewSettingsDirty();
            MarkEveryLightDirtyIfPipelineSettingsChanged(asset);

            foreach (var lightId in m_DirtyLightOrder)
                Refresh(lightId, asset);
            m_DirtyLights.Clear();
            m_DirtyLightOrder.Clear();
            CompactRemovedEntries();

            if (validateSnapshots)
                ValidateSnapshots(asset);
        }

        internal bool HasMainLightCacheableLight()
        {
            for (int i = 0; i < m_Lights.Count; ++i)
            {
                if (IsMainLightCacheable(m_Lights[i]))
                    return true;
            }
            return false;
        }

        internal bool IsMainLightCacheable(EntityId lightId)
        {
            return m_LightIndexById.TryGetValue(lightId, out int index) && IsMainLightCacheable(m_Lights[index]);
        }

        static bool IsMainLightCacheable(in ShadowMapCacheTrackedLight light)
        {
            return light.castsRealtimeShadows && MainLightShadowMapCache.IsCacheable(light.type, light.useShadowMatrixOverride, light.lightData);
        }

        bool IsTracked(Light light, UniversalAdditionalLightData lightData)
        {
            return lightData.isActiveAndEnabled
                && lightData.usesCachedShadows
                && light.enabled
                && (m_IncludesLight == null || m_IncludesLight(light));
        }

        internal static ShadowMapCacheTrackedLight BuildSnapshot(Light light, UniversalAdditionalLightData lightData, UniversalRenderPipelineAsset asset)
        {
            LightType type = light.type;
            var snapshot = new ShadowMapCacheTrackedLight
            {
                light = light,
                lightData = lightData,
                lightId = light.GetEntityId(),
                type = type,
                castsRealtimeShadows = ShadowMapCacheInputs.CastsRealtimeShadows(light),
                lightVolumeHash = AdditionalLightShadowMapCache.ComputeLightVolumeHash(light),
                cullingMask = light.cullingMask,
                useShadowMatrixOverride = light.useShadowMatrixOverride,
            };
            if (asset != null && (type == LightType.Spot || type == LightType.Point))
            {
                snapshot.sliceCount = ShadowUtils.GetPunctualLightShadowSlicesCount(type);
                snapshot.requestedResolution = UniversalRenderPipeline.GetAdditionalLightShadowResolution(light, lightData, asset);
                snapshot.shadowSettingsHash = ShadowMapCacheInputs.ComputeShadowSettingsHash(light, lightData, asset, asset.supportsSoftShadows);
            }
            return snapshot;
        }

        void MarkLightOfLightDataDirty(EntityId lightDataId)
        {
            if (Resources.EntityIdToObject(lightDataId) is not UniversalAdditionalLightData lightData || lightData == null)
                return;
            Light light = lightData.light;
            if (light == null)
                return;
            EntityId lightId = light.GetEntityId();
            RememberLightData(lightData, lightDataId, lightId);
            MarkDirty(lightId);
        }

        void MarkLightsWithNewSettingsDirty()
        {
            for (int i = 0; i < m_KnownLightData.Count; ++i)
            {
                KnownLightData known = m_KnownLightData[i];
                int settingsVersion = known.lightData.shadowCacheSettingsVersion;
                if (settingsVersion == known.settingsVersion)
                    continue;
                known.settingsVersion = settingsVersion;
                m_KnownLightData[i] = known;
                MarkDirty(known.lightId);
            }
        }

        void MarkEveryLightDirtyIfPipelineSettingsChanged(UniversalRenderPipelineAsset asset)
        {
            Hash128 pipelineSettingsKey = ShadowMapCacheInputs.ComputePipelineSettingsKey(asset);
            if (m_HasPipelineSettingsKey && pipelineSettingsKey == m_PipelineSettingsKey)
                return;
            m_PipelineSettingsKey = pipelineSettingsKey;
            m_HasPipelineSettingsKey = true;
            for (int i = 0; i < m_Lights.Count; ++i)
                MarkDirty(m_Lights[i].lightId);
        }

        void MarkDirty(EntityId lightId)
        {
            if (m_DirtyLights.Add(lightId))
                m_DirtyLightOrder.Add(lightId);
        }

        void Refresh(EntityId lightId, UniversalRenderPipelineAsset asset)
        {
            var light = Resources.EntityIdToObject(lightId) as Light;
            if (light == null || !light.TryGetComponent(out UniversalAdditionalLightData lightData))
            {
                RemoveLight(lightId);
                return;
            }
            RememberLightData(lightData, lightData.GetEntityId(), lightId);
            if (!IsTracked(light, lightData))
            {
                RemoveLight(lightId);
                return;
            }

            ShadowMapCacheTrackedLight snapshot = BuildSnapshot(light, lightData, asset);
            ++snapshotRebuildCount;
            if (m_LightIndexById.TryGetValue(lightId, out int index))
                m_Lights[index] = snapshot;
            else
            {
                m_LightIndexById.Add(lightId, m_Lights.Count);
                m_Lights.Add(snapshot);
            }
        }

        void RememberLightData(UniversalAdditionalLightData lightData, EntityId lightDataId, EntityId lightId)
        {
            var known = new KnownLightData
            {
                lightData = lightData,
                lightDataId = lightDataId,
                lightId = lightId,
                settingsVersion = lightData.shadowCacheSettingsVersion,
            };
            if (m_KnownLightDataIndexById.TryGetValue(lightDataId, out int index))
                m_KnownLightData[index] = known;
            else
            {
                m_KnownLightDataIndexById.Add(lightDataId, m_KnownLightData.Count);
                m_KnownLightData.Add(known);
            }
        }

        void ForgetLightData(EntityId lightDataId)
        {
            if (!m_KnownLightDataIndexById.TryGetValue(lightDataId, out int index))
                return;
            m_KnownLightDataIndexById.Remove(lightDataId);
            m_HasForgottenLightData = true;
            RemoveLight(m_KnownLightData[index].lightId);
        }

        void RemoveLight(EntityId lightId)
        {
            if (m_LightIndexById.Remove(lightId))
                m_HasRemovedLights = true;
        }

        void CompactRemovedEntries()
        {
            if (m_HasRemovedLights)
            {
                m_HasRemovedLights = false;
                int kept = 0;
                for (int i = 0; i < m_Lights.Count; ++i)
                {
                    ShadowMapCacheTrackedLight tracked = m_Lights[i];
                    if (!m_LightIndexById.TryGetValue(tracked.lightId, out int index) || index != i)
                        continue;
                    m_Lights[kept] = tracked;
                    m_LightIndexById[tracked.lightId] = kept;
                    ++kept;
                }
                m_Lights.RemoveRange(kept, m_Lights.Count - kept);
            }

            if (m_HasForgottenLightData)
            {
                m_HasForgottenLightData = false;
                int kept = 0;
                for (int i = 0; i < m_KnownLightData.Count; ++i)
                {
                    KnownLightData known = m_KnownLightData[i];
                    if (!m_KnownLightDataIndexById.TryGetValue(known.lightDataId, out int index) || index != i)
                        continue;
                    m_KnownLightData[kept] = known;
                    m_KnownLightDataIndexById[known.lightDataId] = kept;
                    ++kept;
                }
                m_KnownLightData.RemoveRange(kept, m_KnownLightData.Count - kept);
            }
        }

        void ValidateSnapshots(UniversalRenderPipelineAsset asset)
        {
            foreach (var tracked in m_Lights)
            {
                if (tracked.light == null || tracked.lightData == null || !IsTracked(tracked.light, tracked.lightData))
                {
                    Debug.LogError(k_MembershipMismatchMessage + " Light: " + tracked.lightId);
                    continue;
                }
                if (!MatchesTheLiveLight(tracked, asset))
                    Debug.LogError(k_SnapshotMismatchMessage + " Light: " + tracked.light.name);
            }

            foreach (var lightData in Object.FindObjectsByType<UniversalAdditionalLightData>())
            {
                Light light = lightData.light;
                if (light != null && IsTracked(light, lightData) && !m_LightIndexById.ContainsKey(light.GetEntityId()))
                    Debug.LogError(k_MembershipMismatchMessage + " Light: " + light.name);
            }
        }

        static bool MatchesTheLiveLight(in ShadowMapCacheTrackedLight tracked, UniversalRenderPipelineAsset asset)
        {
            if (IsMainLightCacheable(tracked) != MainLightShadowMapCache.IsCacheable(tracked.lightData))
                return false;
            if (asset == null)
                return true;

            bool snapshotIsInput = AdditionalLightShadowMapCache.TryBuildLightInput(tracked, asset, asset.supportsSoftShadows, out ShadowMapCacheLight fromSnapshot);
            bool liveLightIsInput = AdditionalLightShadowMapCache.TryBuildLightInput(tracked.lightData, asset, asset.supportsSoftShadows, out ShadowMapCacheLight fromLiveLight);
            return snapshotIsInput == liveLightIsInput
                && fromSnapshot.lightId == fromLiveLight.lightId
                && fromSnapshot.sliceCount == fromLiveLight.sliceCount
                && fromSnapshot.resolution == fromLiveLight.resolution
                && fromSnapshot.lightVolumeHash == fromLiveLight.lightVolumeHash
                && fromSnapshot.shadowSettingsHash == fromLiveLight.shadowSettingsHash
                && fromSnapshot.cullingMask == fromLiveLight.cullingMask;
        }

        void ForgetEveryLight()
        {
            m_Lights.Clear();
            m_LightIndexById.Clear();
            m_KnownLightData.Clear();
            m_KnownLightDataIndexById.Clear();
            m_HasRemovedLights = false;
            m_HasForgottenLightData = false;
            m_HasPipelineSettingsKey = false;
        }

        public void Dispose()
        {
            m_Source?.Dispose();
            m_Source = null;
            ForgetEveryLight();
            isDisposed = true;
        }
    }
}
#endif
