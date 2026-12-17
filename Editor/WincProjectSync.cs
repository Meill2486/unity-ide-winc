using System;
using System.IO;
using System.Linq;
using Microsoft.Unity.VisualStudio.Editor;
using UnityEditor;
using UnityEngine;

namespace UnityWinc
{
    internal sealed class WincProjectSync
    {
        private const string GeneratorTypeName = "Microsoft.Unity.VisualStudio.Editor.SdkStyleProjectGeneration";

        private readonly Lazy<IGenerator> m_Generator;
        private readonly Action m_OnPostSync;
        private bool m_LoggedSolutionConflict;
        private bool m_IsSyncing;
        private bool m_SyncedThisTick;

        internal WincProjectSync(Lazy<IGenerator> generator, Action onPostSync = null)
        {
            m_Generator = generator;
            m_OnPostSync = onPostSync;
        }

        internal IGenerator Generator => m_Generator.Value;

        internal string ConflictingSolutionPath
        {
            get
            {
                var solutionPath = m_Generator.Value?.SolutionFile();
                if (string.IsNullOrEmpty(solutionPath)
                    || !string.Equals(Path.GetExtension(solutionPath), ".slnx", StringComparison.OrdinalIgnoreCase))
                    return null;

                var sibling = Path.ChangeExtension(solutionPath, ".sln");
                return File.Exists(sibling) || Directory.Exists(sibling) ? sibling : null;
            }
        }

        internal bool EnsureSolutionGenerated()
        {
            if (m_SyncedThisTick || m_IsSyncing)
                return false;

            if (m_Generator.Value?.HasSolutionBeenGenerated() == false)
            {
                SyncAll();
                return true;
            }

            return false;
        }

        internal void SyncAll()
        {
            if (m_IsSyncing)
                return;

            m_IsSyncing = true;
            try
            {
                var generator = GetGeneratorForSync();
                if (generator != null)
                {
                    generator.Sync();
                    MarkSyncedThisTick();
                }

                m_OnPostSync?.Invoke();
            }
            finally
            {
                m_IsSyncing = false;
            }
        }

        internal void SyncIfNeeded(string[] addedFiles, string[] deletedFiles, string[] movedFiles,
            string[] movedFromFiles, string[] importedFiles)
        {
            if (m_IsSyncing)
                return;

            var generator = GetGeneratorForSync();
            if (generator == null || !generator.HasSolutionBeenGenerated())
                return;

            var changedFiles = (addedFiles ?? Array.Empty<string>())
                .Union(deletedFiles ?? Array.Empty<string>())
                .Union(movedFiles ?? Array.Empty<string>())
                .Union(movedFromFiles ?? Array.Empty<string>());

            m_IsSyncing = true;
            try
            {
                generator.SyncIfNeeded(changedFiles, importedFiles ?? Array.Empty<string>());
            }
            finally
            {
                m_IsSyncing = false;
            }
        }

        private void MarkSyncedThisTick()
        {
            if (m_SyncedThisTick)
                return;

            m_SyncedThisTick = true;
            EditorApplication.delayCall += ClearSyncedThisTick;
        }

        private void ClearSyncedThisTick()
        {
            m_SyncedThisTick = false;
        }

        private IGenerator GetGeneratorForSync()
        {
            // SDK-style generation in Visual Studio Editor 2.0.27+ deletes the sibling .sln.
            var conflict = ConflictingSolutionPath;
            if (conflict == null)
                return m_Generator.Value;

            if (!m_LoggedSolutionConflict)
            {
                m_LoggedSolutionConflict = true;
                Debug.LogWarning($"[Winc] Project sync paused to protect '{conflict}'. Back it up and remove it to generate a .slnx file.");
            }

            return null;
        }

        internal static IGenerator CreateSdkStyleGeneration()
        {
            try
            {
                var type = typeof(IGenerator).Assembly.GetType(GeneratorTypeName);
                if (type != null && typeof(IGenerator).IsAssignableFrom(type))
                    return (IGenerator)Activator.CreateInstance(type, nonPublic: true);
            }
            catch (Exception exception)
            {
                Debug.LogWarning($"[Winc] SDK-style project generation is unavailable: {exception.GetBaseException().Message}");
                return null;
            }

            Debug.LogWarning("[Winc] SDK-style project generation is unavailable in the installed Visual Studio Editor package.");
            return null;
        }
    }
}
