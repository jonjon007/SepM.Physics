using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Unity.Mathematics.FixedPoint;
using SepM.Serialization;
using SepM.Utils;
using Newtonsoft.Json;

namespace SepM.Physics {
    [Serializable]
    public class PhysWorld : Serial {
        public int Checksum => GetHashCode();
        
        [JsonProperty]
        [SerializeField]
        private uint currentPhysObjId = 0; //Incrementing PhysObject counter
        [JsonProperty]
        [SerializeField]
        private List<PhysObject> m_objects = new List<PhysObject>();
        private Dictionary<uint, PhysObject> m_objectsById = new Dictionary<uint, PhysObject>();
        private List<Solver> m_solvers = new List<Solver>();
        public List<PhysCollision> collisions = new List<PhysCollision>();
        [JsonProperty]
        public Dictionary<uint, GameObject> objectsMap = new Dictionary<uint, GameObject>();
        public CollisionMatrix collisionMatrix = new CollisionMatrix();

        public PhysObject GetPhysObjectById(uint instanceId){
            if (m_objectsById.TryGetValue(instanceId, out PhysObject p))
                return p;

            Debug.LogWarning($"Could not find PhysObject with instanceId: {instanceId}");
            return null;
        }

        public PhysObject GetPhysObjectByIndex(int i){
            if (i == -1)
                return null;
            if(m_objects.Count <= i)
                Debug.LogWarning($"Could not find PhysObject at index: {i}");

            return m_objects[i];
        }

        public int GetPhysObjectIndexById(uint instanceId){
            for(int i = 0; i < m_objects.Count; i++){
                PhysObject p = m_objects[i];
                if(p.InstanceId == instanceId){
                    return i;
                }
            }

            Debug.LogWarning($"Could not find PhysObject with instanceId: {instanceId}");
            return -1;
        }

        public PhysObject[] GetPhysObjectsOfLayers(long layers)
        {
            return m_objects.FindAll(o => o.Coll == null ? false : o.Coll.InLayers(layers)).ToArray();
        }

        // Scanning every scene object costs O(scene size), so it runs at most once per restore and only on a miss
        private GameObject FindGameObjectById(ulong instanceId, Dictionary<ulong, GameObject> known, ref Dictionary<ulong, GameObject> sceneIndex){
            if (known.TryGetValue(instanceId, out GameObject go))
                return go;
            if (sceneIndex == null) {
                GameObject[] all = GameObject.FindObjectsByType<GameObject>(FindObjectsSortMode.None);
                sceneIndex = new Dictionary<ulong, GameObject>(all.Length);
                for (int i = 0; i < all.Length; i++)
                    sceneIndex[EntityId.ToULong(all[i].GetEntityId())] = all[i];
            }
            if (sceneIndex.TryGetValue(instanceId, out go))
                return go;
            Debug.LogWarning($"Could not find an object or component in the scene with the ID: {instanceId}.");
            return null;
        }

        // By default, create Impulse and SmoothPosition solvers
        public PhysWorld() {
            AddSolver(new ImpulseSolver());
            AddSolver(new SmoothPositionSolver());
        }

        public void CleanUp(PhysObject p)
        {
            CleanUp(new PhysObject[] {p});
        }

        public void CleanUp(PhysObject[] p = null) {
            if(p == null){
                // Clear everything
                if (Application.isEditor) objectsMap.Values.ToList().ForEach(go => GameObject.DestroyImmediate(go));
                else objectsMap.Values.ToList().ForEach(go => GameObject.Destroy(go));

                objectsMap.Clear();
                m_objects.Clear();
                m_objectsById.Clear();
            }
            else if(p.Length > 0){
                // Objects added with AddObject have no GameObject, so removal can't be keyed on objectsMap
                var physObjectIds = new HashSet<uint>(p.Select(o => o.InstanceId));
                foreach (uint id in physObjectIds) {
                    if (objectsMap.TryGetValue(id, out GameObject go)) {
                        if (Application.isEditor) GameObject.DestroyImmediate(go);
                        else GameObject.Destroy(go);
                        objectsMap.Remove(id);
                    }
                    m_objectsById.Remove(id);
                }
                m_objects.RemoveAll(o => physObjectIds.Contains(o.InstanceId));
            }

            // No need to clear solvers
            // m_solvers.Clear();
        }

        public void AssignGameObject(GameObject gameObj, PhysObject physObj) {
            objectsMap[physObj.InstanceId] = gameObj;

            if (!m_objects.Contains(physObj)) {
                Debug.LogWarning($"m_objects missing PhysObject from objectsMap with ID of {physObj.InstanceId}! Creating a new one." +
                    $"\nIf you're seeing this, remember to add your new PhysObjects to the world after creating them");
                m_objects.Add(physObj);
                m_objectsById[physObj.InstanceId] = physObj;
            }
        }

