using Siemens.Engineering;
using Siemens.Engineering.Compiler;
using Siemens.Engineering.SW.Blocks;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        private static XElement GraphRoot(XDocument doc) =>
            doc.Root!.Elements().SingleOrDefault(x => x.Name.LocalName is "SW.Blocks.FC" or "SW.Blocks.FB")
            ?? throw new InvalidDataException("Only standard FC/FB blocks are supported.");

        private static XElement[] Units(XDocument doc) =>
            GraphRoot(doc).Element("ObjectList")!.Elements("SW.Blocks.CompileUnit").ToArray();

        internal static XDocument ReplaceGraph(XDocument original, int network, LogicNetwork replacement)
        {
            var doc = new XDocument(original);
            var units = Units(doc);
            if (network < 1 || network > units.Length) throw new ArgumentOutOfRangeException(nameof(network));
            var attrs = units[network - 1].Element("AttributeList")!;
            var language = (string?)attrs.Element("ProgrammingLanguage") ?? "";
            var source = attrs.Element("NetworkSource")?.Elements().SingleOrDefault();
            if (source?.Name.LocalName != "FlgNet") throw new InvalidDataException("Select a LAD or FBD network.");
            var candidate = LadFbd.Build("Preview", language, [replacement]);
            var members = GraphRoot(doc).Element("AttributeList")!.Element("Interface")!
                .Elements().Elements().Elements().Where(m => m.Name.LocalName == "Member").ToArray();
            foreach (var pin in GraphRoot(candidate).Descendants().Where(m => m.Name.LocalName == "Member"))
            {
                var section = (string?)pin.Parent!.Attribute("Name");
                if (section == "Return") continue;
                var name = (string)pin.Attribute("Name")!;
                var type = (string)pin.Attribute("Datatype")!;
                if (!members.Any(m => (string?)m.Attribute("Name") == name &&
                    string.Equals((string?)m.Attribute("Datatype"), type, StringComparison.OrdinalIgnoreCase) &&
                    (string?)m.Parent!.Attribute("Name") == section))
                    throw new InvalidDataException($"Missing {section} {name} ({type}). Interface edits are not allowed.");
            }
            if (LadFbd.StateType(replacement) != null && units.Where((_, i) => i != network - 1)
                .Any(u => u.Descendants().Any(c => c.Name.LocalName == "Component" &&
                    string.Equals((string?)c.Attribute("Name"), LadFbd.State(replacement), StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("State already used in another network.");
            source.ReplaceWith(Units(candidate)[0].Descendants().Single(x => x.Name.LocalName == "FlgNet"));
            return doc;
        }

        private static string Revision(params object[] fields)
        {
            using var sha = SHA256.Create();
            return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\0", fields))));
        }

        private static void VerifyUnchanged(XDocument old, XDocument current, int network)
        {
            var before = Units(old);
            var after = Units(current);
            if (before.Length != after.Length) throw new InvalidDataException("Network count changed.");
            for (int i = 0; i < before.Length; i++)
            {
                XElement Normalize(XElement unit)
                {
                    var copy = new XElement(unit);
                    copy.DescendantsAndSelf().Attributes("ID").Remove();
                    if (i + 1 == network) copy.Element("AttributeList")!.Element("NetworkSource")?.Remove();
                    return copy;
                }
                if (!XNode.DeepEquals(Normalize(before[i]), Normalize(after[i])))
                    throw new InvalidDataException($"Unexpected change in network {i + 1}.");
            }
            XElement? Interface(XDocument d) => GraphRoot(d).Element("AttributeList")!.Element("Interface");
            if (!XNode.DeepEquals(Interface(old), Interface(current))) throw new InvalidDataException("Interface changed.");
        }

        public string EditGraph(string softwarePath, string blockPath, int network, LogicNetwork replacement,
            bool dryRun, string revision)
        {
            if (_portal == null || _project is not ITransactionSupport project)
                throw new InvalidOperationException("Open a project with transaction support.");
            using var access = _portal.ExclusiveAccess("MCP: EditLadFbdNetwork");
            var block = GetBlock(softwarePath, blockPath);
            if (block == null || GetBlockPath(block) != blockPath || block.Parent is not PlcBlockGroup group)
                throw new InvalidDataException("Specify the exact path of an existing FC or FB.");
            var original = ReadGraph(softwarePath, blockPath);
            var changed = ReplaceGraph(original, network, replacement);
            var token = Revision(_project.Path, softwarePath, blockPath, network, GraphRoot(original), GraphRoot(changed));
            XElement Source(XDocument d) => Units(d)[network - 1].Element("AttributeList")!.Element("NetworkSource")!;
            if (dryRun)
                return new XElement("Preview", new XAttribute("revision", token), new XAttribute("network", network),
                    new XElement("Before", Source(original)), new XElement("After", Source(changed))).ToString();
            if (revision != token) throw new InvalidDataException("Missing or stale revision. Preview again.");
            var name = block.Name;
            var number = block.Number;
            var file = new FileInfo(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml"));
            void Import(XDocument doc)
            {
                doc.Save(file.FullName);
                using var tx = access.Transaction(project, "Replace LAD/FBD network");
                var imported = group.Blocks.Import(file, ImportOptions.Override).Single();
                if (imported.Name != name || imported.Number != number || GetBlockPath(imported) != blockPath)
                    throw new InvalidDataException("Block identity changed.");
                tx.CommitOnDispose();
            }
            string Compile()
            {
                var result = CompileService(group.Blocks.Find(name)) ?? throw new InvalidDataException("Compiler unavailable.");
                var diagnostics = string.Join(" | ", SclDiagnostics(result.Messages));
                if (result.ErrorCount > 0 || result.State == CompilerResultState.Error)
                    throw new InvalidDataException("Compilation failed. " + diagnostics);
                return $"Compiled {blockPath}, network {network}, warnings: {result.WarningCount}. Not saved. " + diagnostics;
            }
            try
            {
                Import(changed);
                try
                {
                    var result = Compile();
                    VerifyUnchanged(original, ReadGraph(softwarePath, blockPath), network);
                    return result;
                }
                catch (Exception ex)
                {
                    try
                    {
                        Import(original);
                        Compile();
                        VerifyUnchanged(original, ReadGraph(softwarePath, blockPath), 0);
                    }
                    catch (Exception restore)
                    {
                        var backup = Path.Combine(Path.GetTempPath(), "LadFbdBackup-" + Guid.NewGuid() + ".xml");
                        original.Save(backup);
                        throw new InvalidDataException($"Restore failed: {restore.Message}. Do not save. Original: {backup}", ex);
                    }
                    throw new InvalidDataException("Original block restored.", ex);
                }
            }
            finally { File.Delete(file.FullName); }
        }
    }
}
