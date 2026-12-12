using System.Collections.Generic;
using UnityEngine;

namespace MiniMapLocomotion
{
    public enum ReplicaMode
    {
        /// <summary>The board shows a window around the ball, which stays in the middle (best for precision).</summary>
        FollowBall,
        /// <summary>The whole course is shown at once as a flat, top-down 2D map and the ball moves across it.</summary>
        WholeCourse,
    }

    /// <summary>
    /// Builds the scaled-down copy of the course that sits on the board, at runtime, from the real
    /// course's meshes (visual only: no colliders, no scripts). It then keeps it in sync:
    ///  - the mini ball marker mirrors the physics ball,
    ///  - collected coins / hidden banners disappear on the map too,
    ///  - movable objects (InteractableCourseObject) and their ghosts move on the map in real time,
    ///  - everything outside the board's map area is clipped away by the MiniMap/ClippedLit shader.
    /// </summary>
    [DefaultExecutionOrder(200)]
    public class MiniMapReplica : MonoBehaviour
    {
        [Header("Source course")]
        [Tooltip("Roots of the real course to copy (e.g. Environment/terrain, Environment/decorations, coin groups).")]
        [SerializeField] Transform[] sourceRoots;
        [Tooltip("Optional. The point of the real course that maps to the replica's origin. Empty = world origin.")]
        [SerializeField] Transform courseOrigin;

        [Header("Scale & view")]
        [SerializeField] ReplicaMode mode = ReplicaMode.FollowBall;
        [Tooltip("World → mini-map scale. 0.025 = 1:40 (1 m in the world = 2.5 cm on the board).")]
        [SerializeField, Range(0.001f, 0.2f)] float worldToMiniMapScale = 0.025f;
        [Tooltip("WholeCourse mode without auto-fit: the course point shown at the centre of the board.")]
        [SerializeField] Vector3 wholeCourseCenter = new Vector3(45f, 0f, 80f);

        [Header("Whole course (2D map)")]
        [Tooltip("WholeCourse mode: size and centre the map automatically so the entire course fits on the board.")]
        [SerializeField] bool autoFitWholeCourse = true;
        [Tooltip("Fit so nothing is cut off at any board heading (the world-aligned map turns as you turn). Off = bigger map, corners may clip.")]
        [SerializeField] bool fitForAnyHeading = true;
        [Tooltip("How much of the map area the course fills (1 = touches the edges).")]
        [SerializeField, Range(0.5f, 1f)] float fitFill = 0.95f;
        [Tooltip("WholeCourse mode: vertical squash. Small = flat 2D map; 1 = true 3D heights.")]
        [SerializeField, Range(0.02f, 1f)] float heightFlatten = 0.08f;
        [Tooltip("Fit to the parkour route (objects with the tags below, plus the ball) instead of every mesh. " +
                 "Background scenery would otherwise make the route tiny.")]
        [SerializeField] bool fitToRoute = true;
        [Tooltip("Objects with these tags define the route (inactive ones count too).")]
        [SerializeField] string[] routeTags = { "banner", "coin", "objectInteractionTask" };
        [Tooltip("Extra space (m) around the route on the map.")]
        [SerializeField, Min(0f)] float routePadding = 12f;
        [Tooltip("Pieces wider than this (m), e.g. a huge water/ground plane, are ignored when fitting to meshes.")]
        [SerializeField, Min(10f)] float ignorePiecesLargerThan = 400f;

        [Header("Board map area (meters, in board space)")]
        [Tooltip("Width (x) and depth (z) of the visible map area inside the frame.")]
        [SerializeField] Vector2 mapAreaSize = new Vector2(0.30f, 0.22f);
        [Tooltip("Height of the board surface above the board pivot. The ground under the ball sits here.")]
        [SerializeField] float surfaceHeight = 0.007f;
        [Tooltip("How far below the surface replica geometry is still drawn (valleys, the ground you could fall to).")]
        [SerializeField] float clipBelow = 0.05f;
        [Tooltip("How far above the surface replica geometry is drawn (trees, buildings, elevated platforms).")]
        [SerializeField] float clipAbove = 0.25f;