        public Tuple<GameObject, PhysObject> CreateSphereObject(fp3 center, fp r, bool isDyn, bool isKin, fp3 g, PhysTransform parent = null) {
            return CreateSphereObject(center, r, isDyn, isKin, g, Constants.coll_layers.normal, parent);
        }

        public Tuple<GameObject, PhysObject> CreateSphereObject(fp3 center, fp r, bool isDyn, bool isKin, fp3 g, Constants.coll_layers l, PhysTransform parent = null) {
            // Set up the collider, the physics object, and the game object
            GameObject gameObj = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            // Destroy the default Unity collider
            if (Application.isEditor)
                GameObject.DestroyImmediate(gameObj.GetComponent<UnityEngine.SphereCollider>());
            else
                GameObject.Destroy(gameObj.GetComponent<UnityEngine.SphereCollider>());
            SepM.Physics.SphereCollider coll = new SepM.Physics.SphereCollider(r, l);
            PhysObject physObj = new PhysObject(++currentPhysObjId, center) {
                IsDynamic = isDyn,
                IsKinematic = isKin,
                Gravity = g,
                Coll = coll
            };
            physObj.Transform.SetParent(parent);

            // Update the GameObject
            float sphRadius = (float)coll.Radius * 2;

            gameObj.transform.position = physObj.Transform.WorldPosition().toVector3();
            gameObj.transform.rotation = physObj.Transform.WorldRotation();
            gameObj.transform.localScale = Vector3.one * sphRadius;

            Tuple<GameObject, PhysObject> result = new Tuple<GameObject, PhysObject>(
                gameObj, physObj
            );

            // Add to list of the world's physics objects
            m_objects.Add(physObj);
            m_objectsById[physObj.InstanceId] = physObj;

            // Add to the map
            AssignGameObject(gameObj, physObj);

            return result;
        }

        public Tuple<GameObject, PhysObject> CreateCapsuleObject(fp3 center, fp r, fp h, bool isDyn, bool isKin, fp3 g, PhysTransform parent = null){
            return CreateCapsuleObject(center, r, h, isDyn, isKin, g, Constants.coll_layers.normal, parent);
        }

        public Tuple<GameObject, PhysObject> CreateCapsuleObject(fp3 center, fp r, fp h, bool isDyn, bool isKin, fp3 g, Constants.coll_layers l, PhysTransform parent = null, PhysObject physObj = null) {
            SepM.Physics.CapsuleCollider coll = new SepM.Physics.CapsuleCollider(r, h, l);
            if (physObj == null)
            {
                physObj = new PhysObject(++currentPhysObjId, center)
                {
                    IsDynamic = isDyn,
                    IsKinematic = isKin,
                    Gravity = g,
                    Coll = coll
                };

                // Add to list of the world's physics objects
                m_objects.Add(physObj);
                m_objectsById[physObj.InstanceId] = physObj;
            }
            physObj.Transform.SetParent(parent);

            // Set up the collider, the physics object, and the game object
            // Create MCapsule procedurally instead of loading from Resources
            GameObject gameObj = MCapsule.CreateMCapsule();
            gameObj.GetComponent<MCapsule>().SetDimensions(h, r);

            gameObj.transform.position = physObj.Transform.WorldPosition().toVector3();
            gameObj.transform.rotation = physObj.Transform.WorldRotation();

            Tuple<GameObject, PhysObject> result = new Tuple<GameObject, PhysObject>(
                gameObj, physObj
            );

            // Add to the map
            AssignGameObject(gameObj, physObj);

            return result;
        }

        public Tuple<GameObject, PhysObject> CreateAABBoxObject(fp3 center, fp3 scale, bool isDyn, bool isKin, fp3 g, PhysTransform parent = null) {
            return CreateAABBoxObject(center, scale, isDyn, isKin, g, Constants.coll_layers.normal, parent);
        }

