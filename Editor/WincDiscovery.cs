using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using Microsoft.Win32;
using Unity.CodeEditor;
using UnityEngine;

namespace UnityWinc
{
    public class WincDiscovery
    {
        private const string WindowsExecutable = "winc.exe";
        private const string WindowsCmdWrapper = "winc.cmd";
        private const string UnixExecutable = "winc";
        private const string AppPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\winc.exe";
        private const string NsisInstallKey = @"Software\DEEIX\winc";
        private static readonly string MacExecutable = Path.Combine("Contents", "MacOS", UnixExecutable);

        public CodeEditor.Installation[] GetInstallations()
        {
            return GetInstallations(Application.platform, ReadRegistryValue, Environment.GetEnvironmentVariable,
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "/");
        }

        internal static CodeEditor.Installation[] GetInstallations(RuntimePlatform platform,
            Func<RegistryHive, RegistryView, string, string, string> readRegistryValue,
            Func<string, string> getEnvironmentVariable,
            string homeDirectory, string systemRoot)
        {
            var results = new List<CodeEditor.Installation>();
            var paths = new HashSet<string>(platform == RuntimePlatform.LinuxEditor
                ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);

            void Add(string directory, string relativePath = null)
            {
                if (TryGetInstallationForPath(directory, platform, out var installation, relativePath)
                    && paths.Add(installation.Path))
                    results.Add(installation);
            }

            void AddRegistryPath(RegistryHive hive, RegistryView view, string subKey, string valueName, string relativePath = null)
            {
                var raw = UnquotePath(readRegistryValue?.Invoke(hive, view, subKey, valueName));
                if (!string.IsNullOrWhiteSpace(raw))
                    Add(raw, relativePath);
            }

            switch (platform)
            {
                case RuntimePlatform.WindowsEditor:
                    AddRegistryPath(RegistryHive.CurrentUser, RegistryView.Default, AppPathsKey, "");
                    AddRegistryPath(RegistryHive.CurrentUser, RegistryView.Default, NsisInstallKey, "InstallDir", WindowsExecutable);
                    AddRegistryPath(RegistryHive.LocalMachine, RegistryView.Registry64, AppPathsKey, "");
                    AddRegistryPath(RegistryHive.LocalMachine, RegistryView.Registry32, AppPathsKey, "");

                    var localAppData = getEnvironmentVariable?.Invoke("LOCALAPPDATA");
                    Add(localAppData, Path.Combine("Programs", "winc", WindowsExecutable));

                    var programW6432 = getEnvironmentVariable?.Invoke("ProgramW6432");
                    Add(programW6432, Path.Combine("winc", WindowsExecutable));

                    var programFiles = getEnvironmentVariable?.Invoke("ProgramFiles");
                    Add(programFiles, Path.Combine("winc", WindowsExecutable));

                    var userProfile = !string.IsNullOrWhiteSpace(homeDirectory)
                        ? homeDirectory
                        : getEnvironmentVariable?.Invoke("USERPROFILE");
                    Add(userProfile, Path.Combine("scoop", "apps", "winc", "current", WindowsExecutable));
                    Add(userProfile, Path.Combine("scoop", "shims", WindowsExecutable));

                    ProbeWindowsPath(getEnvironmentVariable?.Invoke("PATH"), Add);
                    break;

                case RuntimePlatform.OSXEditor:
                    Add(systemRoot, Path.Combine("Applications", "winc.app"));
                    Add(systemRoot, Path.Combine("Applications", "Winc.app"));
                    Add(homeDirectory, Path.Combine("Applications", "winc.app"));
                    Add(homeDirectory, Path.Combine("Applications", "Winc.app"));
                    Add(systemRoot, Path.Combine("usr", "local", "bin", UnixExecutable));
                    Add(systemRoot, Path.Combine("opt", "homebrew", "bin", UnixExecutable));
                    break;

                case RuntimePlatform.LinuxEditor:
                    Add(systemRoot, Path.Combine("usr", "bin", UnixExecutable));
                    Add(systemRoot, Path.Combine("usr", "local", "bin", UnixExecutable));
                    Add(homeDirectory, Path.Combine(".local", "bin", UnixExecutable));
                    break;
            }

            return results.ToArray();
        }

        public bool TryGetInstallationForPath(string editorPath, out CodeEditor.Installation installation)
        {
            return TryGetInstallationForPath(editorPath, Application.platform, out installation);
        }

