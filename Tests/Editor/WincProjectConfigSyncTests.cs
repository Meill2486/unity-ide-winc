using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityWinc.Tests
{
    public class WincProjectConfigSyncTests
    {
        private string m_ProjectRoot;

        [SetUp]
        public void SetUp()
        {
            m_ProjectRoot = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "winc-cfg-" + Guid.NewGuid().ToString("N"))).FullName;
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(m_ProjectRoot, recursive: true);
        }

        [Test]
        public void CreatesFreshConfigWhenMissingAndIsIdempotent()
        {
            var configPath = Path.Combine(m_ProjectRoot, ".winc", "config.json");

            Assert.That(WincProjectConfigSync.Sync(m_ProjectRoot), Is.True);
            Assert.That(File.Exists(configPath), Is.True);
            var content = File.ReadAllText(configPath, Encoding.UTF8);
            foreach (var exclusion in WincProjectConfigSync.DefaultExclusions)
                Assert.That(content, Does.Contain("\"" + exclusion + "\""));

            Assert.That(WincProjectConfigSync.TryMergeExclusions(content, WincProjectConfigSync.DefaultExclusions,
                out _, out var changed, out var error), Is.True);
            Assert.That(changed, Is.False);
            Assert.That(error, Is.Null);

            var timestamp = File.GetLastWriteTimeUtc(configPath);
            Assert.That(WincProjectConfigSync.Sync(m_ProjectRoot), Is.False);
            Assert.That(File.GetLastWriteTimeUtc(configPath), Is.EqualTo(timestamp));
        }

        [Test]
        public void PreservesCommentsBomUnknownFieldsAndUserExclusions()
        {
            var configPath = Path.Combine(m_ProjectRoot, ".winc", "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(configPath));
            var original =
                "// project config\r\n" +
                "{\r\n" +
                "  \"lsp\": {\r\n" +
                "    \"select\": { \"csharp\": \"csharp-ls\" } /* keep block comment */\r\n" +
                "  },\r\n" +
                "  \"files\": {\r\n" +
                "    \"exclude\": [\r\n" +
                "      \"CustomCache/\", // trailing line comment\r\n" +
                "      \"Library/\" // no trailing comma here\r\n" +
                "    ]\r\n" +
                "  }\r\n" +
                "}\r\n";
            File.WriteAllText(configPath, original, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

            Assert.That(WincProjectConfigSync.Sync(m_ProjectRoot), Is.True);

            var bytes = File.ReadAllBytes(configPath);
            Assert.That(bytes.Length, Is.GreaterThan(3));
            Assert.That(bytes[0], Is.EqualTo(0xEF));
            Assert.That(bytes[1], Is.EqualTo(0xBB));
            Assert.That(bytes[2], Is.EqualTo(0xBF));

            var updated = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.That(updated, Does.Contain("// project config"));
            Assert.That(updated, Does.Contain("/* keep block comment */"));
            Assert.That(updated, Does.Contain("// trailing line comment"));
            Assert.That(updated, Does.Contain("\"Library/\", // no trailing comma here"));
            Assert.That(updated, Does.Contain("\"CustomCache/\""));
            Assert.That(updated, Does.Contain("\"Temp/\""));
            Assert.That(updated, Does.Contain("\"*.pidb\""));

            // Ensure output remains valid JSONC and idempotent on second pass.
            Assert.That(WincProjectConfigSync.TryMergeExclusions(updated, WincProjectConfigSync.DefaultExclusions,
                out _, out var changedAgain, out var error), Is.True);
            Assert.That(changedAgain, Is.False);
            Assert.That(error, Is.Null);
        }

        [Test]
        public void AddsMissingFilesObjectOrExcludeArrayCleanly()
        {
            var withoutFiles = "{\n  \"format\": { \"tabSize\": 4 }\n}\n";
            Assert.That(WincProjectConfigSync.TryMergeExclusions(withoutFiles, new[] { "Library/", "Temp/" },
                out var mergedFiles, out var changedFiles, out var errorFiles), Is.True);
            Assert.That(changedFiles, Is.True);
            Assert.That(errorFiles, Is.Null);
            Assert.That(WincProjectConfigSync.TryMergeExclusions(mergedFiles, new[] { "Library/", "Temp/" },
                out _, out var changedFilesAgain, out _), Is.True);
            Assert.That(changedFilesAgain, Is.False);

            var withoutExclude = "{\n  \"files\": {\n    \"maxSize\": 1024 // keep\n  }\n}\n";
            Assert.That(WincProjectConfigSync.TryMergeExclusions(withoutExclude, new[] { "Library/" },
                out var mergedExclude, out var changedExclude, out var errorExclude), Is.True);
            Assert.That(changedExclude, Is.True);
            Assert.That(errorExclude, Is.Null);
            Assert.That(mergedExclude, Does.Contain("\"maxSize\": 1024, // keep"));
            Assert.That(WincProjectConfigSync.TryMergeExclusions(mergedExclude, new[] { "Library/" },
                out _, out var changedExcludeAgain, out _), Is.True);
            Assert.That(changedExcludeAgain, Is.False);
        }

        [Test]
        public void HandlesInlineAndEmptyArrays()
        {
            Assert.That(WincProjectConfigSync.TryMergeExclusions("{\"files\":{\"exclude\":[\"Custom/\"]}}",
                new[] { "Library/" }, out var inlineUpdated, out var inlineChanged, out _), Is.True);
            Assert.That(inlineChanged, Is.True);
            Assert.That(WincProjectConfigSync.TryMergeExclusions(inlineUpdated, new[] { "Library/" },
                out _, out var inlineAgain, out _), Is.True);
            Assert.That(inlineAgain, Is.False);

            Assert.That(WincProjectConfigSync.TryMergeExclusions("{\"files\":{\"exclude\":[]}}",
                new[] { "Library/" }, out var emptyUpdated, out var emptyChanged, out _), Is.True);
            Assert.That(emptyChanged, Is.True);
            Assert.That(WincProjectConfigSync.TryMergeExclusions(emptyUpdated, new[] { "Library/" },
                out _, out var emptyAgain, out _), Is.True);
            Assert.That(emptyAgain, Is.False);
        }

        [TestCase("not json")]
        [TestCase("[]")]
        [TestCase("{\"files\": null}")]
        [TestCase("{\"files\": {\"exclude\": \"Library/\"}}")]
        [TestCase("{\"files\": {\"exclude\": [123]}}")]
        public void InvalidOrIncompatibleConfigIsLeftUntouched(string invalidContent)
        {
            var configPath = Path.Combine(m_ProjectRoot, ".winc", "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(configPath));
            var originalBytes = Encoding.UTF8.GetBytes(invalidContent);
            File.WriteAllBytes(configPath, originalBytes);

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"^\[Winc\] Skipped updating"));
            Assert.That(WincProjectConfigSync.Sync(m_ProjectRoot), Is.False);
            Assert.That(File.ReadAllBytes(configPath), Is.EqualTo(originalBytes));
        }

        [Test]
        public void InvalidUtf8BytesAreLeftUntouched()
        {
            var configPath = Path.Combine(m_ProjectRoot, ".winc", "config.json");
            Directory.CreateDirectory(Path.GetDirectoryName(configPath));
            var invalidBytes = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
            File.WriteAllBytes(configPath, invalidBytes);

            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex(@"^\[Winc\] Failed to update"));
            Assert.That(WincProjectConfigSync.Sync(m_ProjectRoot), Is.False);
            Assert.That(File.ReadAllBytes(configPath), Is.EqualTo(invalidBytes));
        }
    }
}