        [Header("Ball marker")]
        [SerializeField] MiniMapBallLocomotion ball;
        [Tooltip("Diameter (m) of the ball on the board. Bigger than true scale so it's easy to see.")]
        [SerializeField, Range(0.004f, 0.05f)] float ballMarkerDiameter = 0.014f;
        [SerializeField] Material ballMarkerMaterial;

        [Header("Rendering")]
        [Tooltip("Assign MiniMap/ClippedLit (the setup menu does this). Referencing it here also makes sure it ends up in builds.")]
        [SerializeField] Shader clippedShader;
        [Tooltip("Assign MiniMap/Ghost; used for the mini copies of ghost targets.")]
        [SerializeField] Shader ghostShader;
        [Tooltip("Layer for replica objects (purely visual; nothing collides with it).")]
        [SerializeField] string replicaLayerName = "MiniMap";
        [Tooltip("Seconds between visibility updates (coins collected, culling far pieces). Lower = more responsive, more CPU.")]
        [SerializeField, Range(0.05f, 1f)] float visibilityUpdateInterval = 0.15f;
        [Tooltip("Board this replica lives on. Needed for clipping.")]
        [SerializeField] MiniMapBoardController board;

        static readonly int WorldToClipId = Shader.PropertyToID("_MiniMapWorldToClip");

        class StaticPiece
        {
            public Renderer source;
            public MeshRenderer copy;
            public Vector3 courseCenter;
            public float radius;
        }

        class DynamicProxy
        {
            public Transform source;
            public Transform copy;
            // Ghosts change colour through property blocks; these pairs mirror that onto the mini copy.
            public List<Renderer> sourceRenderers;
            public List<Renderer> copyRenderers;
        }

        MaterialPropertyBlock mirrorBlock;

        readonly List<StaticPiece> pieces = new List<StaticPiece>();
        readonly List<DynamicProxy> proxies = new List<DynamicProxy>();
        readonly Dictionary<Material, Material> materialMap = new Dictionary<Material, Material>();
        Transform content;
        Transform ballMarker;
        float visibilityTimer;
        int replicaLayer = -1;
        float fitScale = -1f;
        Vector3 fitCenter;

        bool AutoFit => mode == ReplicaMode.WholeCourse && autoFitWholeCourse && fitScale > 0f;
        /// <summary>Current world → map scale (auto-fitted in WholeCourse mode).</summary>
        public float Scale => AutoFit ? fitScale : worldToMiniMapScale;
        Vector3 ScaleVector => new Vector3(Scale, Scale * (mode == ReplicaMode.WholeCourse ? heightFlatten : 1f), Scale);
        public ReplicaMode Mode => mode;

        void Start()
        {
            Rebuild();
        }

        /// <summary>Throws away the replica and builds it again (call after big course changes).</summary>
        public void Rebuild()
        {
            if (content != null) Destroy(content.gameObject);
            pieces.Clear();
            proxies.Clear();

            replicaLayer = LayerMask.NameToLayer(replicaLayerName);
            if (clippedShader == null) clippedShader = Shader.Find("MiniMap/ClippedLit");
            if (ghostShader == null) ghostShader = Shader.Find("MiniMap/Ghost");

            content = new GameObject("ReplicaContent").transform;
            content.SetParent(transform, false);
            SetLayer(content.gameObject);

            BuildStaticPieces();
            if (mode == ReplicaMode.WholeCourse && autoFitWholeCourse) FitWholeCourse();
            BuildInteractableProxies();
            BuildBallMarker();

            Debug.Log($"[MiniMap] Replica built: {pieces.Count} pieces, {proxies.Count} moving proxies, {materialMap.Count} materials.", this);
            visibilityTimer = 0f;
            LateUpdate();
        }

        // ------------------------------------------------------------------ building

