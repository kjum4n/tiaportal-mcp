using ModelContextProtocol.Server;
using System.ComponentModel;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpPrompts
    {
        [McpServerPrompt(Name = "ExportPlcExcel"), Description("Export PLC tags and data blocks to Excel")]
        public static string ExportPlcExcel(string softwarePath, string filePath, string overwrite = "false")
        {
            return $@"Export Tags, DB and read-only Details to a local .xlsx workbook.
Use the ExportPlcExcel tool with these parameters:
- softwarePath: {softwarePath}
- filePath: {filePath}
- overwrite: {NormalizeBool(overwrite)}";
        }

        [McpServerPrompt(Name = "ImportPlcExcel"), Description("Preview or import tags and global DBs from Excel")]
        public static string ImportPlcExcel(string softwarePath, string filePath, string dryRun = "true", string updateExisting = "false")
        {
            return $@"Show the planned changes before applying an Excel import. Do not save automatically.
Use the ImportPlcExcel tool with these parameters:
- softwarePath: {softwarePath}
- filePath: {filePath}
- dryRun: {NormalizeBool(dryRun)}
- updateExisting: {NormalizeBool(updateExisting)}";
        }
    }
}