        public Tuple<GameObject, PhysObject> CreateAABBoxObject(fp3 center, fp3 scale, bool isDyn, bool isKin, fp3 g, Constants.coll_layers l, PhysTransform parent = null, PhysObject physObj = null) {
            // Set up the collider, the physics object, and the game object
            GameObject gameObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            // Destroy the default Unity collider
            if (Application.isEditor)
                GameObject.DestroyImmediate(gameObj.GetComponent<UnityEngine.BoxCollider>());
            else
                GameObject.Destroy(gameObj.GetComponent<UnityEngine.BoxCollider>());
            SepM.Physics.AABBoxCollider coll = new SepM.Physics.AABBoxCollider(fp3.zero, scale, true, l);
            if (physObj == null)
            {
                physObj = new PhysObject(++currentPhysObjId, center)
                {
                    IsDynamic = isDyn,
                    IsKinematic = isKin,
                    Gravity = g,
                    Coll = coll
                };

                // Add to list of the world's physics objects
                m_objects.Add(physObj);
                m_objectsById[physObj.InstanceId] = physObj;
            }
            physObj.Transform.SetParent(parent);

            // Update the GameObject
            gameObj.transform.position = physObj.Transform.WorldPosition().toVector3();
            gameObj.transform.rotation = physObj.Transform.WorldRotation();
            gameObj.transform.localScale = scale.toVector3();

            Tuple<GameObject, PhysObject> result = new Tuple<GameObject, PhysObject>(
                gameObj, physObj
            );

            // Add to the map
            AssignGameObject(gameObj, physObj);

            return result;
        }

        public List<PhysObject> GetAllPhysObjectsInLayer(long layers)
        {
            return m_objects.FindAll(o => o.Coll != null && o.Coll.InLayers(layers));
        }

        /// <summary>
        /// Adds the given PhysObject to the world
        /// </summary>
        public void AddObject(PhysObject obj) {
            m_objects.Add(obj);
            m_objectsById[obj.InstanceId] = obj;
        }

        public void AddSolver(Solver solver) { m_solvers.Add(solver); }
        public uint IncrementIDCounter()
        {
            return ++currentPhysObjId;
        }
        public void RemoveSolver(Solver solver) { /* TODO */ }

        // Call in fixed timestep
        public void Step<T>(fp dt, T context) {
            ResolveCollisions(dt, context);

            foreach (PhysObject obj in m_objects) {
                fp mass = 1 / obj.InverseMass;
                fp3 oldForce = obj.Force;
                fp3 oldVelocity = obj.Velocity;
                fp3 oldPosition = obj.Transform.Position;

                // Get combined forces
                fp3 newForce = oldForce + mass * obj.Gravity; // apply a force
                fp3 newVelocity = oldVelocity + newForce / mass * dt;
                fp3 newPosition = oldPosition + newVelocity * dt;

                obj.Velocity = (newVelocity);
                obj.Transform.Position = (newPosition);
                obj.Force = (fp3.zero); // reset net force at the end
            }
        }

        // Call with regular Unity Update()
        public void UpdateGameObjects() {
            // Update GameObjects
            foreach (var k in objectsMap.Keys) {
                PhysObject physObject = GetPhysObjectById(k);
                GameObject gameObject = objectsMap[k];
                gameObject.transform.position = physObject.Transform.WorldPosition().toVector3();
                gameObject.transform.rotation = physObject.Transform.WorldRotation();
            }
        }

        public void ResetIDCounter()
        {
            currentPhysObjId = 0;
        }

        void ResolveCollisions<T>(fp dt, T context) {
            // Reset collisions list
            collisions.Clear();

            for (int i = 0; i < m_objects.Count; i++) {
                for (int j = i + 1; j < m_objects.Count; j++) {
                    PhysObject a = m_objects[i];
                    PhysObject b = m_objects[j];

                    // Check if a collider is assigned
                    if (a.Coll is null || b.Coll is null) continue;
                    // Check if the layers register collisions with each other
                    if (!collisionMatrix.CanLayersCollide(a.Coll.Layer, b.Coll.Layer)) continue;

                    CollisionPoints points = a.Coll.TestCollision(
                        a.Transform,
                        b.Coll,
                        b.Transform);

                    if (points.HasCollision) {
                        // The double-dispatch may produce a normal inconsistent with
                        // the A/B ordering. Ensure it points from A toward B so the
                        // solvers push objects apart correctly.
                        fp3 aToB = b.Transform.WorldPosition() - a.Transform.WorldPosition();
                        if (aToB.dot(points.Normal) < 0) {
                            points.Normal = -points.Normal;
                        }
                        collisions.Add(
                            new PhysCollision {
                                ObjIdA = a.InstanceId,
                                ObjIdB = b.InstanceId,
                                Points = points
                            }
                        );
                    }
                }
            }

            foreach (Solver solver in m_solvers) {
                solver.Solve(collisions, dt, this);
            }

            foreach (PhysCollision cp in collisions) {
                PhysObject poA = this.GetPhysObjectById(cp.ObjIdA);
                PhysObject poB = this.GetPhysObjectById(cp.ObjIdB);
                poA.OnCollision(cp, context);
                poB.OnCollision(cp, context);
            }
        }

