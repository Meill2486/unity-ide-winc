using System;
using System.IO;
using NUnit.Framework;
using Unity.CodeEditor;
using UnityEditor;
using UnityEngine;

namespace UnityWinc.Tests
{
    public class WincProjectFilePostprocessorTests
    {
        private static readonly byte[] ElfHeader = { 0x7f, (byte)'E', (byte)'L', (byte)'F' };

        [Test]
        public void RewritesOnlyLatestAndOnlyWhenWincIsCurrentEditor()
        {
            const string content = "<Project><LangVersion>latest</LangVersion><LangVersion>7.0</LangVersion></Project>";
#if UNITY_2021_2_OR_NEWER
            const string expectedVersion = "9.0";
#elif UNITY_2020_2_OR_NEWER
            const string expectedVersion = "8.0";
#else
            const string expectedVersion = "7.3";
#endif
            const string preference = "kScriptsDefaultApp";
            var hadPreference = EditorPrefs.HasKey(preference);
            var previousEditor = CodeEditor.CurrentEditorInstallation;
            var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));

            try
            {
                string executable;
                if (Application.platform == RuntimePlatform.WindowsEditor)
                {
                    executable = Path.Combine(directory.FullName, "winc.exe");
                    File.WriteAllBytes(executable, Array.Empty<byte>());
                }
                else if (Application.platform == RuntimePlatform.OSXEditor)
                {
                    var macDir = Directory.CreateDirectory(Path.Combine(directory.FullName, "winc.app", "Contents", "MacOS"));
                    executable = Path.Combine(macDir.FullName, "winc");
                    File.WriteAllBytes(executable, Array.Empty<byte>());
                }
                else
                {
                    executable = Path.Combine(directory.FullName, "winc");
                    File.WriteAllBytes(executable, ElfHeader);
                }

                CodeEditor.SetExternalScriptEditor(executable);
                Assert.That(CodeEditor.CurrentEditor, Is.InstanceOf<WincExternalCodeEditor>());
                Assert.That(WincProjectFilePostprocessor.OnGeneratedCSProject("Test.csproj", content),
                    Is.EqualTo(content.Replace("latest", expectedVersion)));

                CodeEditor.SetExternalScriptEditor("");
                Assert.That(CodeEditor.CurrentEditor is WincExternalCodeEditor, Is.False);
                Assert.That(WincProjectFilePostprocessor.OnGeneratedCSProject("Test.csproj", content),
                    Is.EqualTo(content));
            }
            finally
            {
                CodeEditor.SetExternalScriptEditor(previousEditor);
                if (!hadPreference)
                    EditorPrefs.DeleteKey(preference);
                directory.Delete(true);
            }
        }
    }
}
