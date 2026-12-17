using System;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using NUnit.Framework;
using UnityEngine;

namespace UnityWinc.Tests
{
    public class WincDiscoveryTests
    {
        private static readonly byte[] ElfHeader = { 0x7f, (byte)'E', (byte)'L', (byte)'F' };
        private string m_Root;

        [SetUp]
        public void SetUp()
        {
            m_Root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(m_Root, true);
        }

        [Test]
        public void WindowsFindsRegistryStandardScoopAndPathLocations()
        {
            var userAppPath = CreateFile("UserAppPath/winc.exe");
            var nsisInstall = CreateFile("Custom 位置/winc.exe");
            var machine64 = CreateFile("Machine64/winc.exe");
            var machine32 = CreateFile("Machine32/winc.exe");
            var local = CreateFile("LOCALAPPDATA/Programs/winc/winc.exe");
            var programW6432 = CreateFile("ProgramW6432/winc/winc.exe");
            var programFiles = CreateFile("ProgramFiles/winc/winc.exe");
            var scoopApp = CreateFile("Home/scoop/apps/winc/current/winc.exe");
            var scoopShim = CreateFile("Home/scoop/shims/winc.exe");
            var pathInstall = CreateFile("PathInstall/winc.exe");
            CreateFile("PathInstall/bin/winc.cmd");
            CreateFile("PathInstall/bin/winc");

            string ReadRegistry(RegistryHive hive, RegistryView view, string subKey, string valueName)
            {
                if (hive == RegistryHive.CurrentUser && valueName == "InstallDir")
                    return " \"" + Path.GetDirectoryName(nsisInstall) + "\" ";
                if (hive == RegistryHive.CurrentUser && valueName == "")
                    return userAppPath;
                if (hive == RegistryHive.LocalMachine && view == RegistryView.Registry64)
                    return machine64;
                if (hive == RegistryHive.LocalMachine && view == RegistryView.Registry32)
                    return machine32;
                return null;
            }

            string GetEnv(string name)
            {
                return name switch
                {
                    "LOCALAPPDATA" => Path.Combine(m_Root, "LOCALAPPDATA"),
                    "ProgramW6432" => Path.Combine(m_Root, "ProgramW6432"),
                    "ProgramFiles" => Path.Combine(m_Root, "ProgramFiles"),
                    "PATH" => ";relative\\bin; \"" + Path.Combine(m_Root, "PathInstall", "bin") + "\" ;",
                    _ => null
                };
            }

            var installations = WincDiscovery.GetInstallations(RuntimePlatform.WindowsEditor,
                ReadRegistry, GetEnv, Path.Combine(m_Root, "Home"), null);

            CollectionAssert.AreEquivalent(
                new[] { userAppPath, nsisInstall, machine64, machine32, local, programW6432, programFiles, scoopApp, scoopShim, pathInstall },
                installations.Select(installation => installation.Path));
            Assert.That(installations.All(installation => installation.Name == "Winc"), Is.True);
        }

        [Test]
        public void WindowsDeduplicatesNormalizedPathsIgnoringCase()
        {
            var executable = CreateFile("LOCALAPPDATA/Programs/winc/winc.exe");
            CreateFile("LOCALAPPDATA/Programs/winc/bin/winc.cmd");

            var installations = WincDiscovery.GetInstallations(RuntimePlatform.WindowsEditor,
                (hive, _, _, valueName) => hive == RegistryHive.CurrentUser && valueName == "InstallDir"
                    ? Path.Combine(m_Root, "LOCALAPPDATA", "Programs", "winc", ".")
                    : null,
                name => name switch
                {
                    "LOCALAPPDATA" => Path.Combine(m_Root, "localappdata"),
                    "PATH" => Path.Combine(m_Root, "LOCALAPPDATA", "Programs", "winc", "bin"),
                    _ => null
                }, null, null);

            Assert.That(installations.Select(installation => installation.Path), Is.EqualTo(new[] { executable }));
        }

        [TestCase("winc.exe", true)]
        [TestCase("Winc.EXE", true)]
        [TestCase("uninstall.exe", false)]
        [TestCase("winc-pty.exe", false)]
        [TestCase("OpenConsole.exe", false)]
        [TestCase("winc.cmd", false)]
        [TestCase("winc", false)]
        public void WindowsManualSelectionChecksExecutableName(string fileName, bool accepted)
        {
            var path = CreateFile("Portable Winc/" + fileName);
            Assert.That(WincDiscovery.TryGetInstallationForPath(path, RuntimePlatform.WindowsEditor,
                out var installation), Is.EqualTo(accepted));
            if (accepted)
                Assert.That(installation.Path, Is.EqualTo(path));
        }

        [TestCase("bin/winc")]
        [TestCase("bin/winc.cmd")]
        [TestCase("BIN/WINC.CMD")]
        public void WindowsWrapperInBinDirectoryResolvesToRootExecutable(string wrapperRelativePath)
        {
            var rootExecutable = CreateFile("Installed/winc.exe");
            var wrapper = CreateFile("Installed/" + wrapperRelativePath);

            Assert.That(WincDiscovery.TryGetInstallationForPath(wrapper, RuntimePlatform.WindowsEditor,
                out var installation), Is.True);
            Assert.That(installation.Path, Is.EqualTo(rootExecutable));
        }

