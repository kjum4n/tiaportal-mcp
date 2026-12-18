using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        public XDocument ReadGraph(string softwarePath, string blockPath)
        {
            var block = GetBlock(softwarePath, blockPath) ?? throw new InvalidDataException("Block not found.");
            if (!block.IsConsistent) throw new InvalidDataException("Cannot export an inconsistent block.");
            var file = new FileInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml"));
            try
            {
                block.Export(file, ExportOptions.None);
                return XDocument.Load(file.FullName);
            }
            finally { File.Delete(file.FullName); }
        }

        public string CreateGraph(string softwarePath, string groupPath, XDocument document)
        {
            if (_portal == null || _project is not ITransactionSupport project)
                throw new InvalidOperationException("Open a project with transaction support.");
            var name = document.Root!.Elements().Single(x => x.Name.LocalName is "SW.Blocks.FC" or "SW.Blocks.FB").Element("AttributeList")!.Element("Name")!.Value;
            using var access = _portal.ExclusiveAccess("MCP: CreateLadFbd");
            var target = GetPlcBlockGroupByPath(softwarePath, groupPath) ?? throw new InvalidDataException("Missing group.");
            if (GetBlocks(softwarePath).Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Block '{name}' already exists.");
            var file = new FileInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml"));
            try
            {
                document.Save(file.FullName);
                using var tx = access.Transaction(project, "Create LAD/FBD function");
                var created = target.Blocks.Import(file, ImportOptions.None).Single();
                if (created.Name != name) throw new InvalidDataException("Unexpected imported name.");
                tx.CommitOnDispose();
            }
            finally { File.Delete(file.FullName); }

            var block = target.Blocks.Find(name);
            try
            {
                var result = CompileService(block) ?? throw new InvalidDataException("Compiler unavailable.");
                if (result.ErrorCount > 0 || result.State == CompilerResultState.Error)
                    throw new InvalidDataException(string.Join(" | ", SclDiagnostics(result.Messages)));
                return $"Compiled {GetBlockPath(block)}, warnings: {result.WarningCount}. Not saved. " +
                    string.Join(" | ", SclDiagnostics(result.Messages));
            }
            catch (Exception e)
            {
                try
                {
                    using var cleanup = access.Transaction(project, "Remove failed LAD/FBD function");
                    block.Delete();
                    cleanup.CommitOnDispose();
                }
                catch (Exception cleanupError)
                {
                    throw new InvalidOperationException($"Check '{name}', cleanup failed: {cleanupError.Message}", e);
                }
                throw new InvalidDataException($"Removed '{name}' after compilation failure.", e);
            }
        }
    }
}