        internal static bool TryGetInstallationForPath(string path, RuntimePlatform platform,
            out CodeEditor.Installation installation, string relativePath = null)
        {
            installation = default;
            path = UnquotePath(path);
            if (string.IsNullOrWhiteSpace(path))
                return false;

            try
            {
                if (relativePath == null && IsDriveRelativeWindowsPath(path))
                    return false;

                path = Path.GetFullPath(relativePath == null ? path : Path.Combine(path, relativePath));
            }
            catch (Exception exception) when (exception is ArgumentException || exception is NotSupportedException
                || exception is PathTooLongException)
            {
                return false;
            }

            var fileName = Path.GetFileName(path);
            switch (platform)
            {
                case RuntimePlatform.WindowsEditor:
                    if (!TryNormalizeWindowsExecutable(ref path, fileName))
                        return false;
                    break;

                case RuntimePlatform.OSXEditor:
                    var bundle = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                    {
                        path = Path.Combine(bundle, MacExecutable);
                    }
                    else if (!path.EndsWith(Path.DirectorySeparatorChar + MacExecutable, StringComparison.Ordinal)
                        && (!fileName.Equals(UnixExecutable, StringComparison.Ordinal) || StartsWithShebang(path)))
                    {
                        return false;
                    }
                    break;

                case RuntimePlatform.LinuxEditor:
                    var isWincAppImage = fileName.EndsWith(".appimage", StringComparison.OrdinalIgnoreCase)
                        && (fileName.Equals("winc.appimage", StringComparison.OrdinalIgnoreCase)
                            || fileName.StartsWith("winc-", StringComparison.OrdinalIgnoreCase)
                            || fileName.StartsWith("winc_", StringComparison.OrdinalIgnoreCase));
                    if (fileName != UnixExecutable && !isWincAppImage)
                        return false;
                    break;

                default:
                    return false;
            }

            if (!File.Exists(path) || (platform == RuntimePlatform.LinuxEditor && !HasElfHeader(path)))
                return false;

            installation = new CodeEditor.Installation { Name = "Winc", Path = path };
            return true;
        }

        private static bool TryNormalizeWindowsExecutable(ref string path, string fileName)
        {
            if (fileName.Equals(WindowsExecutable, StringComparison.OrdinalIgnoreCase))
                return true;

            // Winc's NSIS/MSI installers add <installDir>\bin (containing sh/cmd wrappers) to PATH.
            // Resolve bin\winc or bin\winc.cmd to the root GUI winc.exe so Unity launches cleanly without cmd/sh.
            if (!fileName.Equals(UnixExecutable, StringComparison.OrdinalIgnoreCase)
                && !fileName.Equals(WindowsCmdWrapper, StringComparison.OrdinalIgnoreCase))
                return false;

            if (!File.Exists(path))
                return false;

            var binDirectory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(binDirectory)
                || !Path.GetFileName(binDirectory).Equals("bin", StringComparison.OrdinalIgnoreCase))
                return false;

            var installDirectory = Path.GetDirectoryName(binDirectory);
            if (string.IsNullOrEmpty(installDirectory))
                return false;

            path = Path.GetFullPath(Path.Combine(installDirectory, WindowsExecutable));
            return true;
        }

        private static void ProbeWindowsPath(string pathEnv, Action<string, string> add)
        {
            if (string.IsNullOrWhiteSpace(pathEnv))
                return;

            foreach (var rawSegment in pathEnv.Split(';'))
            {
                var directory = UnquotePath(rawSegment);
                if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory) || IsDriveRelativeWindowsPath(directory))
                    continue;

                add(directory, WindowsExecutable);
                add(directory, WindowsCmdWrapper);
                add(directory, UnixExecutable);
            }
        }

        private static bool IsDriveRelativeWindowsPath(string path)
        {
            return path.Length >= 2
                && ((path[0] >= 'a' && path[0] <= 'z') || (path[0] >= 'A' && path[0] <= 'Z'))
                && path[1] == ':'
                && (path.Length == 2 || (path[2] != '\\' && path[2] != '/'));
        }

        private static string UnquotePath(string value)
        {
            value = value?.Trim();
            if (value != null && value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
                value = value.Substring(1, value.Length - 2).Trim();
            return value;
        }

        private static string ReadRegistryValue(RegistryHive hive, RegistryView view, string subKey, string valueName)
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                using var key = root.OpenSubKey(subKey);
                return key?.GetValue(valueName) as string;
            }
            catch (Exception exception) when (exception is SecurityException || exception is UnauthorizedAccessException
                || exception is IOException)
            {
                return null;
            }
        }

        private static bool HasElfHeader(string path)
        {
            try
            {
                using var file = File.OpenRead(path);
                return file.ReadByte() == 0x7f && file.ReadByte() == 'E'
                    && file.ReadByte() == 'L' && file.ReadByte() == 'F';
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static bool StartsWithShebang(string path)
        {
            try
            {
                using var file = File.OpenRead(path);
                return file.ReadByte() == '#' && file.ReadByte() == '!';
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                return false;
            }
        }
    }
}
