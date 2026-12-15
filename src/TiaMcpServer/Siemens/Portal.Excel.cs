using Siemens.Engineering;
using Siemens.Engineering.SW.Blocks;
using Siemens.Engineering.SW.Tags;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    public partial class Portal
    {
        private static readonly XNamespace InterfaceV5 = "http://www.siemens.com/automation/Openness/SW/Interface/v5";
        private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;

        private XDocument ExcelXml(Action<FileInfo> export)
        {
            var directory = CreateTempExportDirectory();
            try
            {
                var file = new FileInfo(Path.Combine(directory, "object.xml"));
                export(file);
                return XDocument.Load(file.FullName, LoadOptions.PreserveWhitespace);
            }
            finally
            {
                DeleteTempExportDirectory(directory);
            }
        }

        private IEnumerable<string[]> ExcelTags(PlcTagTable table, string path, string culture)
        {
            var xml = ExcelXml(f => table.Export(f, ExportOptions.None));
            foreach (var tag in xml.Descendants("SW.Tags.PlcTag"))
            {
                var attributes = tag.Element("AttributeList")!;
                var comment = tag.Descendants("MultilingualTextItem").Select(x => x.Element("AttributeList"))
                    .FirstOrDefault(a => (string?)a?.Element("Culture") == culture);
                yield return new[] { attributes.Element("Name")!.Value, attributes.Element("DataTypeName")!.Value,
                    attributes.Element("LogicalAddress")?.Value ?? "", comment?.Element("Text")?.Value ?? "", path };
            }
        }

        private static XElement? ExcelComment(XElement member, string culture) =>
            member.Element(member.Name.Namespace + "Comment")?.Elements()
                .FirstOrDefault(x => (string?)x.Attribute("Lang") == culture);

        private static string[] MemberValues(XElement member, string culture) => new[]
        {
            (string?)member.Attribute("Name") ?? (string?)member.Attribute("Path") ?? "",
            (string?)member.Attribute("Datatype") ?? "",
            member.Element(member.Name.Namespace + "StartValue")?.Value ?? "",
            ExcelComment(member, culture)?.Value ?? "",
            (string?)member.Attribute("Remanence") ?? ""
        };

        public ExcelResult ExportExcel(string softwarePath, string filePath, bool overwrite)
        {
            GetPlcSoftwareOrThrow(softwarePath);
            var result = new ExcelResult { File = PlcWorkbook.CheckPath(filePath) };
            var culture = _project!.LanguageSettings.EditingLanguage.Culture.Name;
            var data = new PlcWorkbook();
            foreach (var table in GetTagTables(softwarePath))
                data.Tags.AddRange(ExcelTags(table, GetTagTablePath(table), culture));

            foreach (var block in GetBlocks(softwarePath).OfType<DataBlock>())
            {
                var path = GetBlockPath(block);
                var name = block.Name;
                var group = path.Substring(0, path.Length - name.Length).TrimEnd('/');
                bool global = block is GlobalDB;
                if (global) result.GlobalDBs++;
                else result.InstanceDBs++;
                if (!block.IsConsistent || block.IsKnowHowProtected)
                    throw new InvalidDataException($"Cannot export '{path}': inconsistent or protected DB.");
                var xml = ExcelXml(f => block.Export(f, ExportOptions.None));
                var attributes = xml.Root!.Elements().Single(x => x.Name.LocalName.StartsWith("SW.Blocks.")).Element("AttributeList")!;
                var layout = attributes.Element("MemoryLayout")?.Value ?? "";
                var sections = attributes.Element("Interface")?.Elements().FirstOrDefault(x => x.Name.LocalName == "Sections");
                if (sections == null) throw new InvalidDataException($"No interface for '{path}'.");
                XNamespace ns = sections.Name.Namespace;
                int count = data.DB.Count;
                foreach (var section in sections.Elements(ns + "Section"))
                {
                    foreach (var m in section.Descendants().Where(e => e.Name == ns + "Member" || e.Name == ns + "Subelement"))
                    {
                        var values = MemberValues(m, culture);
                        if (global && m.Parent == section)
                        {
                            if (m.Elements(ns + "Sections").Any() || m.Elements(ns + "Subelement").Any())
                                data.ComplexFields.Add(name + "\t" + values[0]);
                            data.DB.Add(new[] { name }.Concat(values).Concat(new[] { group, layout }).ToArray());
                            result.Members++;
                        }
                        else
                        {
                            var field = string.Join(".", m.AncestorsAndSelf().Where(e => e.Name == ns + "Member" || e.Name == ns + "Subelement")
                                .Reverse().Select(e => (string?)e.Attribute("Name") ?? (string?)e.Attribute("Path")));
                            data.Details.Add(new[] { path, global ? "Nested" : "InstanceDB", (string?)section.Attribute("Name") ?? "", field }
                                .Concat(values.Skip(1)).ToArray());
                        }
                    }
                }
                if (global && count == data.DB.Count)
                    data.DB.Add(new[] { name, "", "", "", "", "", group, layout });
            }
            result.Tags = data.Tags.Count;
            data.Save(result.File, overwrite);
            result.Message = $"Exported {result.Tags} tags, {result.GlobalDBs} global DBs and {result.InstanceDBs} instance DBs. Details is read-only. Comment language: {culture}.";
            return result;
        }

        private static void SetExcelMember(XElement m, string[] row, string culture)
        {
            var ns = m.Name.Namespace;
            if (row[5] != "") m.SetAttributeValue("Remanence", row[5]);
            var comment = m.Element(ns + "Comment");
            var text = ExcelComment(m, culture);
            if (text != null) text.Value = row[4];
            else if (row[4] != "")
            {
                if (comment == null)
                {
                    comment = new XElement(ns + "Comment");
                    var start = m.Element(ns + "StartValue");
                    if (start != null) start.AddBeforeSelf(comment);
                    else m.Add(comment);
                }
                comment.Add(new XElement(ns + "MultiLanguageText", new XAttribute("Lang", culture), row[4]));
            }
            m.SetElementValue(ns + "StartValue", row[3] == "" ? null : row[3]);
        }

        private static XDocument NewExcelDb(string name, string layout)
        {
            var ns = InterfaceV5;
            return new XDocument(new XElement("Document", new XElement("SW.Blocks.GlobalDB", new XAttribute("ID", "0"),
                new XElement("AttributeList", new XElement("AutoNumber", true),
                    new XElement("Interface", new XElement(ns + "Sections", new XElement(ns + "Section", new XAttribute("Name", "Static")))),
                    new XElement("MemoryLayout", layout == "" ? "Optimized" : layout),
                    new XElement("Name", name), new XElement("Namespace", ""), new XElement("ProgrammingLanguage", "DB")))));
        }

        private void WriteExcelDb(PlcBlockGroup group, XDocument xml, bool replace)
        {
            var directory = CreateTempExportDirectory();
            try
            {
                var file = new FileInfo(Path.Combine(directory, "db.xml"));
                xml.Save(file.FullName, SaveOptions.DisableFormatting);
                group.Blocks.Import(file, replace ? ImportOptions.Override : ImportOptions.None);
            }
            finally
            {
                DeleteTempExportDirectory(directory);
            }
        }

        public ExcelResult ImportExcel(string softwarePath, string path, PlcWorkbook data, bool updateExisting, bool dryRun,
            ExcelResult? expected = null)
        {
            GetPlcSoftwareOrThrow(softwarePath);
            var culture = _project!.LanguageSettings.EditingLanguage.Culture.Name;
            var result = new ExcelResult { File = path, DryRun = dryRun };
            var writes = new List<Action>();
            if (data.Tags.Count > 0)
            {
                var tables = GetTagTables(softwarePath).ToDictionary(t => GetTagTablePath(t), NameComparer);
                var existing = tables.SelectMany(t => ExcelTags(t.Value, t.Key, culture)).ToDictionary(t => t[0], NameComparer);
                foreach (var batch in data.Tags.GroupBy(t => t[4], NameComparer))
                {
                    var tableName = batch.Key;
                    tables.TryGetValue(tableName, out var table);
                    var pending = new List<Action>();
                    foreach (var row in batch)
                    {
                        var name = row[0];
                        bool found = existing.TryGetValue(name, out var old);
                        if (found && (!updateExisting || row.SequenceEqual(old!)))
                        {
                            result.SkippedTags++;
                            continue;
                        }
                        if (found && (old![0] != name || !NameComparer.Equals(old[4], tableName)))
                            throw new InvalidDataException($"Tag '{name}' already belongs to '{old[4]}'.");
                        result.Tags++;
                        result.Changes.Add($"{(found ? "Update" : "Create")} tag {tableName}/{name}");
                        pending.Add(() =>
                        {
                            var tag = found ? table!.Tags.Find(name) : table!.Tags.Create(name, row[1], row[2]);
                            if (tag == null || tag.IsSafety) throw new InvalidDataException($"Cannot edit tag '{name}'.");
                            if (found && old![1] != row[1]) tag.DataTypeName = row[1];
                            if (found && old![2] != row[2]) tag.LogicalAddress = row[2];
                            if (row[3] != (old?[3] ?? ""))
                                tag.Comment.Items.First(item => item.Language.Culture.Name == culture).Text = row[3];
                        });
                    }
                    if (pending.Count == 0) continue;
                    if (table == null)
                    {
                        // A literal slash can be part of the name of an existing Siemens table.
                        // New tables are created at the root, with the exact Excel name.
                        result.Changes.Add("Create table " + tableName);
                        writes.Add(() => table = GetPlcSoftwareOrThrow(softwarePath).TagTableGroup.TagTables.Create(tableName));
                    }
                    writes.AddRange(pending);
                }
            }

            if (data.DB.Count > 0)
            {
                var blocks = GetBlocks(softwarePath).ToLookup(b => b.Name, NameComparer);
                foreach (var batch in data.DB.GroupBy(r => r[0], NameComparer))
                {
                    var name = batch.Key;
                    var first = batch.First();
                    var groupPath = first[6];
                    var layout = first[7];
                    if (batch.Any(r => r[6] != groupPath || r[7] != layout || (r[1] == "" && batch.Count() > 1)))
                        throw new InvalidDataException($"Conflicting rows for DB '{name}'.");
                    var block = blocks[name].SingleOrDefault();
                    if (block != null && !updateExisting)
                    {
                        result.SkippedDBs++;
                        continue;
                    }
                    var group = GetPlcBlockGroupByPath(softwarePath, groupPath)
                        ?? throw new InvalidDataException($"Unknown DB group '{groupPath}'.");
                    if (block != null && (!(block is GlobalDB) || !block.IsConsistent || block.IsKnowHowProtected ||
                        !NameComparer.Equals(GetBlockPath(block), JoinPath(groupPath, name))))
                        throw new InvalidDataException($"'{name}' is not a writable global DB in '{groupPath}'.");
                    var xml = block == null ? NewExcelDb(name, layout) : ExcelXml(f => block.Export(f, ExportOptions.None));
                    var attrs = xml.Root!.Element("SW.Blocks.GlobalDB")!.Element("AttributeList")!;
                    if (layout != "" && attrs.Element("MemoryLayout")?.Value != layout)
                        throw new InvalidDataException($"Cannot change layout of '{name}'.");
                    var sections = attrs.Element("Interface")!.Elements().Single();
                    var ns = sections.Name.Namespace;
                    var section = sections.Elements(ns + "Section").Single(e => (string?)e.Attribute("Name") == "Static");
                    bool changed = block == null;
                    foreach (var row in batch.Where(r => r[1] != ""))
                    {
                        var m = section.Elements(ns + "Member").SingleOrDefault(e => NameComparer.Equals((string?)e.Attribute("Name"), row[1]));
                        if (m != null)
                        {
                            var current = MemberValues(m, culture);
                            // TIA omits the default NonRetain attribute when re-exporting.
                            bool sameRetention = row[5] == "" || current[4] == row[5] ||
                                (current[4] == "" && row[5] == "NonRetain");
                            if (sameRetention && current.Take(4).SequenceEqual(row.Skip(1).Take(4))) continue;
                            if (current[0] != row[1] || current[1] != row[2] || m.Elements(ns + "Sections").Any() || m.Elements(ns + "Subelement").Any())
                                throw new InvalidDataException($"Cannot change type or complex field '{name}.{row[1]}'.");
                        }
                        else
                        {
                            if (row[2].Equals("Struct", StringComparison.OrdinalIgnoreCase) || data.ComplexFields.Contains(name + "\t" + row[1]))
                                throw new InvalidDataException($"Nested structure '{name}.{row[1]}' needs an existing definition.");
                            m = new XElement(ns + "Member", new XAttribute("Name", row[1]), new XAttribute("Datatype", row[2]));
                            section.Add(m);
                        }
                        SetExcelMember(m, row, culture);
                        changed = true;
                        result.Members++;
                    }
                    if (!changed)
                    {
                        result.SkippedDBs++;
                        continue;
                    }
                    result.GlobalDBs++;
                    result.Changes.Add($"{(block == null ? "Create" : "Update")} DB {name}");
                    writes.Add(() => WriteExcelDb(group, xml, block != null));
                }
            }
            if (!dryRun)
            {
                if (expected == null || !expected.Changes.SequenceEqual(result.Changes) ||
                    _transactionThreadId != System.Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException("Import requires an unchanged preview and an active TIA transaction.");
                foreach (var write in writes) write();
            }
            result.Message = $"{(dryRun ? "Preview only" : "Applied in memory")}: {result.Tags} tags, {result.GlobalDBs} global DBs. " +
                $"Skipped {result.SkippedTags} tags and {result.SkippedDBs} DBs. Details ignored. Language: {culture}.";
            return result;
        }
    }
}
