#if SURFACE_CACHE_SUPPORTED || UNITY_EDITOR

using System;
using System.Collections.Generic;
using Unity.Collections;
using ObjectDispatcher = UnityEngine.InternalBridge.ObjectDispatcher;
using TypeDispatchData = UnityEngine.InternalBridge.TypeDispatchData;
using TransformDispatchData = UnityEngine.InternalBridge.TransformDispatchData;

namespace UnityEngine.Rendering.Universal
{
    sealed class ObjectDispatcherChangeSource : IDisposable
    {
        readonly ObjectDispatcher _dispatcher = new();
        readonly SurfaceCacheWorldChangeSet _changeSet = new();
        readonly List<Object> _meshRendererChanges = new();
        readonly List<Object> _lightTransformChanges = new();
        readonly List<Object> _lightChanges = new();
        readonly List<Object> _materialChanges = new();
#if ENABLE_TERRAIN_MODULE
        readonly List<Object> _terrainTransformChanges = new();
        readonly List<Object> _terrainChanges = new();
        readonly List<Object> _terrainDataChanges = new();
#endif

        public ObjectDispatcherChangeSource()
        {
#if UNITY_EDITOR
            _dispatcher.maxDispatchHistoryFramesCount = int.MaxValue;
#endif
            _dispatcher.EnableTypeTracking<MeshRenderer>(ObjectDispatcher.TypeTrackingFlags.SceneObjects);
            _dispatcher.EnableTransformTracking<MeshRenderer>(ObjectDispatcher.TransformTrackingType.GlobalTRS);
            _dispatcher.EnableTypeTracking<Light>(ObjectDispatcher.TypeTrackingFlags.SceneObjects | ObjectDispatcher.TypeTrackingFlags.EditorOnlyObjects);
            _dispatcher.EnableTransformTracking<Light>(ObjectDispatcher.TransformTrackingType.GlobalTRS);
            _dispatcher.EnableTypeTracking<Material>(ObjectDispatcher.TypeTrackingFlags.SceneObjects | ObjectDispatcher.TypeTrackingFlags.Assets);
            _dispatcher.EnableTypeTracking<Mesh>(ObjectDispatcher.TypeTrackingFlags.SceneObjects | ObjectDispatcher.TypeTrackingFlags.Assets);
#if ENABLE_TERRAIN_MODULE
            _dispatcher.EnableTypeTracking<Terrain>(ObjectDispatcher.TypeTrackingFlags.SceneObjects);
            _dispatcher.EnableTransformTracking<Terrain>(ObjectDispatcher.TransformTrackingType.GlobalTRS);
            _dispatcher.EnableTypeTracking<TerrainData>(ObjectDispatcher.TypeTrackingFlags.SceneObjects | ObjectDispatcher.TypeTrackingFlags.Assets);
#endif
        }

        static readonly Unity.Profiling.ProfilerMarker k_CollectMarker = new("SurfaceCache.GameObjectChangeCollection");

