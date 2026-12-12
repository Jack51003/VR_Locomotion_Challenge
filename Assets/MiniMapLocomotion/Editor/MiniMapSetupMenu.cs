using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MiniMapLocomotion.EditorTools
{
    /// <summary>
    /// Tools > Mini-Map Locomotion menu: one-click project setup, a ready-to-use board rig in the
    /// open scene, and a demo T-bridge for testing manipulation. Everything it creates is ordinary
    /// GameObjects/components you can tweak afterwards.
    /// </summary>
    public static class MiniMapSetupMenu
    {
        const string Root = "Assets/MiniMapLocomotion";
        const string MaterialsFolder = Root + "/Materials";
        public const string BallLayer = "PlayerBall";
        public const string MapLayer = "MiniMap";

        // ------------------------------------------------------------------ 1. project settings

        [MenuItem("Tools/Mini-Map Locomotion/1. Configure Layers and Physics", priority = 1)]
        public static void ConfigureLayersAndPhysics()
        {
            int ball = EnsureLayer(BallLayer);
            int map = EnsureLayer(MapLayer);
            if (ball < 0 || map < 0)
            {
                EditorUtility.DisplayDialog("Mini-Map Locomotion", "No free user layers (8-31) left. Free one up and try again.", "OK");
                return;
            }

            // The replica is purely visual: it collides with nothing.
            for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(map, i, true);
            // The ball rolls on the course, but never on UI or the player's own 'locomotion' layer.
            Physics.IgnoreLayerCollision(ball, LayerMask.NameToLayer("UI"), true);
            int loco = LayerMask.NameToLayer("locomotion");
            if (loco >= 0) Physics.IgnoreLayerCollision(ball, loco, true);
            Physics.IgnoreLayerCollision(ball, ball, true);

            // Match physics to the headset refresh rate (72 Hz on Quest 3S by default) for smoother rolling.
            Time.fixedDeltaTime = 1f / 72f;

            AssetDatabase.SaveAssets();
            Debug.Log($"[MiniMap] Layers ready: '{BallLayer}'={ball}, '{MapLayer}'={map}. Collision matrix updated, fixed timestep = 1/72 s.");
            EditorUtility.DisplayDialog("Mini-Map Locomotion",
                $"Done.\n\n• Layer '{BallLayer}' = {ball}\n• Layer '{MapLayer}' = {map}\n• '{MapLayer}' collides with nothing\n• '{BallLayer}' ignores UI / locomotion / itself\n• Fixed timestep = 1/72 s\n\nCheck: Project Settings > Physics > Layer Collision Matrix.", "OK");
        }

        static int EnsureLayer(string name)
        {
            int existing = LayerMask.NameToLayer(name);
            if (existing >= 0) return existing;
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var layers = tagManager.FindProperty("layers");
            for (int i = 8; i < layers.arraySize; i++)
            {
                var sp = layers.GetArrayElementAtIndex(i);
                if (string.IsNullOrEmpty(sp.stringValue))
                {
                    sp.stringValue = name;
                    tagManager.ApplyModifiedPropertiesWithoutUndo();
                    return i;
                }
            }
            return -1;
        }

        // ------------------------------------------------------------------ 2. board rig

        [MenuItem("Tools/Mini-Map Locomotion/2. Create Mini-Map Rig In Scene", priority = 2)]
        public static void CreateRig()
        {
            if (LayerMask.NameToLayer(BallLayer) < 0 || LayerMask.NameToLayer(MapLayer) < 0)
            {
                if (!EditorUtility.DisplayDialog("Mini-Map Locomotion", "Layers are not set up yet. Run step 1 first?", "Run step 1", "Cancel")) return;
                ConfigureLayersAndPhysics();
            }

            var existing = Object.FindAnyObjectByType<PlayerWorldSynchronizer>();
            if (existing != null &&
                !EditorUtility.DisplayDialog("Mini-Map Locomotion", "A mini-map rig already exists in this scene. Create another one?", "Create", "Cancel"))
            {
                Selection.activeGameObject = existing.gameObject;
                return;
            }

            var loco = Object.FindAnyObjectByType<LocomotionTechnique>();
            var counter = Object.FindAnyObjectByType<ParkourCounter>();
            var environment = GameObject.Find("Environment");
            if (loco == null) Debug.LogWarning("[MiniMap] No LocomotionTechnique found; set Player Rig on PlayerWorldSynchronizer manually.");
            if (environment == null) Debug.LogWarning("[MiniMap] No 'Environment' object found; set Source Roots on MiniMapReplica manually.");

            var mats = CreateMaterials();
            int ballLayer = LayerMask.NameToLayer(BallLayer);
            int mapLayer = LayerMask.NameToLayer(MapLayer);

            // --- root with the logic components
            var root = new GameObject("MiniMapSystem");
            Undo.RegisterCreatedObjectUndo(root, "Create Mini-Map Rig");
            var sync = root.AddComponent<PlayerWorldSynchronizer>();
            var manager = root.AddComponent<SpeedrunCourseManager>();
            var interaction = root.AddComponent<MiniMapInteractionController>();

            // --- physics ball (invisible by default; enable its renderer to debug)
            var ballGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ballGo.name = "PlayerBall";
            ballGo.layer = ballLayer;
            ballGo.transform.SetParent(root.transform, false);
            ballGo.transform.localScale = Vector3.one * 0.8f; // radius 0.4 m
            Vector3 start = loco != null ? loco.transform.position : Vector3.zero;
            ballGo.transform.position = start + Vector3.up * 0.42f;
            var ballRenderer = ballGo.GetComponent<MeshRenderer>();
            ballRenderer.sharedMaterial = mats.ballMarker;
            ballRenderer.enabled = false;
            var rb = ballGo.AddComponent<Rigidbody>();
            rb.mass = 1f;
            var ball = ballGo.AddComponent<MiniMapBallLocomotion>();

            // --- board
            var boardGo = new GameObject("MiniMapBoard");
            boardGo.transform.SetParent(root.transform, false);
            boardGo.transform.position = start + new Vector3(0f, 1.1f, 0.35f);
            var board = boardGo.AddComponent<MiniMapBoardController>();

            var pivot = new GameObject("MapPivot").transform;
            pivot.SetParent(boardGo.transform, false);

            // Visual board: base plate + frame. Map area 0.28 x 0.20, frame 0.04 wide → 0.36 x 0.28 board.
            CreateBox("Base", pivot, new Vector3(0f, 0f, 0f), new Vector3(0.36f, 0.012f, 0.28f), mats.boardBase);
            CreateBox("Frame_Left", pivot, new Vector3(-0.16f, 0.01f, 0f), new Vector3(0.04f, 0.008f, 0.28f), mats.frame);
            CreateBox("Frame_Right", pivot, new Vector3(0.16f, 0.01f, 0f), new Vector3(0.04f, 0.008f, 0.28f), mats.frame);
            CreateBox("Frame_Top", pivot, new Vector3(0f, 0.01f, 0.12f), new Vector3(0.28f, 0.008f, 0.04f), mats.frame);
            CreateBox("Frame_Bottom", pivot, new Vector3(0f, 0.01f, -0.12f), new Vector3(0.28f, 0.008f, 0.04f), mats.frame);

            var yawComp = new GameObject("YawCompensation").transform;
            yawComp.SetParent(pivot, false);
            var replicaGo = new GameObject("ReplicaRoot");
            replicaGo.layer = mapLayer;
            replicaGo.transform.SetParent(yawComp, false);
            var replica = replicaGo.AddComponent<MiniMapReplica>();

            // Controls (on top of the frame, y = 0.016)
            var controls = new GameObject("Controls").transform;
            controls.SetParent(pivot, false);
            var sliderX = CreateSlider("Slider_X (bottom)", controls, new Vector3(0f, 0.016f, -0.12f), Vector3.right, 0.20f, ControlChannel.SliderX, mats);
            var sliderV = CreateSlider("Slider_Vertical (right)", controls, new Vector3(0.16f, 0.016f, 0f), Vector3.forward, 0.16f, ControlChannel.SliderVertical, mats);
            var knobYaw = CreateKnob("Knob_Yaw (top-left)", controls, new Vector3(-0.16f, 0.016f, 0.12f), ControlChannel.KnobYaw, mats);
            var knobTilt = CreateKnob("Knob_Tilt (bottom-left)", controls, new Vector3(-0.16f, 0.016f, -0.12f), ControlChannel.KnobTilt, mats);

            // Text above the far edge, readable while holding the board.
            var hud = CreateText("HUD", pivot, new Vector3(0f, 0.035f, 0.145f), 0.11f, "0:00.00");
            var hint = CreateText("Hint", pivot, new Vector3(0f, 0.065f, 0.145f), 0.09f, "");

            // --- wire references
            Set(board, "mapPivot", pivot);
            Set(board, "yawCompensation", yawComp);

            Set(ball, "board", board);
            SetLayerMask(ball, "groundLayers", ~((1 << ballLayer) | (1 << mapLayer) | (1 << LayerMask.NameToLayer("UI"))));

            Set(sync, "playerRig", loco != null ? loco.transform : null);
            Set(sync, "ball", ball);
            Set(sync, "parkourCounter", counter);
            Set(sync, "courseManager", manager);

            Set(manager, "parkourCounter", counter);
            Set(manager, "hudText", hud);

            Set(interaction, "board", board);
            Set(interaction, "ball", ball);
            Set(interaction, "hintText", hint);
            var so = new SerializedObject(interaction);
            var arr = so.FindProperty("controls");
            arr.arraySize = 4;
            arr.GetArrayElementAtIndex(0).objectReferenceValue = sliderX;
            arr.GetArrayElementAtIndex(1).objectReferenceValue = sliderV;
            arr.GetArrayElementAtIndex(2).objectReferenceValue = knobYaw;
            arr.GetArrayElementAtIndex(3).objectReferenceValue = knobTilt;
            so.ApplyModifiedPropertiesWithoutUndo();

            Set(replica, "ball", ball);
            Set(replica, "board", board);
            Set(replica, "ballMarkerMaterial", mats.ballMarker);
            Set(replica, "clippedShader", Shader.Find("MiniMap/ClippedLit"));
            Set(replica, "ghostShader", Shader.Find("MiniMap/Ghost"));
            var rso = new SerializedObject(replica);
            rso.FindProperty("mapAreaSize").vector2Value = new Vector2(0.28f, 0.20f);
            var roots = rso.FindProperty("sourceRoots");
            roots.arraySize = environment != null ? 1 : 0;
            if (environment != null) roots.GetArrayElementAtIndex(0).objectReferenceValue = environment.transform;
            rso.ApplyModifiedPropertiesWithoutUndo();

            if (loco != null)
            {
                Undo.RecordObject(loco, "Assign mini-map locomotion");
                loco.miniMapSync = sync;
                EditorUtility.SetDirty(loco);
            }

            UpgradeRig();
            EditorSceneManager.MarkSceneDirty(root.scene);
            Selection.activeGameObject = root;
            Debug.Log("[MiniMap] Mini-map rig created. Press Play (with Quest Link) or build to the headset. See Assets/MiniMapLocomotion/SETUP.md.", root);
        }

        // ------------------------------------------------------------------ 4. upgrade

        /// <summary>
        /// Brings a rig made by an older version up to date (safe to run more than once):
        /// whole-course 2D map, tutorial, checkpoint T-task bridge, sliders/knobs grabbable with grip or trigger.
        /// </summary>
        [MenuItem("Tools/Mini-Map Locomotion/4. Upgrade Existing Rig", priority = 4)]
        public static void UpgradeRig()
        {
            var sync = Object.FindAnyObjectByType<PlayerWorldSynchronizer>();
            if (sync == null) { Debug.LogWarning("[MiniMap] No mini-map rig in the scene. Run '2. Create Mini-Map Rig In Scene' first."); return; }
            var root = sync.gameObject;

            var replica = Object.FindAnyObjectByType<MiniMapReplica>();
            if (replica != null) Set(replica, "mode", (int)ReplicaMode.WholeCourse);

            if (root.GetComponent<SelectionTaskBoardBridge>() == null) Undo.AddComponent<SelectionTaskBoardBridge>(root);
            if (root.GetComponent<MiniMapTutorial>() == null) Undo.AddComponent<MiniMapTutorial>(root);

            foreach (var control in Object.FindObjectsByType<MiniMapControl>(FindObjectsInactive.Include))
                Set(control, "grabButton", (int)GrabButton.GripOrTrigger);

            EditorSceneManager.MarkSceneDirty(root.scene);
            Debug.Log("[MiniMap] Rig upgraded: whole-course 2D map, tutorial, checkpoint T-task bridge, grip-or-trigger controls.", root);
        }

        // ------------------------------------------------------------------ 3. demo object

        [MenuItem("Tools/Mini-Map Locomotion/3. Create Demo T-Bridge", priority = 3)]
        public static void CreateDemoTBridge()
        {
            var mats = CreateMaterials();
            Vector3 pos;
            var ball = Object.FindAnyObjectByType<MiniMapBallLocomotion>();
            if (SceneView.lastActiveSceneView != null) pos = SceneView.lastActiveSceneView.pivot;
            else pos = ball != null ? ball.transform.position + Vector3.forward * 8f : Vector3.zero;

            var bridge = new GameObject("DemoTBridge");
            Undo.RegisterCreatedObjectUndo(bridge, "Create Demo T-Bridge");
            bridge.transform.position = pos;
            CreateBox("Stem", bridge.transform, new Vector3(0f, 0f, -1.5f), new Vector3(1.6f, 0.3f, 5f), mats.bridge, keepCollider: true);
            CreateBox("Bar", bridge.transform, new Vector3(0f, 0f, 1.75f), new Vector3(6f, 0.3f, 1.5f), mats.bridge, keepCollider: true);

            var target = new GameObject("DemoTBridge_Target");
            Undo.RegisterCreatedObjectUndo(target, "Create Demo T-Bridge");
            target.transform.SetPositionAndRotation(pos + new Vector3(1.5f, 0f, 0f), Quaternion.Euler(0f, 90f, 0f));

            var obj = bridge.AddComponent<InteractableCourseObject>();
            Set(obj, "targetPose", target.transform);
            Set(obj, "ghostMaterial", mats.ghost);

            EditorSceneManager.MarkSceneDirty(bridge.scene);
            Selection.activeGameObject = bridge;
            Debug.Log("[MiniMap] Demo T-bridge created at the Scene view pivot. Move it (and DemoTBridge_Target) to a gap on your course.", bridge);
        }

        // ------------------------------------------------------------------ builders

        static MiniMapSliderControl CreateSlider(string name, Transform parent, Vector3 localPos, Vector3 axis, float length,
            ControlChannel channel, MaterialSet mats)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            Vector3 trackSize = axis == Vector3.right ? new Vector3(length + 0.02f, 0.004f, 0.01f) : new Vector3(0.01f, 0.004f, length + 0.02f);
            CreateBox("Track", go.transform, Vector3.zero, trackSize, mats.track);
            var handle = CreateBox("Handle", go.transform, new Vector3(0f, 0.008f, 0f), new Vector3(0.024f, 0.016f, 0.024f), mats.handle);

            var slider = go.AddComponent<MiniMapSliderControl>();
            Set(slider, "channel", (int)channel);
            Set(slider, "grabPoint", handle.transform);
            Set(slider, "handle", handle.transform);
            Set(slider, "highlightRenderer", handle.GetComponent<Renderer>());
            var so = new SerializedObject(slider);
            so.FindProperty("slideAxis").vector3Value = axis;
            so.FindProperty("trackLength").floatValue = length;
            so.ApplyModifiedPropertiesWithoutUndo();
            return slider;
        }

        static MiniMapKnobControl CreateKnob(string name, Transform parent, Vector3 localPos, ControlChannel channel, MaterialSet mats)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "Cap";
            Object.DestroyImmediate(cap.GetComponent<Collider>());
            cap.transform.SetParent(go.transform, false);
            cap.transform.localPosition = new Vector3(0f, 0.008f, 0f);
            cap.transform.localScale = new Vector3(0.032f, 0.008f, 0.032f); // cylinder is 2 units tall
            cap.GetComponent<MeshRenderer>().sharedMaterial = mats.handle;
            // Notch so you can see the knob's angle.
            var notch = CreateBox("Notch", cap.transform, new Vector3(0f, 1.05f, 0.3f), new Vector3(0.15f, 0.2f, 0.45f), mats.track);
            notch.transform.localScale = new Vector3(0.15f, 0.2f, 0.45f);

            var knob = go.AddComponent<MiniMapKnobControl>();
            Set(knob, "channel", (int)channel);
            Set(knob, "grabPoint", cap.transform);
            Set(knob, "knobVisual", cap.transform);
            Set(knob, "highlightRenderer", cap.GetComponent<Renderer>());
            return knob;
        }

        static GameObject CreateBox(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, bool keepCollider = false)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (!keepCollider) Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            if (mat != null) go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            if (!keepCollider) go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        static TMPro.TextMeshPro CreateText(string name, Transform parent, Vector3 localPos, float fontSize, string text)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(20f, 0f, 0f);
            var tmp = go.AddComponent<TMPro.TextMeshPro>();
            tmp.rectTransform.sizeDelta = new Vector2(0.36f, 0.04f);
            tmp.fontSize = fontSize;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
            tmp.text = text;
            return tmp;
        }

        // ------------------------------------------------------------------ materials

        class MaterialSet
        {
            public Material boardBase, frame, track, handle, ballMarker, ghost, bridge;
        }

        static MaterialSet CreateMaterials()
        {
            if (!AssetDatabase.IsValidFolder(MaterialsFolder))
            {
                if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets", "MiniMapLocomotion");
                AssetDatabase.CreateFolder(Root, "Materials");
            }
            return new MaterialSet
            {
                boardBase = GetOrCreateMat("MM_BoardBase", "Standard", new Color(0.12f, 0.13f, 0.16f)),
                frame = GetOrCreateMat("MM_Frame", "Standard", new Color(0.55f, 0.38f, 0.22f)),
                track = GetOrCreateMat("MM_Track", "Standard", new Color(0.2f, 0.2f, 0.22f)),
                handle = GetOrCreateMat("MM_Handle", "Standard", new Color(0.85f, 0.85f, 0.85f)),
                ballMarker = GetOrCreateMat("MM_BallMarker", "Standard", new Color(1f, 0.45f, 0.1f), emission: true),
                ghost = GetOrCreateMat("MM_Ghost", "MiniMap/Ghost", new Color(0.25f, 0.8f, 1f, 0.3f)),
                bridge = GetOrCreateMat("MM_Bridge", "Standard", new Color(0.9f, 0.75f, 0.35f)),
            };
        }

        static Material GetOrCreateMat(string name, string shaderName, Color color, bool emission = false)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[MiniMap] Shader '{shaderName}' not found; using Standard for {name}.");
                shader = Shader.Find("Standard");
            }
            mat = new Material(shader) { name = name };
            mat.SetColor("_Color", color);
            if (emission && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", color * 0.6f);
            }
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // ------------------------------------------------------------------ serialized field helpers

        static void Set(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[MiniMap] Field '{field}' not found on {target.GetType().Name}."); return; }
            p.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Set(Object target, string field, int enumValue)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) { Debug.LogError($"[MiniMap] Field '{field}' not found on {target.GetType().Name}."); return; }
            p.enumValueIndex = enumValue;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetLayerMask(Object target, string field, int mask)
        {
            var so = new SerializedObject(target);
            var p = so.FindProperty(field);
            if (p == null) return;
            p.intValue = mask;
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
