using ModelContextProtocol;
using ModelContextProtocol.Server;
using System;
using System.ComponentModel;
using System.Linq;
using System.Xml.Linq;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.ModelContextProtocol
{
    public static partial class McpServer
    {
        [WriteTool]
        [McpServerTool(Name = "EditLadFbdNetwork", Title = "Replace a LAD or FBD network", Destructive = true, OpenWorld = false),
         Description("Replace one entire 1-based FC/FB network using existing local Input, Output and Static pins only. Use PreviewLadFbd network syntax. First preview and review Before/After. Then pass the returned revision and dryRun=false. Compiles without saving or downloading.")]
        public static string EditLadFbdNetwork(string softwarePath, string blockPath, int network,
            LogicNetwork replacement, bool dryRun = true, string revision = "")
        {
            WritePolicy.EnsureEnabled(nameof(EditLadFbdNetwork));
            try { return Portal.EditGraph(softwarePath, blockPath, network, replacement, dryRun, revision); }
            catch (Exception e) { throw new McpException(ImportErrors.Describe(e), e); }
        }

        [PortalIndependent]
        [McpServerTool(Name = "PreviewLadFbd", Title = "Preview LAD or FBD networks", ReadOnly = true, OpenWorld = false),
         Description("Build TIA V21 graphical FC/FB XML offline. Each network has output and branches, e.g. { \"output\":\"Run\", \"branches\":[[\"Start\",\"!Fault\"],[\"Manual\"]] }. OR of AND branches. Use instruction BOOL (default), TON/TOF/TP (preset ms), CTU/CTD (preset INT and control reset/load), R_TRIG/F_TRIG (edge), SR/RS (control reset/set). Optional valueOutput exposes ET or CV. Stateful networks create FB with static instance (default Mem_output).")]
        public static string PreviewLadFbd(string name, string language, LogicNetwork[] networks)
        {
            try { return LadFbd.Build(name, language, networks).ToString(); }
            catch (ArgumentException e) { throw new McpException(e.Message, e); }
        }

        [WriteTool]
        [McpServerTool(Name = "CreateLadFbd", Title = "Create LAD or FBD networks", Destructive = false, OpenWorld = false),
         Description("Create and compile a new LAD or FBD FC or stateful FB. Set instruction to BOOL, TON/TOF/TP (preset ms), CTU/CTD (preset INT, control reset/load), R_TRIG/F_TRIG, SR/RS (control reset/set). Optional valueOutput exposes ET or CV. Same networks as PreviewLadFbd. dryRun=true returns XML only. Never replaces a block, saves or downloads.")]
        public static string CreateLadFbd(string softwarePath, string name, string language, LogicNetwork[] networks,
            string groupPath = "", bool dryRun = true)
        {
            WritePolicy.EnsureEnabled(nameof(CreateLadFbd));
            try
            {
                var doc = LadFbd.Build(name, language, networks);
                return dryRun ? doc.ToString() : Portal.CreateGraph(softwarePath, groupPath, doc);
            }
            catch (Exception e) { throw new McpException(ImportErrors.Describe(e), e); }
        }

        [McpServerTool(Name = "ReadLadFbd", Title = "Read LAD or FBD networks", ReadOnly = true, OpenWorld = false),
         Description("Inspect a consistent graphical block. Set network=0 for the network index or use a 1-based network number for FlgNet parts and wires.")]
        public static string ReadLadFbd(string softwarePath, string blockPath, int network = 0)
        {
            try
            {
                var units = Portal.ReadGraph(softwarePath, blockPath).Descendants("SW.Blocks.CompileUnit").ToArray();
                if (network < 0 || network > units.Length) throw new ArgumentOutOfRangeException(nameof(network));
                var result = new XElement("Networks", new XAttribute("count", units.Length));
                foreach (var item in units.Select((node, i) => new { node, index = i + 1 }))
                {
                    if (network != 0 && item.index != network) continue;
                    var attrs = item.node.Element("AttributeList");
                    var graph = attrs?.Element("NetworkSource")?.Elements().FirstOrDefault(e => e.Name.LocalName == "FlgNet");
                    var title = item.node.Descendants("MultilingualText").FirstOrDefault(t =>
                        (string?)t.Attribute("CompositionName") == "Title")?.Descendants("Text").FirstOrDefault(t => t.Value.Length > 0);
                    result.Add(new XElement("Network", new XAttribute("number", item.index),
                        new XAttribute("language", attrs?.Element("ProgrammingLanguage")?.Value ?? ""),
                        new XAttribute("title", title?.Value ?? ""),
                        new XAttribute("parts", graph?.Descendants().Count(e => e.Name.LocalName == "Part") ?? 0),
                        network == 0 ? null : graph ?? throw new McpException("Network has no FlgNet.")));
                }
                return result.ToString();
            }
            catch (Exception e) { throw new McpException(ImportErrors.Describe(e), e); }
        }
    }

    public static partial class McpPrompts
    {
        [McpServerPrompt(Name = "EditLadFbdNetwork"), Description("Replace one network after reviewing a preview")]
        public static string EditLadFbdNetwork(string softwarePath, string blockPath, string network,
            string replacement, string dryRun = "true", string revision = "") =>
            $@"Review Before and After before applying. Do not save automatically.
Use the EditLadFbdNetwork tool with these parameters:
- softwarePath: {softwarePath}
- blockPath: {blockPath}
- network: {network}
- replacement: {replacement}
- dryRun: {NormalizeBool(dryRun)}
- revision: {revision}";

        [McpServerPrompt(Name = "PreviewLadFbd"), Description("Preview graphical logic for a new function")]
        public static string PreviewLadFbd(string name, string language, string networks) =>
            $@"Use the PreviewLadFbd tool with these parameters:
- name: {name}
- language: {language}
- networks: {networks}";

        [McpServerPrompt(Name = "CreateLadFbd"), Description("Create a graphical function with Boolean pins")]
        public static string CreateLadFbd(string softwarePath, string name, string language, string networks,
            string groupPath = "", string dryRun = "true") =>
            $@"Review the networks before creation. Do not save automatically.
Use the CreateLadFbd tool with these parameters:
- softwarePath: {softwarePath}
- name: {name}
- language: {language}
- networks: {networks}
- groupPath: {groupPath}
- dryRun: {NormalizeBool(dryRun)}";

        [McpServerPrompt(Name = "ReadLadFbd"), Description("Inspect the networks of a graphical block")]
        public static string ReadLadFbd(string softwarePath, string blockPath, string network = "0") =>
            $@"Use the ReadLadFbd tool with these parameters:
- softwarePath: {softwarePath}
- blockPath: {blockPath}
- network: {network}";
    }
}