        // Reusable buffers so per-frame saves and rollback restores don't allocate
        private readonly List<uint> _mapKeyBuf = new List<uint>();
        private readonly List<GameObject> _oldGameObjects = new List<GameObject>();
        private readonly Dictionary<ulong, GameObject> _knownGameObjects = new Dictionary<ulong, GameObject>();
        private readonly HashSet<GameObject> _restoredGameObjects = new HashSet<GameObject>();

        public void Serialize(BinaryWriter bw)
        {
        //physObject and physTransform IDs
            bw.Write(currentPhysObjId);
        //m_objects
            bw.Write(m_objects.Count);
            for (int i = 0; i < m_objects.Count; i++)
                m_objects[i].Serialize(bw);
        //m_solvers
            // No need to serialize
        //collisions
            bw.Write(collisions.Count);
            for (int i = 0; i < collisions.Count; i++)
                collisions[i].Serialize(bw);
        //objectsMap
            // Filter out destroyed GameObjects before serializing
            _mapKeyBuf.Clear();
            foreach (var kvp in objectsMap)
                if (kvp.Value != null) _mapKeyBuf.Add(kvp.Key);
            bw.Write(_mapKeyBuf.Count);
            // Sort for deterministic ordering
            _mapKeyBuf.Sort();
            foreach (uint id in _mapKeyBuf)
            {
                // Write PhysObject ID
                bw.Write(id);
                // Write GameObject ID
                bw.Write(EntityId.ToULong(objectsMap[id].GetEntityId()));
            }
        //collisionMatrix
            collisionMatrix.Serialize(bw);
        }

        public Serial Deserialize<T>(BinaryReader br, T context)
        {
        //physObject and physTransform IDs
            currentPhysObjId = br.ReadUInt32();
        //m_objects
            int m_objects_length = br.ReadInt32();
            if (m_objects_length != m_objects.Count)
            {
                // Create a new list if the counts aren't the same
                m_objects = new List<PhysObject>(new PhysObject[m_objects_length]);
                for (int i = 0; i < m_objects_length; i++)
                    m_objects[i] = new PhysObject(id: 0);
            }
            // Read down the data for each object
            for (int i = 0; i < m_objects_length; i++)
            {
                m_objects[i].Deserialize(br, context);
            }
            // Rebuild the ID lookup dictionary after deserialization
            m_objectsById.Clear();
            for (int i = 0; i < m_objects.Count; i++)
                m_objectsById[m_objects[i].InstanceId] = m_objects[i];
            // Assign each object's Transform's parents; a PhysObject and its Transform share an ID
            for (int i = 0; i < m_objects.Count; i++)
            {
                PhysTransform t = m_objects[i].Transform;
                if (t.m_parent_id == 0) continue;
                if (m_objectsById.TryGetValue(t.m_parent_id, out PhysObject parent))
                    t.SetParent(parent.Transform);
                else
                    Debug.LogError($"Can't find PhysTransform parent with ID: {t.m_parent_id}!");
            }
        //m_solvers
            // Don't serialize
        //collisions
            int collisions_count = br.ReadInt32();
            // Resize in place; every entry is overwritten below
            if (collisions.Count > collisions_count)
                collisions.RemoveRange(collisions_count, collisions.Count - collisions_count);
            while (collisions.Count < collisions_count)
                collisions.Add(default);
            // Read down the data for each object
            for (int i = 0; i < collisions_count; i++)
            {
                collisions[i] = (PhysCollision)collisions[i].Deserialize(br, context);
            }
        //objectsMap
            int objectsMapLength = br.ReadInt32();
            // Keep track of current GameObjects
            _oldGameObjects.Clear();
            _knownGameObjects.Clear();
            _restoredGameObjects.Clear();
            foreach (GameObject old in objectsMap.Values)
            {
                _oldGameObjects.Add(old);
                if (old != null)
                    _knownGameObjects[EntityId.ToULong(old.GetEntityId())] = old;
            }
            Dictionary<ulong, GameObject> sceneIndex = null;
            objectsMap.Clear();
            // Read down the data for each object
            for (int i = 0; i < objectsMapLength; i++)
            {
                uint poId = br.ReadUInt32();
                ulong goId = br.ReadUInt64();
                GameObject go = FindGameObjectById(goId, _knownGameObjects, ref sceneIndex);
                if (go is null)
                {
                    go = CreateGameObjectForPhysObject(poId);
                }
                objectsMap.Add(poId, go);
                _restoredGameObjects.Add(go);
            }

            // Destroy any old game objects
            foreach (GameObject go in _oldGameObjects)
            {
                if (!_restoredGameObjects.Add(go)) continue;
                Debug.LogWarning($"Found orphaned GameObject with ID {EntityId.ToULong(go.GetEntityId())}");
                if (Application.isEditor) GameObject.DestroyImmediate(go);
                else GameObject.Destroy(go);
            }
        //collisionMatrix
            collisionMatrix.Deserialize(br, context);
            return this;
        }

