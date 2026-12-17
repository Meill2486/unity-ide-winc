using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Unity.VisualStudio.Editor;
using Unity.CodeEditor;
using UnityEditor;
using UnityEngine;

namespace UnityWinc
{
    internal sealed class WincExternalCodeEditor : IExternalCodeEditor
    {
        private static readonly WincDiscovery s_Discovery = new WincDiscovery();
        private static readonly Lazy<IGenerator> s_Generator = new Lazy<IGenerator>(WincProjectSync.CreateSdkStyleGeneration);
        private static readonly HashSet<string> s_TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".cs", ".csx", ".shader", ".compute", ".cginc", ".hlsl", ".glsl", ".glslinc", ".wgsl",
            ".uxml", ".uss", ".asmdef", ".asmref", ".rsp", ".json", ".xml", ".txt",
            ".md", ".markdown", ".yml", ".yaml", ".toml", ".ini", ".cfg", ".props",
            ".targets", ".editorconfig", ".gitignore", ".gitattributes"
        };

        private readonly WincProjectSync m_ProjectSync;
        private readonly Func<string, WincProcess> m_ProcessFactory;
        private readonly Func<string> m_GetProjectRoot;
        private readonly Func<string, string> m_ResolvePackageRoot;
        private readonly RuntimePlatform m_Platform;
        private readonly Action m_SyncProjectConfig;
        private WincProcess m_Process;
        private WincPreferences m_Preferences;

        private WincExternalCodeEditor() : this(s_Generator)
        {
        }

        internal WincExternalCodeEditor(
            Lazy<IGenerator> generator,
            Func<string, WincProcess> processFactory = null,
            Func<string> getProjectRoot = null,
            Func<string, string> resolvePackageRoot = null,
            RuntimePlatform? platform = null,
            Action syncProjectConfig = null)
        {
            m_ProcessFactory = processFactory ?? CreateProcessDefault;
            m_GetProjectRoot = getProjectRoot ?? GetProjectRootDefault;
            m_ResolvePackageRoot = resolvePackageRoot ?? ResolvePackageRootDefault;
            m_Platform = platform ?? Application.platform;
            m_SyncProjectConfig = syncProjectConfig ?? SyncProjectConfigIfEnabled;
            m_ProjectSync = new WincProjectSync(generator, m_SyncProjectConfig);
        }

        [InitializeOnLoadMethod]
#pragma warning disable IDE0051
        private static void Register()
        {
            var editor = new WincExternalCodeEditor();
            CodeEditor.Register(editor);
            if (CodeEditor.CurrentEditor is WincExternalCodeEditor)
                editor.m_SyncProjectConfig?.Invoke();
        }
#pragma warning restore IDE0051

        public CodeEditor.Installation[] Installations => s_Discovery.GetInstallations();

        public bool TryGetInstallationForPath(string editorPath, out CodeEditor.Installation installation)
            => s_Discovery.TryGetInstallationForPath(editorPath, out installation);

        public void Initialize(string editorInstallationPath)
        {
            if (string.IsNullOrWhiteSpace(editorInstallationPath))
            {
                m_Process = null;
                return;
            }

            // Unity passes the raw stored editor path to Initialize; keep the normalized executable when valid.
            var resolvedPath = WincDiscovery.TryGetInstallationForPath(editorInstallationPath, m_Platform, out var installation)
                ? installation.Path
                : editorInstallationPath;
            m_Process = m_ProcessFactory(resolvedPath);
        }

        public bool OpenProject(string filePath = "", int line = -1, int column = -1)
        {
            if (m_Process == null)
            {
                Debug.LogError("[Winc] Select a Winc installation in Preferences > External Tools.");
                return false;
            }

            if (!string.IsNullOrEmpty(filePath) && !ShouldOpenInWinc(filePath))
                return false;

            // Validate executable and file path before triggering project generation.
            if (!m_Process.TryPrepareLaunch(m_GetProjectRoot(), filePath, line, column, m_Platform,
                m_ResolvePackageRoot, out var startInfo, out var errorMessage))
            {
                Debug.LogError(errorMessage);
                return false;
            }

            if (!m_ProjectSync.EnsureSolutionGenerated())
                m_SyncProjectConfig?.Invoke();
            return m_Process.StartPrepared(startInfo);
        }

        internal bool ShouldOpenInWinc(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            var extension = Path.GetExtension(filePath);
            return !string.IsNullOrEmpty(extension) && s_TextExtensions.Contains(extension);
        }

        public void SyncAll() => m_ProjectSync.SyncAll();

        public void SyncIfNeeded(string[] addedFiles, string[] deletedFiles, string[] movedFiles,
            string[] movedFromFiles, string[] importedFiles)
        {
            m_ProjectSync.SyncIfNeeded(addedFiles, deletedFiles, movedFiles, movedFromFiles, importedFiles);
        }

        public void OnGUI()
        {
            m_Preferences ??= new WincPreferences(m_ProjectSync.Generator, SyncAll, m_SyncProjectConfig);
            m_Preferences.OnGUI(ConflictingSolutionPath);
        }

        internal string ConflictingSolutionPath => m_ProjectSync.ConflictingSolutionPath;

        private void SyncProjectConfigIfEnabled()
        {
            if (!WincPreferences.SyncConfigExclusions)
                return;

            WincProjectConfigSync.Sync(m_GetProjectRoot());
        }

        private static WincProcess CreateProcessDefault(string path) => new WincProcess(path);
        private static string GetProjectRootDefault() => Directory.GetParent(Application.dataPath).FullName;
        private static string ResolvePackageRootDefault(string path) => UnityEditor.PackageManager.PackageInfo.FindForAssetPath(path)?.resolvedPath;
    }
}
