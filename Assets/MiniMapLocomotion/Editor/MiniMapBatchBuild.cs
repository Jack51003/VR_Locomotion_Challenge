using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MiniMapLocomotion.EditorTools
{
    /// <summary>
    /// Headless one-shot: configure layers/physics, add the mini-map rig (and a demo T-bridge) to
    /// ParkourChallenge if it isn't there yet, save the scene, and build the Quest APK.
    ///   Unity.exe -batchmode -quit -projectPath &lt;path&gt; -buildTarget Android -executeMethod MiniMapLocomotion.EditorTools.MiniMapBatchBuild.SetupAndBuild
    /// </summary>
    public static class MiniMapBatchBuild
    {
        const string ScenePath = "Assets/Scenes/ParkourChallenge.unity";

        public static void SetupAndBuild()
        {
            MiniMapSetupMenu.ConfigureLayersAndPhysics();

            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (Object.FindAnyObjectByType<PlayerWorldSynchronizer>() == null)
            {
                MiniMapSetupMenu.CreateRig();
                if (Object.FindAnyObjectByType<InteractableCourseObject>() == null)
                    MiniMapSetupMenu.CreateDemoTBridge();
                Debug.Log("[MiniMapBatch] Rig and demo T-bridge added to " + ScenePath);
            }
            else
            {
                Debug.Log("[MiniMapBatch] Rig already present, scene left as is.");
            }
            MiniMapSetupMenu.UpgradeRig();
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();

            QuestOpenXRSetup.BuildApk();
        }
    }
}