        /// <summary>
        /// Creates the appropriate GameObject for a deserialized PhysObject based on its collider type.
        /// </summary>
        private GameObject CreateGameObjectForPhysObject(uint poId)
        {
            m_objectsById.TryGetValue(poId, out PhysObject physObj);
            if (physObj?.Coll == null)
                return GameObject.CreatePrimitive(PrimitiveType.Cylinder);

            switch (physObj.Coll.Type)
            {
                case Constants.coll_types.sphere:
                {
                    GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    if (Application.isEditor)
                        GameObject.DestroyImmediate(go.GetComponent<UnityEngine.SphereCollider>());
                    else
                        GameObject.Destroy(go.GetComponent<UnityEngine.SphereCollider>());
                    float sphRadius = (float)((SphereCollider)physObj.Coll).Radius * 2;
                    go.transform.position = physObj.Transform.WorldPosition().toVector3();
                    go.transform.rotation = physObj.Transform.WorldRotation();
                    go.transform.localScale = Vector3.one * sphRadius;
                    return go;
                }
                case Constants.coll_types.capsule:
                {
                    var capColl = (CapsuleCollider)physObj.Coll;
                    GameObject go = MCapsule.CreateMCapsule();
                    go.GetComponent<MCapsule>().SetDimensions(capColl.Height, capColl.Radius);
                    go.transform.position = physObj.Transform.WorldPosition().toVector3();
                    go.transform.rotation = physObj.Transform.WorldRotation();
                    return go;
                }
                case Constants.coll_types.aabb:
                {
                    GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    if (Application.isEditor)
                        GameObject.DestroyImmediate(go.GetComponent<UnityEngine.BoxCollider>());
                    else
                        GameObject.Destroy(go.GetComponent<UnityEngine.BoxCollider>());
                    var aabbColl = (AABBoxCollider)physObj.Coll;
                    go.transform.position = physObj.Transform.WorldPosition().toVector3();
                    go.transform.rotation = physObj.Transform.WorldRotation();
                    go.transform.localScale = (aabbColl.MaxValue - aabbColl.MinValue).toVector3();
                    return go;
                }
                default:
                    return GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            }
        }

        // Reusable buffers for GetHashCode to avoid per-frame LINQ allocations
        private static readonly List<PhysObject> _hashObjBuf = new List<PhysObject>();
        private static readonly List<PhysCollision> _hashCollBuf = new List<PhysCollision>();
        private static readonly List<uint> _hashKeyBuf = new List<uint>();

        public override int GetHashCode() {
            int hashCode = -1214587014;
        //physObject and physTransform IDs
            hashCode = hashCode * -1521134295 + currentPhysObjId.GetHashCode();
        //m_objects (sorted by InstanceId for determinism)
            _hashObjBuf.Clear();
            _hashObjBuf.AddRange(m_objects);
            _hashObjBuf.Sort((a, b) => a.InstanceId.CompareTo(b.InstanceId));
            foreach (var m_obj in _hashObjBuf) {
                hashCode = hashCode * -1521134295 + m_obj.GetHashCode();
            }
        //collisions (sorted by ObjIds for determinism)
            _hashCollBuf.Clear();
            _hashCollBuf.AddRange(collisions);
            _hashCollBuf.Sort((a, b) => {
                int cmp = a.ObjIdA.CompareTo(b.ObjIdA);
                return cmp != 0 ? cmp : a.ObjIdB.CompareTo(b.ObjIdB);
            });
            foreach (var c in _hashCollBuf)
            {
                hashCode = hashCode * -1521134295 + c.GetHashCode();
            }
        //objectsMap (sorted keys for determinism)
            _hashKeyBuf.Clear();
            foreach (uint k in objectsMap.Keys) _hashKeyBuf.Add(k);
            _hashKeyBuf.Sort();
            foreach (var k in _hashKeyBuf)
            {
                if (objectsMap[k] != null)
                    hashCode = hashCode * -1521134295 + k.GetHashCode();
            }
        //collisionMatrix
            hashCode = hashCode * -1521134295 + collisionMatrix.GetHashCode();
            return hashCode;
        }
    }
}