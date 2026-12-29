using System.IO;
using System.Linq;
using AI_NPC_Interactive;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AI_NPC_Interactive.Editor
{
    public static class NpcDemoSceneCreator
    {
        private const string Root = "Assets/AI_NPC_Interactive";
        private const string ConfigPath = Root + "/Config/NpcRuntimeConfig.asset";
        private const string ScenePath = Root + "/Scenes/NpcDemo.unity";

        [MenuItem("AI NPC/Create or Repair Demo Scene")]
        public static void CreateDemoScene()
        {
            EnsureFolder(Root);
            EnsureFolder(Root + "/Config");
            EnsureFolder(Root + "/Scenes");

            NpcRuntimeConfig config = AssetDatabase.LoadAssetAtPath<NpcRuntimeConfig>(ConfigPath);
            if (config == null)
            {
                config = ScriptableObject.CreateInstance<NpcRuntimeConfig>();
                AssetDatabase.CreateAsset(config, ConfigPath);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("AI NPC Interactive Demo");
            NpcDemoBootstrap bootstrap = root.AddComponent<NpcDemoBootstrap>();
            var serialized = new SerializedObject(bootstrap);
            serialized.FindProperty("config").objectReferenceValue = config;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.SaveScene(scene, ScenePath);

            EditorBuildSettingsScene[] current = EditorBuildSettings.scenes;
            EditorBuildSettingsScene[] updated = current
                .Where(entry => entry.path != ScenePath)
                .Concat(new[] { new EditorBuildSettingsScene(ScenePath, true) })
                .ToArray();
            EditorBuildSettings.scenes = updated;
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("AI NPC demo scene created at " + ScenePath + ". Open it and press Play.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path))
                return;
            string parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            string folder = Path.GetFileName(path);
            if (!string.IsNullOrEmpty(parent) && !AssetDatabase.IsValidFolder(parent))
                EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, folder);
        }
    }
}
