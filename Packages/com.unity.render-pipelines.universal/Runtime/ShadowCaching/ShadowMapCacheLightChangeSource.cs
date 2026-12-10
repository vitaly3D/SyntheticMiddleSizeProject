#if URP_SHADOW_CACHING
using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Profiling;
using ObjectDispatcher = UnityEngine.InternalBridge.ObjectDispatcher;
using TransformDispatchData = UnityEngine.InternalBridge.TransformDispatchData;
using TypeDispatchData = UnityEngine.InternalBridge.TypeDispatchData;

namespace UnityEngine.Rendering.Universal
{
    internal sealed class ShadowMapCacheLightChangeSet
    {
        internal List<EntityId> changedLights { get; } = new();
        internal List<EntityId> destroyedLights { get; } = new();
        internal List<EntityId> changedLightData { get; } = new();
        internal List<EntityId> destroyedLightData { get; } = new();
        internal List<EntityId> movedLights { get; } = new();

        internal void Clear()
        {
            changedLights.Clear();
            destroyedLights.Clear();
            changedLightData.Clear();
            destroyedLightData.Clear();
            movedLights.Clear();
        }
    }

    internal sealed class ShadowMapCacheLightChangeSource : IDisposable
    {
        const ObjectDispatcher.TypeTrackingFlags k_TrackedObjects = ObjectDispatcher.TypeTrackingFlags.SceneObjects | ObjectDispatcher.TypeTrackingFlags.EditorOnlyObjects;
        static readonly ProfilerMarker k_CollectMarker = new("ShadowMapCacheLightChangeSource.Collect");

        readonly ObjectDispatcher m_Dispatcher;

        internal ShadowMapCacheLightChangeSource()
            : this(new ObjectDispatcher())
        {
        }

        ShadowMapCacheLightChangeSource(ObjectDispatcher dispatcher)
        {
            m_Dispatcher = dispatcher;
            if (m_Dispatcher == null || m_Dispatcher.maxDispatchHistoryFramesCount <= 0)
                return;
            isValid = true;
            m_Dispatcher.maxDispatchHistoryFramesCount = int.MaxValue;
            m_Dispatcher.EnableTypeTracking<Light>(k_TrackedObjects);
            m_Dispatcher.EnableTypeTracking<UniversalAdditionalLightData>(k_TrackedObjects);
            m_Dispatcher.EnableTransformTracking<Light>(ObjectDispatcher.TransformTrackingType.GlobalTRS);
        }

        internal bool isValid { get; }

        internal static ShadowMapCacheLightChangeSource CreateWithoutDispatcher()
        {
            return new ShadowMapCacheLightChangeSource(null);
        }

        internal void Collect(ShadowMapCacheLightChangeSet changes)
        {
            using (k_CollectMarker.Auto())
            {
                changes.Clear();
                if (!isValid)
                    return;
                using (TypeDispatchData lights = m_Dispatcher.GetTypeChangesAndClear<Light>(Allocator.Temp, sortByInstanceID: true, noScriptingArray: true))
                {
                    AddRange(changes.destroyedLights, lights.destroyedID);
                    AddRange(changes.changedLights, lights.changedID);
                }
                using (TypeDispatchData lightData = m_Dispatcher.GetTypeChangesAndClear<UniversalAdditionalLightData>(Allocator.Temp, sortByInstanceID: true, noScriptingArray: true))
                {
                    AddRange(changes.destroyedLightData, lightData.destroyedID);
                    AddRange(changes.changedLightData, lightData.changedID);
                }
                using (TransformDispatchData moved = m_Dispatcher.GetTransformChangesAndClear<Light>(ObjectDispatcher.TransformTrackingType.GlobalTRS, Allocator.Temp))
                {
                    AddRange(changes.movedLights, moved.transformedID);
                }
            }
        }

        static void AddRange(List<EntityId> destination, NativeArray<EntityId> ids)
        {
            for (int i = 0; i < ids.Length; ++i)
                destination.Add(ids[i]);
        }

        public void Dispose()
        {
            m_Dispatcher?.Dispose();
        }
    }
}
#endif
