using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpServer.Siemens
{
    public sealed class SclBatchResult
    {
        public string Message { get; set; } = "";
        public bool DryRun { get; set; } = true;
        public int Rounds { get; set; }
        public Dictionary<string, string[]> Files { get; } = new Dictionary<string, string[]>();
        public List<string> Conflicts { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public List<string> Created { get; } = new List<string>();
    }

    public sealed class SclBatch
    {
        // Tokenize comments and literals before looking for declaration keywords.
        private static readonly Regex Tokens = new Regex(
            @"//[^\r\n]*|\(\*[\s\S]*?\*\)|'(?:\$[\s\S]|[^'$])*'|""(?:\$[\s\S]|[^""$])*""|[\w]+|\S",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(3));

        internal Dictionary<string, string> Sources { get; } = new Dictionary<string, string>();
        public SclBatchResult Result { get; } = new SclBatchResult();

        public static SclBatch Read(string sourcePath, bool recursive)
        {
            if (!Path.IsPathRooted(sourcePath)) throw new ArgumentException("Specify an absolute SCL file or directory.");
            string path = Path.GetFullPath(sourcePath);
            bool single = File.Exists(path);
            string root = single ? Path.GetDirectoryName(path)! : path;
            string[] files = single ? new[] { path } : Enumerate(root, recursive).ToArray();
            if (files.Length == 0) throw new InvalidDataException("No .scl files found.");
            var batch = new SclBatch();
            var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in files.OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                if (!IsScl(file)) throw new InvalidDataException($"Expected .scl file: {file}");
                string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                string text = SourceFileEncoding.Decode(File.ReadAllBytes(file));
                var names = Declarations(text, relative).ToArray();
                if (names.Length == 0) throw new InvalidDataException($"{relative}: no named block declarations.");
                foreach (string name in names)
                {
                    if (seen.TryGetValue(name, out var previous))
                        throw new InvalidDataException($"Duplicate block '{name}' in {previous} and {relative}.");
                    seen.Add(name, relative);
                }
                batch.Sources.Add(relative, text);
                batch.Result.Files.Add(relative, names);
            }
            return batch;
        }

        private static bool IsScl(string file) => Path.GetExtension(file).Equals(".scl", StringComparison.OrdinalIgnoreCase);

        private static IEnumerable<string> Enumerate(string directory, bool recursive)
        {
            foreach (var file in Directory.EnumerateFiles(directory).Where(IsScl)) yield return file;
            if (!recursive) yield break;
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) != 0) continue;
                foreach (var file in Enumerate(child, true)) yield return file;
            }
        }

        private static IEnumerable<string> Declarations(string text, string file)
        {
            string? end = null;
            bool expectName = false;
            foreach (Match match in Tokens.Matches(text))
            {
                var word = match.Value;
                if (word.StartsWith("//") || word.StartsWith("(*")) continue;
                if (expectName)
                {
                    if (word.StartsWith("\"") && word.Length > 2)
                        word = word.Substring(1, word.Length - 2);
                    else if (!Regex.IsMatch(word, @"^[\p{L}_]\w*$") ||
                        Regex.IsMatch(word, @"^(OB|FB|FC|DB)\d+$", RegexOptions.IgnoreCase))
                        throw new InvalidDataException($"{file}: use a symbolic block name.");
                    if (string.IsNullOrWhiteSpace(word) || word.IndexOfAny(new[] { '\r', '\n', '$' }) >= 0)
                        throw new InvalidDataException($"{file}: invalid or escaped block name.");
                    expectName = false;
                    yield return word;
                    continue;
                }
                var keyword = word.ToUpperInvariant();
                if (end != null)
                {
                    if (keyword == end) end = null;
                    continue;
                }
                if (word == ";") continue;
                switch (keyword)
                {
                    case "FUNCTION":
                    case "FUNCTION_BLOCK":
                    case "DATA_BLOCK":
                    case "ORGANIZATION_BLOCK":
                        end = "END_" + keyword;
                        expectName = true;
                        break;
                    default:
                        throw new InvalidDataException($"{file}: unexpected '{word}' outside a block. Only FC, FB, DB and OB declarations are supported.");
                }
            }
            if (end != null) throw new InvalidDataException($"{file}: missing {end}.");
        }
    }
}
