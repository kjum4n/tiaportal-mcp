using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpServer.Siemens
{
    public sealed class SimulationValue
    {
        public string Name { get; set; } = "";
        public string? DataType { get; set; }
        public string? Value { get; set; }
        public string? Error { get; set; }
    }

    public sealed class SimulationStatus
    {
        public bool ApiLoaded { get; set; }
        public string[] Instances { get; set; } = Array.Empty<string>();
        public string? Error { get; set; }
    }

    // Optional Siemens .NET API. No path, operation or remote host is supplied by the client.
    public static class PlcsimReader
    {
        private static readonly object Sync = new object();
        private static Type? manager;

        private static Type Manager()
        {
            if (manager != null) return manager;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
                @"Siemens\PLCSIMADV\API");
            if (!Directory.Exists(root))
                throw new FileNotFoundException("Local S7-PLCSIM Advanced API not installed: " + root);

            var files = Directory.GetFiles(root, "Siemens.Simatic.Simulation.Runtime*.dll", SearchOption.AllDirectories)
                .Where(f => f.IndexOf("x86.dll", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                try
                {
                    var assembly = Assembly.LoadFrom(file);
                    var type = assembly.GetType("Siemens.Simatic.Simulation.Runtime.SimulationRuntimeManager");
                    if (type != null) return manager = type;
                }
                catch (BadImageFormatException) { }
            }
            throw new FileNotFoundException("No compatible PLCSIM Advanced .NET x64 API under " + root);
        }

        private static object Member(object obj, string key)
        {
            var type = obj.GetType();
            return type.GetProperty(key)?.GetValue(obj) ?? type.GetField(key)?.GetValue(obj)
                ?? throw new MissingMemberException(type.FullName, key);
        }

        public static SimulationStatus Status()
        {
            lock (Sync)
            {
                var status = new SimulationStatus();
                try
                {
                    var type = Manager();
                    status.ApiLoaded = true;
                    var instances = type.GetProperty("RegisteredInstanceInfo")?.GetValue(null) as IEnumerable
                        ?? throw new MissingMemberException(type.FullName, "RegisteredInstanceInfo");
                    status.Instances = instances.Cast<object>().Select(i => (string)Member(i, "Name")).ToArray();
                }
                catch (Exception e)
                {
                    status.Error = e.GetBaseException().Message;
                }
                return status;
            }
        }

        public static List<SimulationValue> Read(string instanceName, string[] tags)
        {
            if (string.IsNullOrWhiteSpace(instanceName) || tags == null || tags.Length < 1 || tags.Length > 256 ||
                tags.Any(t => string.IsNullOrWhiteSpace(t) || t.Length > 1024))
                throw new ArgumentException("Specify a local instance and 1 to 256 non-empty tag names.");
            lock (Sync)
            {
                var type = Manager();
                var instance = type.GetMethod("CreateInterface", new[] { typeof(string) })?.Invoke(null, new object[] { instanceName })
                    ?? throw new InvalidOperationException("Cannot open the local PLCSIM instance.");
                try
                {
                    var api = instance.GetType().GetInterfaces().FirstOrDefault(i => i.Name == "IInstance") ?? instance.GetType();
                    var update = api.GetMethod("UpdateTagList", Type.EmptyTypes)
                        ?? throw new MissingMethodException(api.FullName, "UpdateTagList");
                    var read = api.GetMethod("Read", new[] { typeof(string) })
                        ?? throw new MissingMethodException(api.FullName, "Read");
                    update.Invoke(instance, null);
                    return ReadValues(tags, name => read.Invoke(instance, new object[] { name })!);
                }
                finally
                {
                    (instance as IDisposable)?.Dispose();
                }
            }
        }

        public static List<SimulationValue> ReadValues(IEnumerable<string> tags, Func<string, object> read)
        {
            var values = new List<SimulationValue>();
            foreach (string name in tags)
            {
                var item = new SimulationValue { Name = name };
                try
                {
                    var data = read(name);
                    item.DataType = Member(data, "Type").ToString();
                    switch (item.DataType)
                    {
                        case "Bool": case "Int8": case "Int16": case "Int32": case "Int64":
                        case "UInt8": case "UInt16": case "UInt32": case "UInt64":
                        case "Float": case "Double": case "Char": case "WChar":
                            item.Value = Convert.ToString(Member(data, item.DataType), CultureInfo.InvariantCulture);
                            break;
                        default:
                            item.Error = "Unsupported type. Specify a scalar field or array element.";
                            break;
                    }
                }
                catch (Exception e)
                {
                    item.Error = e.GetBaseException().Message;
                }
                values.Add(item);
            }
            return values;
        }
    }
}
