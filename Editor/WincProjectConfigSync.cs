using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace UnityWinc
{
    internal static class WincProjectConfigSync
    {
        private static readonly UTF8Encoding StrictUtf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        private static readonly UTF8Encoding Utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true);

        internal static readonly string[] DefaultExclusions =
        {
            "Library/",
            "Temp/",
            "Obj/",
            "obj/",
            "Logs/",
            "UserSettings/",
            ".vs/",
            ".vscode/",
            "*.meta",
            "*.csproj",
            "*.sln",
            "*.slnx",
            "*.user",
            "*.suo",
            "*.unityproj",
            "*.booproj",
            "*.pidb",
            "*.pdb",
            "*.mdb",
            "*.opendb",
            "*.VC.db"
        };

        /// <summary>
        /// Ensures Unity-generated folders and metadata files are present in &lt;projectRoot&gt;/.winc/config.json files.exclude
        /// without overwriting existing user entries or JSONC comments. Returns true if the file was created or updated.
        /// </summary>
        internal static bool Sync(string projectRoot)
        {
            if (string.IsNullOrWhiteSpace(projectRoot))
                return false;

            var configDirectory = Path.Combine(projectRoot, ".winc");
            var configPath = Path.Combine(configDirectory, "config.json");

            try
            {
                if (!File.Exists(configPath))
                {
                    Directory.CreateDirectory(configDirectory);
                    var freshContent = BuildFreshConfig("\n");
                    WriteAtomically(configPath, freshContent, hasBom: false);
                    return true;
                }

                var rawBytes = File.ReadAllBytes(configPath);
                var hasBom = rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF;
                var content = StrictUtf8NoBom.GetString(rawBytes, hasBom ? 3 : 0, rawBytes.Length - (hasBom ? 3 : 0));

                if (!TryMergeExclusions(content, DefaultExclusions, out var updated, out var changed, out var error))
                {
                    Debug.LogWarning($"[Winc] Skipped updating '{configPath}': {error}");
                    return false;
                }

                if (!changed)
                    return false;

                WriteAtomically(configPath, updated, hasBom);
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException
                || exception is DecoderFallbackException)
            {
                Debug.LogWarning($"[Winc] Failed to update '{configPath}': {exception.Message}");
                return false;
            }
        }

        internal static bool TryMergeExclusions(string content, IReadOnlyList<string> exclusions,
            out string updated, out bool changed, out string error)
        {
            updated = content;
            changed = false;
            error = null;

            var newline = content.Contains("\r\n") ? "\r\n" : "\n";
            var index = 0;
            if (!SkipTrivia(content, ref index))
            {
                error = "unterminated block comment";
                return false;
            }

            if (index >= content.Length || content[index] != '{')
            {
                error = "root JSON value must be an object";
                return false;
            }

            if (!TryScanObject(content, ref index, "files", out var rootInfo, out var filesProp))
            {
                error = "invalid JSONC root object";
                return false;
            }

            if (!SkipTrivia(content, ref index) || index != content.Length)
            {
                error = "unexpected trailing content";
                return false;
            }

            if (!filesProp.Found)
            {
                var closeIndent = GetLineIndent(content, rootInfo.CloseIndex);
                var propIndent = closeIndent + "  ";
                var block = BuildFilesProperty(exclusions, propIndent, newline);
                updated = InsertIntoContainer(content, rootInfo, block, closeIndent, newline);
                changed = true;
                return true;
            }

            var filesIndex = filesProp.ValueStart;
            if (filesIndex >= content.Length || content[filesIndex] != '{')
            {
                error = "'files' property must be a JSON object";
                return false;
            }

            if (!TryScanObject(content, ref filesIndex, "exclude", out var filesInfo, out var excludeProp))
            {
                error = "invalid 'files' object";
                return false;
            }

            if (!excludeProp.Found)
            {
                var closeIndent = GetLineIndent(content, filesInfo.CloseIndex);
                var propIndent = closeIndent + "  ";
                var block = BuildExcludeProperty(exclusions, propIndent, newline);
                updated = InsertIntoContainer(content, filesInfo, block, closeIndent, newline);
                changed = true;
                return true;
            }

            var excludeIndex = excludeProp.ValueStart;
            if (excludeIndex >= content.Length || content[excludeIndex] != '[')
            {
                error = "'files.exclude' property must be a JSON array";
                return false;
            }

            if (!TryScanStringArray(content, ref excludeIndex, out var arrayInfo, out var existing))
            {
                error = "'files.exclude' must be an array of strings";
                return false;
            }

            var missing = new List<string>();
            foreach (var pattern in exclusions)
            {
                if (!existing.Contains(pattern))
                    missing.Add(pattern);
            }

            if (missing.Count == 0)
                return true;

            var arrayCloseIndent = GetLineIndent(content, arrayInfo.CloseIndex);
            var itemIndent = arrayCloseIndent + "  ";
            var itemsBlock = BuildArrayItems(missing, itemIndent, newline);
            updated = InsertIntoContainer(content, arrayInfo, itemsBlock, arrayCloseIndent, newline);
            changed = true;
            return true;
        }

        private static string BuildFreshConfig(string newline)
        {
            var sb = new StringBuilder();
            sb.Append('{').Append(newline);
            sb.Append(BuildFilesProperty(DefaultExclusions, "  ", newline)).Append(newline);
            sb.Append('}').Append(newline);
            return sb.ToString();
        }

        private static string BuildFilesProperty(IReadOnlyList<string> exclusions, string indent, string newline)
        {
            var sb = new StringBuilder();
            sb.Append(indent).Append("\"files\": {").Append(newline);
            sb.Append(BuildExcludeProperty(exclusions, indent + "  ", newline)).Append(newline);
            sb.Append(indent).Append('}');
            return sb.ToString();
        }

        private static string BuildExcludeProperty(IReadOnlyList<string> exclusions, string indent, string newline)
        {
            var sb = new StringBuilder();
            sb.Append(indent).Append("\"exclude\": [").Append(newline);
            sb.Append(BuildArrayItems(exclusions, indent + "  ", newline)).Append(newline);
            sb.Append(indent).Append(']');
            return sb.ToString();
        }

        private static string BuildArrayItems(IReadOnlyList<string> items, string indent, string newline)
        {
            var sb = new StringBuilder();
            for (var i = 0; i < items.Count; i++)
            {
                if (i > 0)
                    sb.Append(',').Append(newline);
                sb.Append(indent).Append(EncodeJsonString(items[i]));
            }

            return sb.ToString();
        }

        private static string InsertIntoContainer(string content, ContainerInfo container, string block,
            string closeIndent, string newline)
        {
            var insertPos = GetInsertPositionBeforeClose(content, container.CloseIndex, out var closeOnOwnLine);
            var sb = new StringBuilder(content.Length + block.Length + 32);

            if (container.MemberCount > 0 && !container.HasTrailingComma)
            {
                // Place the comma right after the previous token so trailing line comments cannot comment it out.
                sb.Append(content, 0, container.LastTokenEnd);
                sb.Append(',');
                sb.Append(content, container.LastTokenEnd, insertPos - container.LastTokenEnd);
            }
            else
            {
                sb.Append(content, 0, insertPos);
            }

            if (!closeOnOwnLine)
                sb.Append(newline);

            sb.Append(block).Append(newline);
            if (!closeOnOwnLine)
                sb.Append(closeIndent);

            sb.Append(content, insertPos, content.Length - insertPos);
            return sb.ToString();
        }

        private static int GetInsertPositionBeforeClose(string content, int closeIndex, out bool closeOnOwnLine)
        {
            var pos = closeIndex;
            while (pos > 0 && (content[pos - 1] == ' ' || content[pos - 1] == '\t'))
                pos--;

            if (pos > 0 && content[pos - 1] == '\n')
            {
                closeOnOwnLine = true;
                return pos;
            }

            closeOnOwnLine = false;
            return closeIndex;
        }

        private static string GetLineIndent(string content, int index)
        {
            var lineStart = index;
            while (lineStart > 0 && content[lineStart - 1] != '\n')
                lineStart--;

            var indentEnd = lineStart;
            while (indentEnd < index && (content[indentEnd] == ' ' || content[indentEnd] == '\t'))
                indentEnd++;

            return content.Substring(lineStart, indentEnd - lineStart);
        }

        private static void WriteAtomically(string path, string content, bool hasBom)
        {
            var directory = Path.GetDirectoryName(path);
            var tempPath = Path.Combine(directory, ".config." + Guid.NewGuid().ToString("N") + ".tmp");
            var encoding = hasBom ? Utf8WithBom : StrictUtf8NoBom;
            try
            {
                File.WriteAllText(tempPath, content, encoding);
                if (File.Exists(path))
                    File.Replace(tempPath, path, destinationBackupFileName: null);
                else
                    File.Move(tempPath, path);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    try { File.Delete(tempPath); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static string EncodeJsonString(string value)
        {
            var sb = new StringBuilder(value.Length + 2).Append('"');
            foreach (var ch in value)
            {
                switch (ch)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 0x20)
                            sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            sb.Append(ch);
                        break;
                }
            }

            return sb.Append('"').ToString();
        }

        private static bool TryScanObject(string text, ref int index, string targetProperty,
            out ContainerInfo container, out PropertySpan match)
        {
            container = default;
            match = default;
            if (index >= text.Length || text[index] != '{')
                return false;

            index++;
            var memberCount = 0;
            var lastTokenEnd = -1;
            var hasTrailingComma = false;

            while (true)
            {
                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == '}')
                {
                    container = new ContainerInfo(index, memberCount, lastTokenEnd, hasTrailingComma);
                    index++;
                    return true;
                }

                if (memberCount > 0 && !hasTrailingComma)
                    return false;

                if (!TryReadString(text, ref index, out var propName))
                    return false;

                if (!SkipTrivia(text, ref index) || index >= text.Length || text[index] != ':')
                    return false;

                index++;
                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                var valueStart = index;
                if (!TrySkipValue(text, ref index))
                    return false;

                var valueEnd = index;
                memberCount++;
                lastTokenEnd = valueEnd;
                hasTrailingComma = false;

                if (targetProperty != null && string.Equals(propName, targetProperty, StringComparison.Ordinal))
                    match = new PropertySpan(true, valueStart, valueEnd);

                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == ',')
                {
                    hasTrailingComma = true;
                    index++;
                }
                else if (text[index] != '}')
                {
                    return false;
                }
            }
        }

        private static bool TryScanStringArray(string text, ref int index,
            out ContainerInfo container, out HashSet<string> values)
        {
            container = default;
            values = new HashSet<string>(StringComparer.Ordinal);
            if (index >= text.Length || text[index] != '[')
                return false;

            index++;
            var memberCount = 0;
            var lastTokenEnd = -1;
            var hasTrailingComma = false;

            while (true)
            {
                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == ']')
                {
                    container = new ContainerInfo(index, memberCount, lastTokenEnd, hasTrailingComma);
                    index++;
                    return true;
                }

                if (memberCount > 0 && !hasTrailingComma)
                    return false;

                if (!TryReadString(text, ref index, out var item))
                    return false;

                values.Add(item);
                memberCount++;
                lastTokenEnd = index;
                hasTrailingComma = false;

                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == ',')
                {
                    hasTrailingComma = true;
                    index++;
                }
                else if (text[index] != ']')
                {
                    return false;
                }
            }
        }

        private static bool TrySkipValue(string text, ref int index)
        {
            if (index >= text.Length)
                return false;

            switch (text[index])
            {
                case '{':
                    return TryScanObject(text, ref index, null, out _, out _);
                case '[':
                    return TrySkipArray(text, ref index);
                case '"':
                    return TryReadString(text, ref index, out _);
                case 't':
                    return TryMatchLiteral(text, ref index, "true");
                case 'f':
                    return TryMatchLiteral(text, ref index, "false");
                case 'n':
                    return TryMatchLiteral(text, ref index, "null");
                default:
                    return TrySkipNumber(text, ref index);
            }
        }

        private static bool TrySkipArray(string text, ref int index)
        {
            index++;
            var count = 0;
            var hasTrailingComma = false;

            while (true)
            {
                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == ']')
                {
                    index++;
                    return true;
                }

                if (count > 0 && !hasTrailingComma)
                    return false;

                if (!TrySkipValue(text, ref index))
                    return false;

                count++;
                hasTrailingComma = false;

                if (!SkipTrivia(text, ref index) || index >= text.Length)
                    return false;

                if (text[index] == ',')
                {
                    hasTrailingComma = true;
                    index++;
                }
                else if (text[index] != ']')
                {
                    return false;
                }
            }
        }

        private static bool TryReadString(string text, ref int index, out string value)
        {
            value = null;
            if (index >= text.Length || text[index] != '"')
                return false;

            index++;
            var sb = new StringBuilder();
            while (index < text.Length)
            {
                var ch = text[index++];
                if (ch == '"')
                {
                    value = sb.ToString();
                    return true;
                }

                if (ch < 0x20)
                    return false;

                if (ch != '\\')
                {
                    sb.Append(ch);
                    continue;
                }

                if (index >= text.Length)
                    return false;

                var escaped = text[index++];
                switch (escaped)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (index + 4 > text.Length)
                            return false;
                        if (!int.TryParse(text.Substring(index, 4), NumberStyles.HexNumber,
                            CultureInfo.InvariantCulture, out var codeUnit))
                            return false;
                        sb.Append((char)codeUnit);
                        index += 4;
                        break;
                    default:
                        return false;
                }
            }

            return false;
        }

        private static bool TryMatchLiteral(string text, ref int index, string literal)
        {
            if (index + literal.Length > text.Length)
                return false;

            for (var i = 0; i < literal.Length; i++)
            {
                if (text[index + i] != literal[i])
                    return false;
            }

            index += literal.Length;
            return true;
        }

        private static bool TrySkipNumber(string text, ref int index)
        {
            if (index < text.Length && text[index] == '-')
                index++;

            if (index >= text.Length)
                return false;

            if (text[index] == '0')
            {
                index++;
            }
            else if (text[index] >= '1' && text[index] <= '9')
            {
                while (index < text.Length && text[index] >= '0' && text[index] <= '9')
                    index++;
            }
            else
            {
                return false;
            }

            if (index < text.Length && text[index] == '.')
            {
                index++;
                if (index >= text.Length || text[index] < '0' || text[index] > '9')
                    return false;
                while (index < text.Length && text[index] >= '0' && text[index] <= '9')
                    index++;
            }

            if (index < text.Length && (text[index] == 'e' || text[index] == 'E'))
            {
                index++;
                if (index < text.Length && (text[index] == '+' || text[index] == '-'))
                    index++;
                if (index >= text.Length || text[index] < '0' || text[index] > '9')
                    return false;
                while (index < text.Length && text[index] >= '0' && text[index] <= '9')
                    index++;
            }

            return true;
        }

        private static bool SkipTrivia(string text, ref int index)
        {
            while (index < text.Length)
            {
                var ch = text[index];
                if (ch == ' ' || ch == '\t' || ch == '\r' || ch == '\n')
                {
                    index++;
                    continue;
                }

                if (ch == '/' && index + 1 < text.Length)
                {
                    if (text[index + 1] == '/')
                    {
                        index += 2;
                        while (index < text.Length && text[index] != '\n')
                            index++;
                        continue;
                    }

                    if (text[index + 1] == '*')
                    {
                        index += 2;
                        var closed = false;
                        while (index + 1 < text.Length)
                        {
                            if (text[index] == '*' && text[index + 1] == '/')
                            {
                                index += 2;
                                closed = true;
                                break;
                            }

                            index++;
                        }

                        if (!closed)
                            return false;
                        continue;
                    }
                }

                break;
            }

            return true;
        }

        private readonly struct ContainerInfo
        {
            public readonly int CloseIndex;
            public readonly int MemberCount;
            public readonly int LastTokenEnd;
            public readonly bool HasTrailingComma;

            public ContainerInfo(int closeIndex, int memberCount, int lastTokenEnd, bool hasTrailingComma)
            {
                CloseIndex = closeIndex;
                MemberCount = memberCount;
                LastTokenEnd = lastTokenEnd;
                HasTrailingComma = hasTrailingComma;
            }
        }

        private readonly struct PropertySpan
        {
            public readonly bool Found;
            public readonly int ValueStart;
            public readonly int ValueEnd;

            public PropertySpan(bool found, int valueStart, int valueEnd)
            {
                Found = found;
                ValueStart = valueStart;
                ValueEnd = valueEnd;
            }
        }
    }
}
