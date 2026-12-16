using Siemens.Engineering;
using Siemens.Engineering.Upload;
using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace TiaMcpServer.Siemens
{
    public sealed class StationReadResult
    {
        public string Project { get; set; } = "";
        public string Adapter { get; set; } = "";
        public string Address { get; set; } = "";
        public string? Station { get; set; }
        public string Message { get; set; } = "";
        public bool DryRun { get; set; }
        public int Warnings { get; set; }
    }

    public partial class Portal
    {
        public static bool IsSimulationAdapter(string name) =>
            string.Equals(name, "Siemens PLCSIM Virtual Ethernet Adapter", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(name, "PLCSIM Virtual Ethernet Adapter", StringComparison.OrdinalIgnoreCase);

        public StationReadResult ReadSimulatedStation(string ip, bool dryRun, StationReadResult? approved = null)
        {
            if (!IPAddress.TryParse(ip, out var parsed) || parsed.AddressFamily != AddressFamily.InterNetwork ||
                parsed.ToString() != ip || parsed.GetAddressBytes()[0] >= 224 || parsed.GetAddressBytes()[0] == 0 || IPAddress.IsLoopback(parsed))
                throw new ArgumentException("Specify the IPv4 address of the simulated CPU.");
            if (_project is not Project project || project.Devices.Count != 0 || project.DeviceGroups.Count != 0 ||
                project.UngroupedDevicesGroup.Devices.Count != 0 || project.Subnets.Count != 0)
                throw new InvalidOperationException("Open an empty local TIA project without devices, device groups or subnets.");
            var provider = project.GetService<StationUploadProvider>()
                ?? throw new InvalidOperationException("Station upload is unavailable.");
            var mode = provider.Configuration.Modes.Find("PN/IE")
                ?? throw new InvalidOperationException("PN/IE mode unavailable.");
            var adapters = mode.PcInterfaces.Where(x => IsSimulationAdapter(x.Name)).ToArray();
            if (adapters.Length != 1)
                throw new InvalidOperationException("Expected exactly one PLCSIM Virtual Ethernet Adapter. No physical interface fallback.");
            var adapter = adapters[0];
            var result = new StationReadResult
            {
                Project = project.Path.FullName, Adapter = adapter.Name + "." + adapter.Number,
                Address = ip, DryRun = dryRun, Message = "Local configuration checked. No connection attempted."
            };
            if (dryRun) return result;
            if (approved == null || approved.Project != result.Project || approved.Address != ip || approved.Adapter != result.Adapter)
                throw new InvalidOperationException("Project or target changed since preview.");
            var address = adapter.Addresses.Find(ip) ?? adapter.Addresses.Create(ip);
            var upload = provider.StationUpload(address, configuration =>
                throw new InvalidOperationException("Station requires manual configuration in TIA: " + configuration.GetType().Name));
            if (upload.State == UploadResultState.Error || upload.UploadedStation == null)
                throw new InvalidOperationException("Station upload failed. Inspect the destination before saving. " +
                    string.Join(" | ", upload.Messages.Select(m => m.Message)));
            result.Station = upload.UploadedStation.Name;
            result.Warnings = upload.WarningCount;
            result.Message = "Station uploaded into the open project. Inspect with GetProjectTree and GetBlocks. Not saved.";
            return result;
        }
    }
}
