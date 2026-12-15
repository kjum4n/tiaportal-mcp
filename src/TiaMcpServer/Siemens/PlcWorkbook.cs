using ClosedXML.Excel;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TiaMcpServer.Siemens
{
    public sealed class ExcelResult
    {
        public string File { get; set; } = "";
        public bool DryRun { get; set; }
        public int Tags { get; set; }
        public int GlobalDBs { get; set; }
        public int InstanceDBs { get; set; }
        public int Members { get; set; }
        public int SkippedTags { get; set; }
        public int SkippedDBs { get; set; }
        public List<string> Changes { get; } = new List<string>();
        public string Message { get; set; } = "";
    }

    // Columns in the first two sheets follow the ControlByte workbook format.
    public sealed class PlcWorkbook
    {
        private static readonly string[] TagHeaders = { "Name", "DataType", "LogicalAddress", "Comment", "TagTable" };
        private static readonly string[] DbHeaders = { "DbName", "MemberName", "DataType", "InitialValue", "Comment", "Retain", "Group", "Layout", "Complex" };
        internal HashSet<string> ComplexFields { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public List<string[]> Tags { get; } = new List<string[]>();
        public List<string[]> DB { get; } = new List<string[]>();
        public List<string[]> Details { get; } = new List<string[]>();

        public static string CheckPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path) ||
                !string.Equals(Path.GetExtension(path), ".xlsx", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Specify an absolute .xlsx file path.");
            return Path.GetFullPath(path);
        }

        public void Save(string path, bool overwrite)
        {
            path = CheckPath(path);
            string directory = Path.GetDirectoryName(path)!;
            Directory.CreateDirectory(directory);
            string temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                using (var book = new XLWorkbook())
                {
                    Sheet(book, "Tags", TagHeaders, Tags);
                    Sheet(book, "DB", DbHeaders, DB.Select(row => row.Concat(new[]
                    {
                        ComplexFields.Contains(row[0] + "\t" + row[1]) ? "Yes" : ""
                    }).ToArray()).ToList());
                    Sheet(book, "Details", new[] { "DbName", "Kind", "Section", "MemberPath", "DataType", "InitialValue", "Comment", "Remanence" }, Details);
                    book.SaveAs(temp);
                }
                if (overwrite && File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static void Sheet(XLWorkbook book, string title, string[] headers, List<string[]> rows)
        {
            var sheet = book.AddWorksheet(title);
            sheet.SheetView.FreezeRows(1);
            sheet.SheetView.FreezeColumns(1);
            sheet.Style.Font.FontName = "Calibri";
            sheet.Style.Font.FontSize = 11;
            sheet.Row(1).Height = 23;
            for (int i = 0; i < headers.Length; i++)
            {
                sheet.Cell(1, i + 1).Value = headers[i];
                sheet.Column(i + 1).Width = headers[i] == "Comment" || headers[i] == "MemberPath" ? 48 : 26;
            }
            var header = sheet.Range(1, 1, 1, headers.Length);
            header.Style.Fill.BackgroundColor = XLColor.FromHtml(title == "Details" ? "#526477" : "#006B70");
            header.Style.Font.Bold = true;
            header.Style.Font.FontColor = XLColor.White;
            if (rows.Count == 0) return;
            var body = sheet.Range(2, 1, rows.Count + 1, headers.Length);
            body.Style.NumberFormat.Format = "@";
            body.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            for (int r = 0; r < rows.Count; r++)
            {
                for (int c = 0; c < headers.Length; c++)
                {
                    var value = rows[r][c];
                    // ClosedXML treats one leading apostrophe as Excel's quote prefix.
                    sheet.Cell(r + 2, c + 1).Value = value.StartsWith("'") ? "'" + value : value;
                }
            }
            sheet.Range(1, 1, rows.Count + 1, headers.Length).SetAutoFilter();
        }

        public static PlcWorkbook Load(string path)
        {
            var data = new PlcWorkbook();
            using (var book = new XLWorkbook(CheckPath(path)))
            {
                Read(book, "Tags", TagHeaders, 5, data.Tags);
                var rows = new List<string[]>();
                Read(book, "DB", DbHeaders, 6, rows);
                foreach (var row in rows)
                {
                    if (row[8] != "") data.ComplexFields.Add(row[0] + "\t" + row[1]);
                    data.DB.Add(row.Take(8).ToArray());
                }
            }
            if (data.Tags.Count + data.DB.Count == 0)
                throw new InvalidDataException("No entries on Tags or DB.");
            return data;
        }

        private static void Read(XLWorkbook book, string name, string[] headers, int required, List<string[]> rows)
        {
            if (!book.TryGetWorksheet(name, out var sheet)) return;
            var columns = sheet.Row(1).CellsUsed().ToDictionary(c => c.GetString().Trim(), c => c.Address.ColumnNumber,
                StringComparer.OrdinalIgnoreCase);
            foreach (var key in headers.Take(required))
                if (!columns.ContainsKey(key)) throw new InvalidDataException($"{name}: missing column {key}.");

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in sheet.RowsUsed(XLCellsUsedOptions.Contents).Where(r => r.RowNumber() > 1))
            {
                string location = $"{name}!{row.RowNumber()}";
                string[] values = headers.Select(key =>
                {
                    if (!columns.TryGetValue(key, out int column)) return "";
                    var cell = row.Cell(column);
                    if (cell.HasFormula || cell.DataType == XLDataType.Error || cell.DataType == XLDataType.DateTime)
                        throw new InvalidDataException($"{location} {key}: use literal text, numbers or booleans.");
                    string value = cell.Value.ToString(CultureInfo.InvariantCulture);
                    return key == "Comment" ? value : value.Trim();
                }).ToArray();
                if (values.All(string.IsNullOrEmpty)) continue;
                bool tag = name == "Tags";
                if (values[0] == "" || (tag && (values[1] == "" || values[2] == "" || values[4] == "")) ||
                    (!tag && ((values[1] == "") != (values[2] == "") || (values[1] == "" && values.Skip(3).Take(3).Any(v => v != "")))))
                    throw new InvalidDataException($"{location}: incomplete entry.");
                string keyName = tag ? values[0] : values[0] + "\t" + values[1];
                if (!keys.Add(keyName)) throw new InvalidDataException($"{location}: duplicate {keyName}.");
                if (!tag)
                {
                    switch (values[5].ToLowerInvariant())
                    {
                        case "1": case "true": case "retain": values[5] = "Retain"; break;
                        case "0": case "false": case "nonretain": values[5] = "NonRetain"; break;
                        case "": break;
                        default: throw new InvalidDataException($"{location}: invalid Retain value.");
                    }
                    if (values[7] != "" && values[7] != "Standard" && values[7] != "Optimized")
                        throw new InvalidDataException($"{location}: invalid Layout.");
                }
                rows.Add(values);
            }
        }
    }
}