        void BuildStaticPieces()
        {
            if (sourceRoots == null) return;
            foreach (var root in sourceRoots)
            {
                if (root == null) continue;
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (!ShouldCopy(r)) continue;
                    if (r.GetComponentInParent<InteractableCourseObject>(true) != null) continue; // copied as a moving proxy
                    var mf = r.GetComponent<MeshFilter>();
                    var copy = CreateCopy(r, mf.sharedMesh, content, CourseLocalPoint(r.transform.position),
                        CourseLocalRotation(r.transform.rotation), r.transform.lossyScale, false);

                    Bounds mb = mf.sharedMesh.bounds;
                    Vector3 s = r.transform.lossyScale;
                    pieces.Add(new StaticPiece
                    {
                        source = r,
                        copy = copy,
                        courseCenter = CourseLocalPoint(r.transform.TransformPoint(mb.center)),
                        radius = Vector3.Scale(mb.extents, new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z))).magnitude,
                    });
                }
            }
        }

        void FitWholeCourse()
        {
            bool any = false;
            Vector3 min = Vector3.zero, max = Vector3.zero;
            if (fitToRoute) any = RouteBounds(out min, out max);
            if (!any) foreach (var p in pieces)
            {
                if (p.source == null) continue;
                Bounds b = p.source.bounds;
                if (b.size.x > ignorePiecesLargerThan || b.size.z > ignorePiecesLargerThan) continue;
                Vector3 lo = CourseLocalPoint(b.min), hi = CourseLocalPoint(b.max);
                Vector3 bmin = Vector3.Min(lo, hi), bmax = Vector3.Max(lo, hi);
                if (!any) { min = bmin; max = bmax; any = true; }
                else { min = Vector3.Min(min, bmin); max = Vector3.Max(max, bmax); }
            }
            if (!any) { fitScale = -1f; return; }
            float w = Mathf.Max(0.01f, max.x - min.x), d = Mathf.Max(0.01f, max.z - min.z);
            fitScale = fitForAnyHeading
                ? fitFill * Mathf.Min(mapAreaSize.x, mapAreaSize.y) / Mathf.Sqrt(w * w + d * d)
                : fitFill * Mathf.Min(mapAreaSize.x / w, mapAreaSize.y / d);
            fitCenter = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);
            // Everything (lowest to highest point, squashed) must stay inside the clip box.
            float height = (max.y - min.y) * fitScale * heightFlatten;
            clipBelow = Mathf.Max(clipBelow, 0.01f);
            clipAbove = Mathf.Max(clipAbove, height + 0.02f);
            Debug.Log($"[MiniMap] Whole-course map: course {w:0} x {d:0} m, scale 1:{1f / fitScale:0}, height squash {heightFlatten:0.00}.", this);
        }

        bool RouteBounds(out Vector3 min, out Vector3 max)
        {
            Vector3 lo = Vector3.zero, hi = Vector3.zero;
            int count = 0;
            void Add(Vector3 world)
            {
                Vector3 p = CourseLocalPoint(world);
                if (count++ == 0) { lo = hi = p; }
                else { lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); }
            }
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
            {
                if (t.hideFlags != HideFlags.None || !t.gameObject.scene.IsValid()) continue;
                foreach (var tag in routeTags)
                    if (!string.IsNullOrEmpty(tag) && t.CompareTag(tag)) { Add(t.position); break; }
            }
            if (ball != null) Add(ball.transform.position);
            Vector3 pad = new Vector3(routePadding, 0f, routePadding);
            min = lo - pad; max = hi + pad;
            return count >= 2;
        }

        bool ShouldCopy(MeshRenderer r)
        {
            if (r.gameObject.layer == 5) return false; // UI
            if (r.GetComponentInParent<MiniMapExclude>(true) != null) return false;
            if (r.GetComponent<TMPro.TMP_Text>() != null) return false;
            var mf = r.GetComponent<MeshFilter>();
            return mf != null && mf.sharedMesh != null;
        }

        void BuildInteractableProxies()
        {
            foreach (var obj in InteractableCourseObject.All)
            {
                if (obj == null) continue;
                AddProxy(obj.transform, false);
                if (obj.GhostInstance != null) AddProxy(obj.GhostInstance.transform, true);
            }
        }

        void AddProxy(Transform source, bool isGhost)
        {
            var proxyRoot = new GameObject("Proxy_" + source.name).transform;
            proxyRoot.SetParent(content, false);
            SetLayer(proxyRoot.gameObject);
            Vector3 rootScale = source.lossyScale;
            var proxy = new DynamicProxy { source = source, copy = proxyRoot };
            if (isGhost) { proxy.sourceRenderers = new List<Renderer>(); proxy.copyRenderers = new List<Renderer>(); }
            foreach (var r in source.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                Vector3 localPos = source.InverseTransformPoint(r.transform.position);
                Quaternion localRot = Quaternion.Inverse(source.rotation) * r.transform.rotation;
                Vector3 s = r.transform.lossyScale;
                Vector3 localScale = new Vector3(SafeDiv(s.x, rootScale.x), SafeDiv(s.y, rootScale.y), SafeDiv(s.z, rootScale.z));
                var copy = CreateCopy(r, mf.sharedMesh, proxyRoot, localPos, localRot, localScale, isGhost);
                if (isGhost) { proxy.sourceRenderers.Add(r); proxy.copyRenderers.Add(copy); }
            }
            proxies.Add(proxy);
        }

        MeshRenderer CreateCopy(Renderer src, Mesh mesh, Transform parent, Vector3 localPos, Quaternion localRot, Vector3 localScale, bool ghost)
        {
            var go = new GameObject(src.name);
            SetLayer(go);
            var t = go.transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            t.localRotation = localRot;
            t.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            var mats = src.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = GetReplicaMaterial(mats[i], ghost);
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return mr;
        }

        Material GetReplicaMaterial(Material original, bool ghost)
        {
            if (original == null) return null;
            if (materialMap.TryGetValue(original, out var m)) return m;

            if (ghost)
            {
                m = new Material(original.shader == ghostShader || ghostShader == null ? original.shader : ghostShader);
                m.CopyPropertiesFromMaterial(original);
                if (m.HasProperty("_UseClip")) m.SetFloat("_UseClip", 1f);
            }
            else
            {
                m = new Material(clippedShader) { name = original.name + " (MiniMap)" };
                Texture tex = null;
                if (original.HasProperty("_MainTex")) tex = original.GetTexture("_MainTex");
                else if (original.HasProperty("_BaseMap")) tex = original.GetTexture("_BaseMap");
                if (tex != null)
                {
                    m.SetTexture("_MainTex", tex);
                    string texProp = original.HasProperty("_MainTex") ? "_MainTex" : "_BaseMap";
                    m.SetTextureScale("_MainTex", original.GetTextureScale(texProp));
                    m.SetTextureOffset("_MainTex", original.GetTextureOffset(texProp));
                }
                if (original.HasProperty("_Color")) m.SetColor("_Color", original.GetColor("_Color"));
                else if (original.HasProperty("_BaseColor")) m.SetColor("_Color", original.GetColor("_BaseColor"));
            }
            materialMap[original] = m;
            return m;
        }

        void BuildBallMarker()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "BallMarker";
            Destroy(go.GetComponent<Collider>());
            SetLayer(go);
            ballMarker = go.transform;
            ballMarker.SetParent(transform, false);
            var mr = go.GetComponent<MeshRenderer>();
            if (ballMarkerMaterial != null) mr.sharedMaterial = ballMarkerMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // ------------------------------------------------------------------ per frame

        void LateUpdate()
        {
            if (content == null) return;
            Vector3 sv = ScaleVector;
            content.localScale = sv;

            Vector3 ballGround = ball != null
                ? CourseLocalPoint(ball.transform.position) - Vector3.up * ball.Radius
                : Vector3.zero;

            Vector3 focus = mode == ReplicaMode.FollowBall ? ballGround : AutoFit ? fitCenter : wholeCourseCenter;
            content.localPosition = Vector3.up * surfaceHeight - Vector3.Scale(focus, sv);

            if (ballMarker != null)
            {
                ballMarker.gameObject.SetActive(ball != null);
                ballMarker.localScale = Vector3.one * ballMarkerDiameter;
                ballMarker.localPosition = content.localPosition + Vector3.Scale(ballGround, sv) + Vector3.up * (ballMarkerDiameter * 0.5f);
            }

            for (int i = 0; i < proxies.Count; i++)
            {
                var p = proxies[i];
                if (p.source == null) { p.copy.gameObject.SetActive(false); continue; }
                bool active = p.source.gameObject.activeInHierarchy;
                if (p.copy.gameObject.activeSelf != active) p.copy.gameObject.SetActive(active);
                if (!active) continue;
                p.copy.localPosition = CourseLocalPoint(p.source.position);
                p.copy.localRotation = CourseLocalRotation(p.source.rotation);
                p.copy.localScale = p.source.lossyScale;
                if (p.sourceRenderers != null)
                {
                    if (mirrorBlock == null) mirrorBlock = new MaterialPropertyBlock();
                    for (int j = 0; j < p.sourceRenderers.Count; j++)
                    {
                        p.sourceRenderers[j].GetPropertyBlock(mirrorBlock);
                        p.copyRenderers[j].SetPropertyBlock(mirrorBlock);
                    }
                }
            }

            visibilityTimer -= Time.deltaTime;
            if (visibilityTimer <= 0f)
            {
                visibilityTimer = visibilityUpdateInterval;
                UpdateVisibility(ballGround);
            }

            UpdateClipBox();
        }

        void UpdateVisibility(Vector3 ballGround)
        {
            bool cull = mode == ReplicaMode.FollowBall;
            float viewRadius = 0.5f * Mathf.Max(mapAreaSize.x, mapAreaSize.y) / Scale * 1.3f;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                bool visible = p.source != null && p.source.enabled && p.source.gameObject.activeInHierarchy;
                if (visible && cull)
                {
                    float dx = p.courseCenter.x - ballGround.x;
                    float dz = p.courseCenter.z - ballGround.z;
                    float reach = viewRadius + p.radius;
                    visible = dx * dx + dz * dz <= reach * reach;
                }
                if (p.copy.enabled != visible) p.copy.enabled = visible;
            }
        }

        void UpdateClipBox()
        {
            Transform frame = board != null && board.MapPivot != null ? board.MapPivot : transform;
            float yMin = surfaceHeight - clipBelow;
            float yMax = surfaceHeight + clipAbove;
            var center = new Vector3(0f, (yMin + yMax) * 0.5f, 0f);
            var half = new Vector3(mapAreaSize.x * 0.5f, (yMax - yMin) * 0.5f, mapAreaSize.y * 0.5f);
            Matrix4x4 boxToWorld = frame.localToWorldMatrix * Matrix4x4.TRS(center, Quaternion.identity, half);
            Shader.SetGlobalMatrix(WorldToClipId, boxToWorld.inverse);
        }

        void OnDisable()
        {
            // A zero matrix makes the clip test pass everywhere (nothing gets hidden by accident).
            Shader.SetGlobalMatrix(WorldToClipId, Matrix4x4.zero);
        }

        void OnDestroy()
        {
            foreach (var m in materialMap.Values) if (m != null) Destroy(m);
            materialMap.Clear();
        }

        // ------------------------------------------------------------------ helpers

        public Vector3 CourseLocalPoint(Vector3 world) =>
            courseOrigin != null ? Quaternion.Inverse(courseOrigin.rotation) * (world - courseOrigin.position) : world;

        public Quaternion CourseLocalRotation(Quaternion world) =>
            courseOrigin != null ? Quaternion.Inverse(courseOrigin.rotation) * world : world;

        void SetLayer(GameObject go)
        {
            if (replicaLayer >= 0) go.layer = replicaLayer;
        }

        static float SafeDiv(float a, float b) => Mathf.Abs(b) < 1e-6f ? a : a / b;

        void OnDrawGizmosSelected()
        {
            Transform frame = board != null && board.MapPivot != null ? board.MapPivot : transform;
            Gizmos.matrix = frame.localToWorldMatrix;
            Gizmos.color = new Color(0.2f, 1f, 0.6f, 0.8f);
            float yMin = surfaceHeight - clipBelow, yMax = surfaceHeight + clipAbove;
            Gizmos.DrawWireCube(new Vector3(0f, (yMin + yMax) * 0.5f, 0f), new Vector3(mapAreaSize.x, yMax - yMin, mapAreaSize.y));
        }
    }
}
