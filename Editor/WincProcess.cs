using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor.PackageManager;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace UnityWinc
{
    public class WincProcess
    {
        // Winc's goto parser accepts 1-9 positive ASCII digits (1..999999999).
        internal const int MaxGotoNumber = 999999999;

        private readonly string m_EditorPath;
        private readonly Func<ProcessStartInfo, bool> m_StartProcess;

        public WincProcess(string editorPath) : this(editorPath, StartProcessDefault)
        {
        }

        internal WincProcess(string editorPath, Func<ProcessStartInfo, bool> startProcess)
        {
            m_EditorPath = editorPath;
            m_StartProcess = startProcess ?? StartProcessDefault;
        }

        public bool OpenProject(string filePath = "", int line = -1, int column = -1)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            if (!TryPrepareLaunch(projectRoot, filePath, line, column, Application.platform,
                path => PackageInfo.FindForAssetPath(path)?.resolvedPath, out var startInfo, out var errorMessage))
            {
                Debug.LogError(errorMessage);
                return false;
            }

            return StartPrepared(startInfo);
        }

        internal bool TryPrepareLaunch(string projectRoot, string filePath, int line, int column,
            RuntimePlatform platform, Func<string, string> resolvePackageRoot,
            out ProcessStartInfo startInfo, out string errorMessage)
        {
            startInfo = null;
            errorMessage = null;

            if (!WincDiscovery.TryGetInstallationForPath(m_EditorPath, platform, out var installation))
            {
                errorMessage = $"[Winc] Cannot find a Winc executable at '{m_EditorPath}'.";
                return false;
            }

            try
            {
                var normalizedRoot = Path.GetFullPath(projectRoot);
                if (!TryBuildArguments(normalizedRoot, filePath, line, column, resolvePackageRoot, out var arguments))
                {
                    errorMessage = $"[Winc] Cannot find file '{filePath}'.";
                    return false;
                }

                startInfo = new ProcessStartInfo
                {
                    FileName = installation.Path,
                    Arguments = arguments,
                    WorkingDirectory = normalizedRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException || exception is NotSupportedException
                || exception is IOException)
            {
                errorMessage = $"[Winc] Failed to prepare launch arguments: {exception.Message}";
                return false;
            }
        }

        internal bool StartPrepared(ProcessStartInfo startInfo)
        {
            try
            {
                if (m_StartProcess(startInfo))
                    return true;

                Debug.LogError("[Winc] Process.Start did not return a process.");
                return false;
            }
            catch (Exception exception) when (exception is Win32Exception || exception is InvalidOperationException
                || exception is ArgumentException || exception is NotSupportedException || exception is IOException)
            {
                Debug.LogError($"[Winc] Failed to open the project: {exception.Message}");
                return false;
            }
        }

        internal static bool TryBuildArguments(string projectRoot, string filePath, int line, int column,
            Func<string, string> resolvePackageRoot, out string arguments)
        {
            arguments = null;
            projectRoot = Path.GetFullPath(projectRoot);
            var windows = Path.DirectorySeparatorChar == '\\';

            // "--" stops Winc option parsing for paths starting with '-' while preserving :line[:col] parsing.
            var projectArgument = "-- " + QuoteArgument(projectRoot, windows);
            if (string.IsNullOrEmpty(filePath))
            {
                arguments = projectArgument;
                return true;
            }

            if (string.IsNullOrWhiteSpace(filePath))
                return false;

            var resolvedFile = ResolveFile(projectRoot, filePath, resolvePackageRoot);
            if (resolvedFile == null)
                return false;

            var target = FormatFileTarget(resolvedFile, line, column);
            arguments = projectArgument + " " + QuoteArgument(target, windows);
            return true;
        }

        internal static string FormatFileTarget(string resolvedFile, int line, int column)
        {
            if (line < 1 || line > MaxGotoNumber)
                return resolvedFile;

            var target = resolvedFile + ":" + line.ToString(CultureInfo.InvariantCulture);
            if (column >= 1 && column <= MaxGotoNumber)
                target += ":" + column.ToString(CultureInfo.InvariantCulture);

            return target;
        }

        private static string ResolveFile(string projectRoot, string filePath, Func<string, string> resolvePackageRoot)
        {
            var absolutePath = Path.GetFullPath(Path.Combine(projectRoot, filePath));
            var packagesPrefix = Path.Combine(projectRoot, "Packages") + Path.DirectorySeparatorChar;
            var comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!absolutePath.StartsWith(packagesPrefix, comparison))
                return File.Exists(absolutePath) ? absolutePath : null;

            var packageAssetPath = absolutePath.Substring(packagesPrefix.Length).Replace(Path.DirectorySeparatorChar, '/');
            var packageSeparator = packageAssetPath.IndexOf('/');
            if (packageSeparator < 0)
                return File.Exists(absolutePath) ? absolutePath : null;
            if (Path.IsPathRooted(filePath) && File.Exists(absolutePath))
                return absolutePath;

            var packageRoot = resolvePackageRoot?.Invoke("Packages/" + packageAssetPath);
            if (string.IsNullOrEmpty(packageRoot))
                return null;

            var normalizedPackageRoot = Path.GetFullPath(packageRoot);
            var packageRootPrefix = normalizedPackageRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            var resolvedPath = Path.GetFullPath(Path.Combine(normalizedPackageRoot, packageAssetPath.Substring(packageSeparator + 1)));
            if (!resolvedPath.StartsWith(packageRootPrefix, comparison))
                return null;

            return File.Exists(resolvedPath) ? resolvedPath : null;
        }

        internal static string QuoteArgument(string value, bool windows)
        {
            // Mono on Unix parses double-quoted arguments with g_shell_parse_argv.
            if (!windows)
                return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

            var quoted = new StringBuilder(value.Length + 2).Append('"');
            var backslashes = 0;
            foreach (var character in value)
            {
                if (character == '\\')
                {
                    backslashes++;
                    continue;
                }

                quoted.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes).Append(character);
                backslashes = 0;
            }

            // Double backslashes before the closing quote so it stays a delimiter.
            return quoted.Append('\\', backslashes * 2).Append('"').ToString();
        }

        private static bool StartProcessDefault(ProcessStartInfo startInfo)
        {
            using var process = Process.Start(startInfo);
            return process != null;
        }
    }
}
