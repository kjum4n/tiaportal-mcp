using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using TiaMcpServer.Siemens;
using SdkMcpServer = global::ModelContextProtocol.Server.McpServer;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [PortalIndependent]
        [McpServerTool(Name = "GetPlcsimStatus", Title = "List local PLCSIM instances", ReadOnly = true, OpenWorld = false, UseStructuredContent = true),
         Description("Check the local PLCSIM Advanced API and list registered simulation instances without connecting to a physical CPU.")]
        public static SimulationStatus GetPlcsimStatus() => PlcsimReader.Status();

        [PortalIndependent]
        [McpServerTool(Name = "ReadPlcsimTags", Title = "Read simulated PLC values", ReadOnly = true, OpenWorld = false, UseStructuredContent = true),
         Description("Read 1 to 256 symbolic tags or scalar DB fields from one local PLCSIM Advanced instance. Sequential samples, not an atomic snapshot. Values use invariant text.")]
        public static List<SimulationValue> ReadPlcsimTags(string instanceName, string[] tags)
        {
            try
            {
                return PlcsimReader.Read(instanceName, tags);
            }
            catch (Exception ex)
            {
                throw new McpException(ex.GetBaseException().Message, ex);
            }
        }

        [WriteTool]
        [McpServerTool(Name = "UploadPlcsimStation", Title = "Upload a simulated station to TIA", Destructive = false, OpenWorld = true, UseStructuredContent = true),
         Description("Preview station upload from the specified simulated CPU IPv4 via the isolated PLCSIM virtual adapter into an empty local project. Set dryRun=false to confirm. Writes only to the project, never saves or downloads.")]
        public static async Task<StationReadResult> UploadPlcsimStation(SdkMcpServer server, string ip,
            bool dryRun = true, CancellationToken cancellationToken = default)
        {
            WritePolicy.EnsureEnabled(nameof(UploadPlcsimStation));
            try
            {
                var preview = Portal.ReadSimulatedStation(ip, true);
                if (dryRun) return preview;
                if (server.ClientCapabilities?.Elicitation == null)
                    throw new McpException("Station upload requires a confirmation dialog.");
                var message = $"Upload station from {ip} via {preview.Adapter} into {preview.Project}? Confirm that the virtual network is isolated and the address belongs to PLCSIM.";
                if (!await ConfirmWriteAsync(server, message, cancellationToken).ConfigureAwait(false))
                {
                    preview.Message = "Cancelled. No connection attempted.";
                    return preview;
                }
                return Portal.ReadSimulatedStation(ip, false, preview);
            }
            catch (Exception ex) when (!(ex is McpException))
            {
                throw new McpException(ImportErrors.Describe(ex), ex);
            }
        }
    }

    public static partial class McpPrompts
    {
        [McpServerPrompt(Name = "GetPlcsimStatus"), Description("Check local PLCSIM Advanced availability")]
        public static string GetPlcsimStatus() => "Use the GetPlcsimStatus tool without parameters.";

        [McpServerPrompt(Name = "ReadPlcsimTags"), Description("Read simulated tags and data block fields")]
        public static string ReadPlcsimTags(string instanceName, string tags) =>
            $@"Provide tags as a JSON array of symbolic names.
Use the ReadPlcsimTags tool with these parameters:
- instanceName: {instanceName}
- tags: {tags}";

        [McpServerPrompt(Name = "UploadPlcsimStation"), Description("Read a simulated station into an empty TIA project")]
        public static string UploadPlcsimStation(string ip, string dryRun = "true") =>
            $@"Verify that the target is an isolated simulation before confirming.
Use the UploadPlcsimStation tool with these parameters:
- ip: {ip}
- dryRun: {NormalizeBool(dryRun)}";
    }
}