        [Test]
        public void WindowsWrapperWithoutParentExecutableIsRejected()
        {
            var orphanWrapper = CreateFile("Broken/bin/winc.cmd");
            var wrongParent = CreateFile("Other/scripts/winc.cmd");
            CreateFile("Other/winc.exe");

            Assert.That(WincDiscovery.TryGetInstallationForPath(orphanWrapper, RuntimePlatform.WindowsEditor, out _), Is.False);
            Assert.That(WincDiscovery.TryGetInstallationForPath(wrongParent, RuntimePlatform.WindowsEditor, out _), Is.False);
        }

        [Test]
        public void MissingMalformedOrDriveRelativeExecutableIsRejected()
        {
            Assert.That(WincDiscovery.TryGetInstallationForPath(Path.Combine(m_Root, "winc.exe"),
                RuntimePlatform.WindowsEditor, out _), Is.False);
            Assert.That(WincDiscovery.TryGetInstallationForPath("invalid\0/winc.exe",
                RuntimePlatform.WindowsEditor, out _), Is.False);
            Assert.That(WincDiscovery.TryGetInstallationForPath("C:winc.exe",
                RuntimePlatform.WindowsEditor, out _), Is.False);
        }

        [Test]
        public void MacProbesBundlesAndSymlinkLocations()
        {
            var systemLower = CreateFile("system/Applications/winc.app/Contents/MacOS/winc");
            var userUpper = CreateFile("home/Applications/Winc.app/Contents/MacOS/winc");
            var usrLocal = CreateFile("system/usr/local/bin/winc");
            var homebrew = CreateFile("system/opt/homebrew/bin/winc");

            var installations = WincDiscovery.GetInstallations(RuntimePlatform.OSXEditor, null, null,
                Path.Combine(m_Root, "home"), Path.Combine(m_Root, "system"));

            Assert.That(installations.Length, Is.EqualTo(4));
            CollectionAssert.AreEquivalent(
                new[] { systemLower, userUpper, usrLocal, homebrew }.Select(p => p.ToLowerInvariant()),
                installations.Select(installation => installation.Path.ToLowerInvariant()));
        }

        [Test]
        public void MacManualSelectionResolvesBundleAndRejectsShebangWrapper()
        {
            var bundle = Path.Combine(m_Root, "Winc Custom.app");
            var executable = CreateFile("Winc Custom.app/Contents/MacOS/winc");
            var shellWrapper = CreateFile("bin/winc");
            File.WriteAllText(shellWrapper, "#!/usr/bin/env sh\n");
            var emptyBundle = Directory.CreateDirectory(Path.Combine(m_Root, "Empty.app")).FullName;

            Assert.That(WincDiscovery.TryGetInstallationForPath(bundle + Path.DirectorySeparatorChar,
                RuntimePlatform.OSXEditor, out var installation), Is.True);
            Assert.That(installation.Path, Is.EqualTo(executable));
            Assert.That(WincDiscovery.TryGetInstallationForPath(executable, RuntimePlatform.OSXEditor,
                out installation), Is.True);
            Assert.That(installation.Path, Is.EqualTo(executable));
            Assert.That(WincDiscovery.TryGetInstallationForPath(shellWrapper, RuntimePlatform.OSXEditor, out _), Is.False);
            Assert.That(WincDiscovery.TryGetInstallationForPath(emptyBundle, RuntimePlatform.OSXEditor, out _), Is.False);
        }

        [Test]
        public void LinuxProbesNativeBinariesAndExcludesShellWrapper()
        {
            var system = CreateFile("system/usr/bin/winc", ElfHeader);
            var local = CreateFile("system/usr/local/bin/winc", ElfHeader);
            var wrapper = CreateFile("home/.local/bin/winc");
            File.WriteAllText(wrapper, "#!/bin/sh\n");

            var installations = WincDiscovery.GetInstallations(RuntimePlatform.LinuxEditor, null, null,
                Path.Combine(m_Root, "home"), Path.Combine(m_Root, "system"));

            Assert.That(installations.Select(installation => installation.Path), Is.EqualTo(new[] { system, local }));
            Assert.That(WincDiscovery.TryGetInstallationForPath(wrapper, RuntimePlatform.LinuxEditor, out _), Is.False);
        }

        [TestCase("winc", true, true)]
        [TestCase("Winc.AppImage", true, true)]
        [TestCase("Winc-0.3.601-linux-x86_64.AppImage", true, true)]
        [TestCase("winc_0.3.601_aarch64.appimage", true, true)]
        [TestCase("Winc.appimage", false, false)]
        [TestCase("winc-pty", true, false)]
        [TestCase("WincFork.AppImage", true, false)]
        [TestCase("other-tool", true, false)]
        public void LinuxManualSelectionChecksNameAndElfHeader(string fileName, bool isElf, bool accepted)
        {
            var path = CreateFile(fileName, isElf ? ElfHeader : new byte[] { 0x7f, (byte)'E' });
            Assert.That(WincDiscovery.TryGetInstallationForPath(path, RuntimePlatform.LinuxEditor,
                out var installation), Is.EqualTo(accepted));
            if (accepted)
                Assert.That(installation.Path, Is.EqualTo(path));
        }

        private string CreateFile(string relativePath, byte[] contents = null)
        {
            var path = Path.GetFullPath(Path.Combine(m_Root, relativePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, contents ?? Array.Empty<byte>());
            return path;
        }
    }
}
