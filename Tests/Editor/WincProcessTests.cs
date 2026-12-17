using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityWinc.Tests
{
    public class WincProcessTests
    {
        private string m_Root;
        private string m_ProjectRoot;

        [SetUp]
        public void SetUp()
        {
            m_Root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            m_ProjectRoot = Directory.CreateDirectory(Path.Combine(m_Root, "Unity 项目")).FullName;
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(m_Root, true);
        }

        [TestCase(null)]
        [TestCase("")]
        public void ProjectOnlyNormalizesRootIncludesSeparatorAndOmitsPosition(string filePath)
        {
            Assert.That(WincProcess.TryBuildArguments(Path.Combine(m_ProjectRoot, "."), filePath, 12, 4,
                UnexpectedPackageLookup, out var arguments), Is.True);
            Assert.That(arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot)));
        }

        [Test]
        public void WhitespaceFilePathIsRejected()
        {
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, "   ", 1, 1,
                UnexpectedPackageLookup, out var arguments), Is.False);
            Assert.That(arguments, Is.Null);
        }

        [TestCase(-1, -1, "")]
        [TestCase(-1, 0, "")]
        [TestCase(-1, 4, "")]
        [TestCase(0, -1, "")]
        [TestCase(0, 0, "")]
        [TestCase(0, 4, "")]
        [TestCase(1, -1, ":1")]
        [TestCase(12, -1, ":12")]
        [TestCase(12, 0, ":12")]
        [TestCase(12, 4, ":12:4")]
        [TestCase(999999999, 999999999, ":999999999:999999999")]
        [TestCase(1000000000, 4, "")]
        [TestCase(12, 1000000000, ":12")]
        [TestCase(int.MaxValue, int.MaxValue, "")]
        public void FileArgumentsIncludeOnlyValidOneBasedPositions(int line, int column, string suffix)
        {
            var path = CreateFile("Unity 项目/Assets/Game Scripts/角色.cs");
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, "Assets/Game Scripts/角色.cs", line, column,
                UnexpectedPackageLookup, out var arguments), Is.True);
            Assert.That(arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot) + " " + QuotePath(path + suffix)));
        }

        [TestCase(@"C:\Project space\角色.cs", "\"C:\\Project space\\角色.cs\"")]
        [TestCase("a\"b", "\"a\\\"b\"")]
        [TestCase("a\\\\\"b", "\"a\\\\\\\\\\\"b\"")]
        [TestCase(@"C:\Folder with space\\", "\"C:\\Folder with space\\\\\\\\\"")]
        [TestCase(@"\\server\share\项目\", "\"\\\\server\\share\\项目\\\\\"")]
        public void QuotesWindowsArguments(string value, string expected)
        {
            Assert.That(WincProcess.QuoteArgument(value, true), Is.EqualTo(expected));
        }

        [TestCase("/Unity 项目/角色.cs", "\"/Unity 项目/角色.cs\"")]
        [TestCase("it's a \"file\"", "\"it's a \\\"file\\\"\"")]
        [TestCase(@"a\\b\", "\"a\\\\\\\\b\\\\\"")]
        public void QuotesUnixMonoArguments(string value, string expected)
        {
            Assert.That(WincProcess.QuoteArgument(value, false), Is.EqualTo(expected));
        }

        [Test]
        public void MissingAssetFailsInsteadOfOpeningOnlyTheProject()
        {
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, "Assets/Missing.cs", 1, 1,
                UnexpectedPackageLookup, out var arguments), Is.False);
            Assert.That(arguments, Is.Null);
        }

        [TestCase("Packages/manifest.json")]
        [TestCase("Packages/packages-lock.json")]
        public void OpensRelativeFilesAtThePackagesRoot(string assetPath)
        {
            var path = CreateFile("Unity 项目/" + assetPath);
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, assetPath, 0, 0,
                UnexpectedPackageLookup, out var arguments), Is.True);
            Assert.That(arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot) + " " + QuotePath(path)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ResolvesLogicalAndMissingAbsolutePackagePaths(bool absolute)
        {
            const string assetPath = "Packages/com.example.tools/Editor/Tool.cs";
            var physicalFile = CreateFile("Package Cache/com.example.tools@1.0.0/Editor/Tool.cs");
            var resolvedRoot = Path.Combine(m_Root, "Package Cache", "com.example.tools@1.0.0");
            if (!absolute)
                CreateFile("Unity 项目/" + assetPath);

            var requestedPath = absolute ? Path.Combine(m_ProjectRoot, assetPath) : assetPath;
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, requestedPath, 8, 3,
                path =>
                {
                    Assert.That(path, Is.EqualTo(assetPath));
                    return resolvedRoot;
                }, out var arguments), Is.True);
            Assert.That(arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot) + " " + QuotePath(physicalFile + ":8:3")));
        }

        [Test]
        public void KeepsAnExistingAbsolutePackagePath()
        {
            var path = CreateFile("Unity 项目/Packages/com.example.tools/Editor/Tool.cs");
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, path, 0, 0,
                UnexpectedPackageLookup, out var arguments), Is.True);
            Assert.That(arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot) + " " + QuotePath(path)));
        }

        [TestCase(null)]
        [TestCase("Not installed")]
        public void PackageFileMustExistOnDisk(string packageDirectory)
        {
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, "Packages/com.example.tools/Missing.cs", 0, 0,
                _ => packageDirectory == null ? null : Path.Combine(m_Root, packageDirectory),
                out var arguments), Is.False);
            Assert.That(arguments, Is.Null);
        }

        [TestCase("Unity 项目 backup/Packages/com.example.tools/Tool.cs")]
        [TestCase("Unity 项目/PackagesBackup/com.example.tools/Tool.cs")]
        public void SimilarPrefixesDoNotTriggerPackageLookup(string path)
        {
            Assert.That(WincProcess.TryBuildArguments(m_ProjectRoot, Path.Combine(m_Root, path), 0, 0,
                UnexpectedPackageLookup, out _), Is.False);
        }

        [Test]
        public void PrepareLaunchNormalizesWindowsBinWrapperAndConfiguresStartInfo()
        {
            var rootExe = CreateFile("WincInstall/winc.exe");
            var wrapper = CreateFile("WincInstall/bin/winc");
            var script = CreateFile("Unity 项目/Assets/Player.cs");
            ProcessStartInfo captured = null;
            var process = new WincProcess(wrapper, info =>
            {
                captured = info;
                return true;
            });

            Assert.That(process.TryPrepareLaunch(m_ProjectRoot, "Assets/Player.cs", 42, 7,
                RuntimePlatform.WindowsEditor, UnexpectedPackageLookup, out var startInfo, out var error), Is.True);
            Assert.That(error, Is.Null);
            Assert.That(process.StartPrepared(startInfo), Is.True);

            Assert.That(captured, Is.Not.Null);
            Assert.That(captured.FileName, Is.EqualTo(rootExe));
            Assert.That(captured.WorkingDirectory, Is.EqualTo(m_ProjectRoot));
            Assert.That(captured.UseShellExecute, Is.False);
            Assert.That(captured.CreateNoWindow, Is.True);
            Assert.That(captured.Arguments, Is.EqualTo("-- " + QuotePath(m_ProjectRoot) + " " + QuotePath(script + ":42:7")));
        }

        [Test]
        public void StartPreparedReportsNullReturnAndWin32Exception()
        {
            var startInfo = new ProcessStartInfo { FileName = "winc.exe", Arguments = "-- \"C:\\Proj\"" };

            var nullProcess = new WincProcess("winc.exe", _ => false);
            LogAssert.Expect(LogType.Error, "[Winc] Process.Start did not return a process.");
            Assert.That(nullProcess.StartPrepared(startInfo), Is.False);

            var throwingProcess = new WincProcess("winc.exe", _ => throw new Win32Exception("Access denied"));
            LogAssert.Expect(LogType.Error, "[Winc] Failed to open the project: Access denied");
            Assert.That(throwingProcess.StartPrepared(startInfo), Is.False);
        }

        private static string UnexpectedPackageLookup(string path)
        {
            throw new AssertionException($"Unexpected package lookup for '{path}'.");
        }

        private static string QuotePath(string path)
        {
            return "\"" + path + "\"";
        }

        private string CreateFile(string relativePath)
        {
            var path = Path.GetFullPath(Path.Combine(m_Root, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "");
            return path;
        }
    }
}
