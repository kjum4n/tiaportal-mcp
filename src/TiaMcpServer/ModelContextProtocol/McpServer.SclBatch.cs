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
        [WriteTool]
        [McpServerTool(Name = "CreateBlocksFromScl", Title = "Create blocks from SCL files", Destructive = false, OpenWorld = false, UseStructuredContent = true),
         Description("Preview named FC, FB, DB and OB declarations from a local .scl file or directory. Conflicts block the entire batch. Set dryRun=false for confirmed transactional generation and compilation. On compiler errors remove this batch. Does not save or download.")]
        public static async Task<SclBatchResult> CreateBlocksFromScl(SdkMcpServer server, string softwarePath,
            [Description("Absolute path to one SCL file or a folder of SCL files")] string sourcePath,
            [Description("Existing target block group for all files. Empty selects the root.")] string groupPath = "",
            [Description("Include .scl files in subdirectories")] bool recursive = false,
            bool dryRun = true, CancellationToken cancellationToken = default)
        {
            WritePolicy.EnsureEnabled(nameof(CreateBlocksFromScl));
            try
            {
                var batch = SclBatch.Read(sourcePath, recursive);
                var id = Portal.GetState().PortalId;
                var project = Portal.GetPortals().Single(x => x.PortalId == id).ProjectPath;
                var plan = Portal.PreviewSclBatch(softwarePath, groupPath, batch);
                if (dryRun) return plan;
                if (plan.Conflicts.Count != 0)
                    throw new McpException("Existing names, no changes: " + string.Join(", ", plan.Conflicts));
                if (server.ClientCapabilities?.Elicitation == null)
                    throw new McpException("An MCP confirmation dialog is required.");
                var names = plan.Files.Values.SelectMany(x => x).ToList();
                var message = $"Create {names.Count} blocks from {plan.Files.Count} SCL files in {project} / {softwarePath} / {groupPath}?\n" +
                    string.Join(", ", names.Take(30)) + (names.Count > 30 ? " ..." : "");
                if (!await ConfirmWriteAsync(server, message, cancellationToken).ConfigureAwait(false))
                {
                    plan.Message = "Cancelled. No blocks created.";
                    return plan;
                }
                return Portal.ApplySclBatch(softwarePath, groupPath, batch, () =>
                {
                    if (string.IsNullOrEmpty(project) || Portal.GetState().PortalId != id ||
                        !Portal.GetPortals().Any(x => x.PortalId == id && x.ProjectPath == project))
                        throw new McpException("Project changed during confirmation.");
                });
            }
            catch (Exception ex) when (!(ex is McpException))
            {
                throw new McpException(ImportErrors.Describe(ex), ex);
            }
        }
    }

    public static partial class McpPrompts
    {
        [McpServerPrompt(Name = "CreateBlocksFromScl"), Description("Create PLC blocks from SCL files")]
        public static string CreateBlocksFromScl(string softwarePath, string sourcePath, string groupPath = "",
            string recursive = "false", string dryRun = "true")
        {
            return $@"Review the preview and conflicts before generation. Do not save automatically.
Use the CreateBlocksFromScl tool with these parameters:
- softwarePath: {softwarePath}
- sourcePath: {sourcePath}
- groupPath: {groupPath}
- recursive: {NormalizeBool(recursive)}
- dryRun: {NormalizeBool(dryRun)}";
        }
    }
}
