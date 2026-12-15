using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TiaMcpServer.Siemens;
using SdkMcpServer = global::ModelContextProtocol.Server.McpServer;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [McpServerTool(Name = "ExportPlcExcel", Title = "Export PLC tags and DBs to Excel", OpenWorld = false, Destructive = true, UseStructuredContent = true),
         Description("Export PLC tags and global DB declarations to an absolute .xlsx file. Details lists nested fields and instance DBs for reference. Existing files require overwrite=true.")]
        public static ExcelResult ExportPlcExcel(string softwarePath, string filePath, bool overwrite = false)
        {
            try
            {
                return Portal.ExportExcel(softwarePath, filePath, overwrite);
            }
            catch (Exception ex)
            {
                throw new McpException(ImportErrors.Describe(ex), ex);
            }
        }

        [WriteTool]
        [McpServerTool(Name = "ImportPlcExcel", Title = "Import tags and global DBs from Excel", OpenWorld = false, Destructive = true, UseStructuredContent = true),
         Description("Preview .xlsx Tags and/or DB sheets. Defaults to skipping existing objects. updateExisting=true edits tags and merges flat DB fields by name, without deletions. Details ignored. dryRun=false requires interactive confirmation and a transaction. Compile and review before saving.")]
        public static async Task<ExcelResult> ImportPlcExcel(SdkMcpServer server, string softwarePath, string filePath,
            bool dryRun = true, bool updateExisting = false, CancellationToken cancellationToken = default)
        {
            WritePolicy.EnsureEnabled(nameof(ImportPlcExcel));
            try
            {
                var data = PlcWorkbook.Load(filePath);
                var portalId = Portal.GetState().PortalId;
                var project = Portal.GetPortals().Single(x => x.PortalId == portalId).ProjectPath;
                var preview = Portal.ImportExcel(softwarePath, filePath, data, updateExisting, true);
                if (dryRun || preview.Changes.Count == 0) return preview;
                if (server.ClientCapabilities?.Elicitation == null)
                    throw new McpException("Import requires an MCP client with elicitation support.");
                var message = $"Import {filePath} into {softwarePath}? {preview.Message}\n" +
                    string.Join("\n", preview.Changes.Take(12)) + (preview.Changes.Count > 12 ? "\n..." : "");
                if (!await ConfirmWriteAsync(server, message, cancellationToken).ConfigureAwait(false))
                {
                    preview.Message = "Import cancelled. No changes applied.";
                    return preview;
                }
                return Guarded(nameof(ImportPlcExcel), () =>
                {
                    if (string.IsNullOrEmpty(project) || Portal.GetState().PortalId != portalId ||
                        !Portal.GetPortals().Any(x => x.PortalId == portalId && x.ProjectPath == project))
                        throw new McpException("Active project changed during Excel confirmation.");
                    return Portal.ImportExcel(softwarePath, filePath, data, updateExisting, false, preview);
                });
            }
            catch (Exception ex) when (!(ex is McpException))
            {
                throw new McpException(ImportErrors.Describe(ex), ex);
            }
        }
    }
}