        public ObjectDispatcherChangeSet CollectChanges()
        {
            using var _ = k_CollectMarker.Auto();

            // Scripting arrays would be allocated on every call, even when empty, so the objects are resolved into reused lists.
            var meshRendererTransforms = _dispatcher.GetTransformChangesAndClear<MeshRenderer>(ObjectDispatcher.TransformTrackingType.GlobalTRS, Allocator.Temp);
            var meshRendererTypeChanges = _dispatcher.GetTypeChangesAndClear<MeshRenderer>(Allocator.Temp, noScriptingArray: true);
            var lightTransforms = _dispatcher.GetTransformChangesAndClear<Light>(ObjectDispatcher.TransformTrackingType.GlobalTRS, Allocator.Temp);
            var lightTypeChanges = _dispatcher.GetTypeChangesAndClear<Light>(Allocator.Temp, noScriptingArray: true);
            var materialTypeChanges = _dispatcher.GetTypeChangesAndClear<Material>(Allocator.Temp, noScriptingArray: true);
            var meshTypeChanges = _dispatcher.GetTypeChangesAndClear<Mesh>(Allocator.Temp, noScriptingArray: true);
#if ENABLE_TERRAIN_MODULE
            var terrainTransforms = _dispatcher.GetTransformChangesAndClear<Terrain>(ObjectDispatcher.TransformTrackingType.GlobalTRS, Allocator.Temp);
            var terrainTypeChanges = _dispatcher.GetTypeChangesAndClear<Terrain>(Allocator.Temp, noScriptingArray: true);
            var terrainDataTypeChanges = _dispatcher.GetTypeChangesAndClear<TerrainData>(Allocator.Temp, noScriptingArray: true);
#endif

            Resources.EntityIdsToObjectList(meshRendererTypeChanges.changedID, _meshRendererChanges);
            Resources.EntityIdsToObjectList(lightTransforms.transformedID, _lightTransformChanges);
            Resources.EntityIdsToObjectList(lightTypeChanges.changedID, _lightChanges);
            Resources.EntityIdsToObjectList(materialTypeChanges.changedID, _materialChanges);
#if ENABLE_TERRAIN_MODULE
            Resources.EntityIdsToObjectList(terrainTransforms.transformedID, _terrainTransformChanges);
            Resources.EntityIdsToObjectList(terrainTypeChanges.changedID, _terrainChanges);
            Resources.EntityIdsToObjectList(terrainDataTypeChanges.changedID, _terrainDataChanges);
#endif

            _changeSet.MeshRendererTransformChangedIds = meshRendererTransforms.transformedID;
            _changeSet.MeshRendererTransformChangedLocalToWorlds = meshRendererTransforms.localToWorldMatrices;
            _changeSet.MeshRendererChangedList = _meshRendererChanges;
            _changeSet.MeshRendererDestroyedList = meshRendererTypeChanges.destroyedID;
            _changeSet.LightTransformChangedList = _lightTransformChanges;
            _changeSet.LightChangedList = _lightChanges;
            _changeSet.LightDestroyedList = lightTypeChanges.destroyedID;
            _changeSet.MaterialChangedList = _materialChanges;
            _changeSet.MeshDestroyedList = meshTypeChanges.destroyedID;
            _changeSet.EntityInstanceChangedList = default;
            _changeSet.EntityInstanceMaterialList = default;
            _changeSet.EntityInstanceMaterialOverrideList = default;
            _changeSet.EntityInstanceTransformChangedList = default;
            _changeSet.EntityInstanceDestroyedList = default;
#if ENABLE_TERRAIN_MODULE
            _changeSet.TerrainTransformChangedList = _terrainTransformChanges;
            _changeSet.TerrainChangedList = _terrainChanges;
            _changeSet.TerrainDestroyedList = terrainTypeChanges.destroyedID;
            _changeSet.TerrainDataChangedList = _terrainDataChanges;
#endif

            return new ObjectDispatcherChangeSet(
                _changeSet,
                meshRendererTransforms,
                meshRendererTypeChanges,
                lightTransforms,
                lightTypeChanges,
                materialTypeChanges,
                meshTypeChanges
#if ENABLE_TERRAIN_MODULE
                , terrainTransforms
                , terrainTypeChanges
                , terrainDataTypeChanges
#endif
            );
        }

        public void Dispose()
        {
            _dispatcher.Dispose();
        }
    }

    readonly struct ObjectDispatcherChangeSet : IDisposable
    {
        readonly TransformDispatchData _meshRendererTransforms;
        readonly TypeDispatchData _meshRendererTypeChanges;
        readonly TransformDispatchData _lightTransforms;
        readonly TypeDispatchData _lightTypeChanges;
        readonly TypeDispatchData _materialTypeChanges;
        readonly TypeDispatchData _meshTypeChanges;
#if ENABLE_TERRAIN_MODULE
        readonly TransformDispatchData _terrainTransforms;
        readonly TypeDispatchData _terrainTypeChanges;
        readonly TypeDispatchData _terrainDataTypeChanges;
#endif

        public SurfaceCacheWorldChangeSet WorldChangeSet { get; }

        internal ObjectDispatcherChangeSet(
            SurfaceCacheWorldChangeSet changeSet,
            TransformDispatchData meshRendererTransforms,
            TypeDispatchData meshRendererTypeChanges,
            TransformDispatchData lightTransforms,
            TypeDispatchData lightTypeChanges,
            TypeDispatchData materialTypeChanges,
            TypeDispatchData meshTypeChanges
#if ENABLE_TERRAIN_MODULE
            , TransformDispatchData terrainTransforms
            , TypeDispatchData terrainTypeChanges
            , TypeDispatchData terrainDataTypeChanges
#endif
        )
        {
            WorldChangeSet = changeSet;
            _meshRendererTransforms = meshRendererTransforms;
            _meshRendererTypeChanges = meshRendererTypeChanges;
            _lightTransforms = lightTransforms;
            _lightTypeChanges = lightTypeChanges;
            _materialTypeChanges = materialTypeChanges;
            _meshTypeChanges = meshTypeChanges;
#if ENABLE_TERRAIN_MODULE
            _terrainTransforms = terrainTransforms;
            _terrainTypeChanges = terrainTypeChanges;
            _terrainDataTypeChanges = terrainDataTypeChanges;
#endif
        }

        public void Dispose()
        {
            _meshRendererTransforms.Dispose();
            _meshRendererTypeChanges.Dispose();
            _lightTransforms.Dispose();
            _lightTypeChanges.Dispose();
            _materialTypeChanges.Dispose();
            _meshTypeChanges.Dispose();
#if ENABLE_TERRAIN_MODULE
            _terrainTransforms.Dispose();
            _terrainTypeChanges.Dispose();
            _terrainDataTypeChanges.Dispose();
#endif
        }
    }
}

#endif
