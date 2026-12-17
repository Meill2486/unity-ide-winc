using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Unity.VisualStudio.Editor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityWinc.Tests
{
    public class WincProjectSyncTests
    {
        private string m_Root;
        private string m_ProjectRoot;
        private string m_EditorExecutable;
        private string m_ScriptRelativePath;
        private RecordingGenerator m_Generator;
        private List<ProcessStartInfo> m_Launches;
        private int m_ConfigSyncCalls;
        private WincExternalCodeEditor m_Editor;

        [SetUp]
        public void SetUp()
        {
            m_Root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "winc-sync-" + Guid.NewGuid().ToString("N"))).FullName;
            m_ProjectRoot = Directory.CreateDirectory(Path.Combine(m_Root, "Project")).FullName;
            m_EditorExecutable = CreateFile("Winc/winc.exe");
            m_ScriptRelativePath = "Assets/Script.cs";
            CreateFile("Project/" + m_ScriptRelativePath);
            m_Generator = new RecordingGenerator(Path.Combine(m_ProjectRoot, "Project.slnx"));
            m_Launches = new List<ProcessStartInfo>();
            m_ConfigSyncCalls = 0;
            m_Editor = CreateEditor(new Lazy<IGenerator>(() => m_Generator));
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(m_Root, recursive: true);
        }

        [TestCase("Script.cs", true)]
        [TestCase("Lighting.shader", true)]
        [TestCase("Fragment.glsl", true)]
        [TestCase("Compute.wgsl", true)]
        [TestCase("Game.asmdef", true)]
        [TestCase("config.toml", true)]
        [TestCase("settings.JSON", true)]
        [TestCase(".gitignore", true)]
        [TestCase("Level.unity", false)]
        [TestCase("Player.prefab", false)]
        [TestCase("Settings.asset", false)]
        [TestCase("Screenshot.png", false)]
        [TestCase("Texture.jpg", false)]
        [TestCase("Model.fbx", false)]
        [TestCase("Plugin.DLL", false)]
        public void FiltersFilesForNavigation(string fileName, bool expected)
        {
            Assert.That(m_Editor.ShouldOpenInWinc("Assets/" + fileName), Is.EqualTo(expected));
        }

        [Test]
        public void InstantiatesSdkStyleGeneratorFromVisualStudioEditor()
        {
            var generator = WincProjectSync.CreateSdkStyleGeneration();

            Assert.That(generator, Is.Not.Null);
            Assert.That(generator.GetType().Name, Is.EqualTo("SdkStyleProjectGeneration"));
            Assert.That(Path.GetExtension(generator.SolutionFile()), Is.EqualTo(".slnx"));
        }

        [TestCase(false, 1)]
        [TestCase(true, 0)]
        public void OpeningProjectSyncsOnlyWhenSolutionIsMissing(bool hasSolution, int expectedSyncCalls)
        {
            if (hasSolution)
                File.WriteAllText(m_Generator.SolutionFile(), "<Solution />");

            m_Editor.Initialize(m_EditorExecutable);
            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 5, 2), Is.True);
            Assert.That(m_Generator.SyncCalls, Is.EqualTo(expectedSyncCalls));
            Assert.That(m_Launches.Count, Is.EqualTo(1));

            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 10, 1), Is.True);
            Assert.That(m_Generator.SyncCalls, Is.EqualTo(expectedSyncCalls));
            Assert.That(m_Launches.Count, Is.EqualTo(2));
        }

        [Test]
        public void MissingExecutableOrMissingFileDoesNotTriggerSync()
        {
            var missingExe = Path.Combine(m_Root, "missing", "winc.exe");
            m_Editor.Initialize(missingExe);
            LogAssert.Expect(LogType.Error, $"[Winc] Cannot find a Winc executable at '{missingExe}'.");
            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 5, 2), Is.False);
            Assert.That(m_Generator.SyncCalls, Is.Zero);
            Assert.That(m_ConfigSyncCalls, Is.Zero);

            m_Editor.Initialize(m_EditorExecutable);
            LogAssert.Expect(LogType.Error, "[Winc] Cannot find file 'Assets/DoesNotExist.cs'.");
            Assert.That(m_Editor.OpenProject("Assets/DoesNotExist.cs", 5, 2), Is.False);
            Assert.That(m_Generator.SyncCalls, Is.Zero);
            Assert.That(m_ConfigSyncCalls, Is.Zero);
        }

        [Test]
        public void InitializeNormalizesBinWrapperToRootExecutable()
        {
            var wrapper = CreateFile("Winc/bin/winc");
            m_Editor.Initialize(wrapper);

            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 7, 3), Is.True);
            Assert.That(m_Launches.Count, Is.EqualTo(1));
            Assert.That(m_Launches[0].FileName, Is.EqualTo(m_EditorExecutable));
        }

        [Test]
        public void SyncAllFollowedByOpenProjectInSameTickDoesNotSyncTwice()
        {
            m_Generator.WriteSolutionOnSync = false;
            m_Editor.Initialize(m_EditorExecutable);

            m_Editor.SyncAll();
            Assert.That(m_Editor.OpenProject(""), Is.True);
            Assert.That(m_Generator.SyncCalls, Is.EqualTo(1));
            Assert.That(m_Launches.Count, Is.EqualTo(1));
        }

        [Test]
        public void OpeningProjectStillNavigatesWithoutAGenerator()
        {
            m_Editor = CreateEditor(new Lazy<IGenerator>(() => null));
            m_Editor.Initialize(m_EditorExecutable);

            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 3, 1), Is.True);
            Assert.That(m_Launches.Count, Is.EqualTo(1));
        }

        [Test]
        public void IncrementalSyncWaitsForFirstFullSync()
        {
            m_Editor.SyncIfNeeded(new[] { "Added.cs" }, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<string>());

            Assert.That(m_Generator.IncrementalSyncCalls, Is.Zero);
            Assert.That(File.Exists(m_Generator.SolutionFile()), Is.False);

            m_Editor.Initialize(m_EditorExecutable);
            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 1, 1), Is.True);
            Assert.That(m_Generator.SyncCalls, Is.EqualTo(1));
        }

        [Test]
        public void IncrementalSyncForwardsAllChangesAndImports()
        {
            File.WriteAllText(m_Generator.SolutionFile(), "<Solution />");
            var imported = new[] { "Reimported.asmdef" };
            m_Editor.SyncIfNeeded(new[] { "Added.cs", "Moved.cs" }, new[] { "Deleted.cs" },
                new[] { "Moved.cs" }, new[] { "Original.cs" }, imported);

            Assert.That(m_Generator.IncrementalSyncCalls, Is.EqualTo(1));
            Assert.That(m_Generator.ChangedFiles, Is.EquivalentTo(new[] { "Added.cs", "Deleted.cs", "Moved.cs", "Original.cs" }));
            Assert.That(m_Generator.ImportedFiles, Is.SameAs(imported));
        }

        [Test]
        public void SolutionConflictProtectsExistingFileAndAllowsSyncAfterRemoval()
        {
            var sibling = Path.ChangeExtension(m_Generator.SolutionFile(), ".sln");
            var contents = new byte[] { 0xEF, 0xBB, 0xBF, 0x41, 0x0D, 0x0A };
            File.WriteAllBytes(sibling, contents);

            Assert.That(m_Editor.ConflictingSolutionPath, Is.EqualTo(sibling));
            LogAssert.Expect(LogType.Warning,
                $"[Winc] Project sync paused to protect '{sibling}'. Back it up and remove it to generate a .slnx file.");

            m_Editor.Initialize(m_EditorExecutable);
            Assert.That(m_Editor.OpenProject(m_ScriptRelativePath, 5, 2), Is.True);
            Assert.That(m_Launches.Count, Is.EqualTo(1));

            File.WriteAllText(m_Generator.SolutionFile(), "<Solution />");
            m_Editor.SyncAll();
            m_Editor.SyncIfNeeded(new[] { "Changed.cs" }, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<string>());
            LogAssert.NoUnexpectedReceived();

            Assert.That(m_Generator.SyncCalls, Is.Zero);
            Assert.That(m_Generator.IncrementalSyncCalls, Is.Zero);
            Assert.That(File.ReadAllBytes(sibling), Is.EqualTo(contents));

            File.Move(sibling, Path.Combine(m_Root, "Backup.sln"));
            Assert.That(m_Editor.ConflictingSolutionPath, Is.Null);
            m_Editor.SyncAll();
            m_Editor.SyncIfNeeded(new[] { "Changed.cs" }, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<string>(), Array.Empty<string>());

            Assert.That(m_Generator.SyncCalls, Is.EqualTo(1));
            Assert.That(m_Generator.IncrementalSyncCalls, Is.EqualTo(1));
        }

        private WincExternalCodeEditor CreateEditor(Lazy<IGenerator> generator)
        {
            return new WincExternalCodeEditor(
                generator,
                processFactory: path => new WincProcess(path, info =>
                {
                    m_Launches.Add(info);
                    return true;
                }),
                getProjectRoot: () => m_ProjectRoot,
                resolvePackageRoot: _ => null,
                platform: RuntimePlatform.WindowsEditor,
                syncProjectConfig: () => m_ConfigSyncCalls++);
        }

        private string CreateFile(string relativePath)
        {
            var path = Path.GetFullPath(Path.Combine(m_Root, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "");
            return path;
        }

        private sealed class RecordingGenerator : IGenerator
        {
            private readonly string m_SolutionPath;

            public RecordingGenerator(string solutionPath)
            {
                m_SolutionPath = solutionPath;
            }

            public bool WriteSolutionOnSync { get; set; } = true;
            public int SyncCalls { get; private set; }
            public int IncrementalSyncCalls { get; private set; }
            public string[] ChangedFiles { get; private set; }
            public IEnumerable<string> ImportedFiles { get; private set; }
            public string ProjectDirectory => Path.GetDirectoryName(m_SolutionPath);
            public IAssemblyNameProvider AssemblyNameProvider => throw new NotSupportedException();

            public string SolutionFile() => m_SolutionPath;

            public bool HasSolutionBeenGenerated() => File.Exists(m_SolutionPath);

            public bool IsSupportedFile(string path) =>
                Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".fbx" or ".dll";

            public void Sync()
            {
                SyncCalls++;
                if (WriteSolutionOnSync)
                    File.WriteAllText(m_SolutionPath, "<Solution />");
            }

            public bool SyncIfNeeded(IEnumerable<string> affectedFiles, IEnumerable<string> reimportedFiles)
            {
                IncrementalSyncCalls++;
                ChangedFiles = affectedFiles.ToArray();
                ImportedFiles = reimportedFiles;
                if (WriteSolutionOnSync)
                    File.WriteAllText(m_SolutionPath, "<Solution />");
                return true;
            }
        }
    }
}
