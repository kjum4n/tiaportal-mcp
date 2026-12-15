using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.ExternalSources;
using Siemens.Engineering.SW.Types;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        public SclBatchResult PreviewSclBatch(string softwarePath, string groupPath, SclBatch batch)
        {
            var plc = GetPlcSoftwareOrThrow(softwarePath);
            var target = GetPlcBlockGroupByPath(softwarePath, groupPath)
                ?? throw new InvalidDataException($"Block group '{groupPath}' does not exist.");
            ResolveBlockUserGroupForGenerate(softwarePath, groupPath);
            var blocks = new List<PlcBlock>();
            var types = new List<PlcType>();
            GetBlocksRecursive(plc.BlockGroup, blocks);
            GetTypesRecursive(plc.TypeGroup, types);
            foreach (var unit in GetProgramUnits(plc))
            {
                if (unit.BlockGroup != null) GetBlocksRecursive(unit.BlockGroup, blocks);
                if (unit.TypeGroup != null) GetTypesRecursive(unit.TypeGroup, types);
            }

            var result = batch.Result;
            var names = result.Files.Values.SelectMany(x => x).ToArray();
            var used = new HashSet<string>(blocks.Select(b => b.Name).Concat(types.Select(t => t.Name)), StringComparer.OrdinalIgnoreCase);
            result.Conflicts.Clear();
            result.Conflicts.AddRange(names.Where(used.Contains));
            result.Message = $"Preview: {result.Files.Count} files, {names.Length} blocks, {result.Conflicts.Count} name conflicts. No code compiled.";
            return result;
        }

        private static IEnumerable<string> SclDiagnostics(CompilerResultMessageComposition messages)
        {
            foreach (var item in messages)
            {
                if ((item.State == CompilerResultState.Error || item.State == CompilerResultState.Warning)
                    && !string.IsNullOrWhiteSpace(item.Description))
                    yield return $"{item.Path}: {item.Description}";
                if (item.Messages != null)
                    foreach (var child in SclDiagnostics(item.Messages)) yield return child;
            }
        }

        // Keep exclusive access from conflict detection through verification. TIA can
        // generate a block with invalid expressions, so generation alone is insufficient.
        public SclBatchResult ApplySclBatch(string softwarePath, string groupPath, SclBatch batch, Action verifyProject)
        {
            if (_portal == null || _project is not ITransactionSupport project)
                throw new InvalidOperationException("Batch generation requires TIA transaction support.");
            using var access = _portal.ExclusiveAccess("MCP: CreateBlocksFromScl");
            verifyProject();
            var result = PreviewSclBatch(softwarePath, groupPath, batch);
            if (result.Conflicts.Count != 0) throw new InvalidOperationException("Names changed during preview.");
            var target = GetPlcBlockGroupByPath(softwarePath, groupPath)!;
            var names = result.Files.Values.SelectMany(x => x).ToArray();
            using (var generation = access.Transaction(project, "Generate SCL blocks"))
            {
                GenerateSclFiles(softwarePath, groupPath, batch);
                foreach (var name in names)
                    if (target.Blocks.Find(name) == null) throw new InvalidDataException($"Missing block '{name}' in target group.");
                generation.CommitOnDispose();
            }

            try
            {
                foreach (var name in names)
                {
                    var block = target.Blocks.Find(name);
                    var compiled = CompileService(block) ?? throw new InvalidOperationException($"Cannot compile '{name}'.");
                    if (compiled.State == CompilerResultState.Error || compiled.ErrorCount > 0)
                        throw new InvalidDataException($"{name}: " + string.Join(" | ", SclDiagnostics(compiled.Messages)));
                    if (compiled.WarningCount > 0)
                        result.Warnings.AddRange(SclDiagnostics(compiled.Messages).Select(m => name + ": " + m));
                }
            }
            catch (Exception compileError)
            {
                try
                {
                    using var cleanup = access.Transaction(project, "Remove failed SCL batch");
                    foreach (var name in Enumerable.Reverse(names)) target.Blocks.Find(name)?.Delete();
                    cleanup.CommitOnDispose();
                }
                catch (Exception cleanupError)
                {
                    throw new InvalidOperationException("Cleanup failed. Check the project before saving: " +
                        cleanupError.Message, compileError);
                }
                throw new InvalidDataException("SCL batch rolled back after compilation.", compileError);
            }
            result.DryRun = false;
            result.Message = $"Created and compiled {result.Created.Count} blocks in {result.Rounds} generation round(s). Not saved.";
            return result;
        }

        private void GenerateSclFiles(string softwarePath, string groupPath, SclBatch batch)
        {
            var result = batch.Result;
            using (var scope = new SourceScope(_logger))
            {
                // Use the exact source text read before confirmation, even if the folder changed.
                var pending = batch.Sources.ToDictionary(x => x.Key, x =>
                {
                    var file = Path.Combine(scope.Directory, Guid.NewGuid().ToString("N") + ".scl");
                    File.WriteAllText(file, x.Value, new UTF8Encoding(true));
                    return file;
                });
                while (pending.Count > 0)
                {
                    result.Rounds++;
                    var failures = new List<string>();
                    int before = pending.Count;
                    foreach (var pair in pending.ToArray())
                    {
                        List<ImportedSource> generated;
                        try
                        {
                            generated = ImportOneSource(softwarePath, pair.Value, groupPath, GenerateBlockOption.None, false);
                        }
                        catch (Exception ex)
                        {
                            failures.Add(pair.Key + ": " + ImportErrors.Describe(ex));
                            continue;
                        }

                        var expected = result.Files[pair.Key];
                        if (generated.Count != expected.Length || generated.Any(item => item.Kind != "block") ||
                            !new HashSet<string>(expected, StringComparer.OrdinalIgnoreCase).SetEquals(generated.Select(g => g.Name)))
                            throw new InvalidDataException($"Unexpected objects generated from {pair.Key}. Rolling back.");
                        result.Created.AddRange(generated.Select(x => x.Path));
                        pending.Remove(pair.Key);
                    }
                    if (before == pending.Count)
                        throw new InvalidDataException("SCL batch rolled back. " + string.Join(Environment.NewLine, failures));
                }
            }
        }
    }
}
