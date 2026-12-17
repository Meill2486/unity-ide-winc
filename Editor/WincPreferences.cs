using System;
using Microsoft.Unity.VisualStudio.Editor;
using UnityEditor;
using UnityEngine;

namespace UnityWinc
{
    internal sealed class WincPreferences
    {
        internal const string SyncConfigExclusionsKey = "unity_winc_sync_config_exclusions";

        private static readonly GUIContent s_SyncConfigLabel = new GUIContent(
            "Sync .winc/config.json exclusions",
            "Appends Unity-generated directories (such as Library/, Temp/, Logs/, Obj/, and *.meta) to project-level .winc/config.json files.exclude without overwriting existing entries.");

        private readonly IGenerator m_Generator;
        private readonly Action m_SyncAll;
        private readonly Action m_SyncProjectConfig;
        private readonly string m_Version;

        internal static bool SyncConfigExclusions
        {
            get => EditorPrefs.GetBool(SyncConfigExclusionsKey, true);
            set => EditorPrefs.SetBool(SyncConfigExclusionsKey, value);
        }

        internal WincPreferences(IGenerator generator, Action syncAll, Action syncProjectConfig = null)
        {
            m_Generator = generator;
            m_SyncAll = syncAll;
            m_SyncProjectConfig = syncProjectConfig;
            m_Version = UnityEditor.PackageManager.PackageInfo.FindForAssembly(GetType().Assembly)?.version;
        }

        internal void OnGUI(string conflictingSolutionPath)
        {
            if (!string.IsNullOrEmpty(m_Version))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.FlexibleSpace();
                    GUILayout.Label($"Winc {m_Version}");
                }
            }

            var syncExclusions = SyncConfigExclusions;
            var updatedSyncExclusions = EditorGUILayout.Toggle(s_SyncConfigLabel, syncExclusions);
            if (updatedSyncExclusions != syncExclusions)
            {
                SyncConfigExclusions = updatedSyncExclusions;
                if (updatedSyncExclusions)
                    m_SyncProjectConfig?.Invoke();
            }

            if (m_Generator == null)
            {
                EditorGUILayout.HelpBox(
                    "SDK-style project generation is unavailable in the installed Visual Studio Editor package. File navigation is available.",
                    MessageType.Warning);
                return;
            }

            if (conflictingSolutionPath != null)
                EditorGUILayout.HelpBox(
                    $"Project sync is paused to protect '{conflictingSolutionPath}'. Back up and remove the .sln file to generate a .slnx file.",
                    MessageType.Warning);

            var provider = m_Generator.AssemblyNameProvider;
            EditorGUILayout.LabelField("Generate .csproj files for:");
            using (new EditorGUI.IndentLevelScope())
            {
                DrawToggle(provider, ProjectGenerationFlag.Embedded, "Embedded packages");
                DrawToggle(provider, ProjectGenerationFlag.Local, "Local packages");
                DrawToggle(provider, ProjectGenerationFlag.Registry, "Registry packages");
                DrawToggle(provider, ProjectGenerationFlag.Git, "Git packages");
                DrawToggle(provider, ProjectGenerationFlag.BuiltIn, "Built-in packages");
                DrawToggle(provider, ProjectGenerationFlag.LocalTarBall, "Local tarball packages");
                DrawToggle(provider, ProjectGenerationFlag.Unknown, "Packages from unknown sources");

                // SDK-style generation uses a masking subclass until 2.0.28.
                if (provider.GetType() == typeof(AssemblyNameProvider))
                    DrawToggle(provider, ProjectGenerationFlag.PlayerAssemblies, "Player projects");

                if (GUI.Button(EditorGUI.IndentedRect(EditorGUILayout.GetControlRect()), "Regenerate project files"))
                    m_SyncAll();
            }
        }

        private static void DrawToggle(IAssemblyNameProvider provider, ProjectGenerationFlag flag, string label)
        {
            var enabled = provider.ProjectGenerationFlag.HasFlag(flag);
            if (EditorGUILayout.Toggle(label, enabled) != enabled)
                provider.ToggleProjectGeneration(flag);
        }
    }
}
