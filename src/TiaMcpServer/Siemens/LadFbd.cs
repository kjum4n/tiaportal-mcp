using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    public sealed class LogicNetwork
    {
        public string Output { get; set; } = "";
        public string[][] Branches { get; set; } = Array.Empty<string[]>();
    }

    public static class LadFbd
    {
        private const string Root = "http://www.siemens.com/automation/Openness/SW/";
        private static readonly XNamespace F = Root + "NetworkSource/FlgNet/v5";
        private static readonly XNamespace S = Root + "Interface/v5";

        public static XDocument Build(string name, string language, LogicNetwork[] networks)
        {
            if (language != "LAD" && language != "FBD") throw new ArgumentException("Expected LAD or FBD.");
            if (networks == null || networks.Length < 1 || networks.Length > 64)
                throw new ArgumentException("Specify 1..64 networks.");
            void Check(string symbol)
            {
                if (symbol == null || !Regex.IsMatch(symbol, @"\A[\p{L}_][\p{L}_0-9]{0,63}\z"))
                    throw new ArgumentException($"Invalid identifier '{symbol}'.");
            }
            Check(name);
            var inputs = new List<string>();
            var outputs = new List<string>();
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var net in networks)
            {
                if (net?.Branches == null || net.Branches.Length < 1 || net.Branches.Length > 16)
                    throw new ArgumentException("Specify 1..16 parallel branches per network.");
                Check(net.Output);
                if (!symbols.Add(net.Output)) throw new ArgumentException("Repeated output or input/output collision.");
                outputs.Add(net.Output);
                foreach (var branch in net.Branches)
                {
                    if (branch == null || branch.Length < 1 || branch.Length > 16)
                        throw new ArgumentException("Specify 1..16 contacts per branch.");
                    foreach (var item in branch)
                    {
                        var input = Operand(item ?? "");
                        Check(input);
                        if (symbols.Add(input)) inputs.Add(input);
                        else if (!inputs.Contains(input)) throw new ArgumentException($"Output reused or inconsistent case: {input}.");
                    }
                }
            }

            XElement Section(string key, IEnumerable<string> names) =>
                new XElement(S + "Section", new XAttribute("Name", key),
                    names.Select(n => new XElement(S + "Member", new XAttribute("Name", n), new XAttribute("Datatype", "Bool"))));
            var sections = new XElement(S + "Sections", Section("Input", inputs), Section("Output", outputs),
                Section("InOut", Array.Empty<string>()), Section("Temp", Array.Empty<string>()),
                Section("Constant", Array.Empty<string>()),
                new XElement(S + "Section", new XAttribute("Name", "Return"),
                    new XElement(S + "Member", new XAttribute("Name", "Ret_Val"), new XAttribute("Datatype", "Void"))));
            return new XDocument(new XElement("Document", new XElement("Engineering", new XAttribute("version", "V21")),
                new XElement("SW.Blocks.FC", new XAttribute("ID", "0"),
                    new XElement("AttributeList", new XElement("AutoNumber", true), new XElement("Interface", sections),
                        new XElement("MemoryLayout", "Optimized"), new XElement("Name", name), new XElement("Namespace", ""),
                        new XElement("ProgrammingLanguage", language)),
                    new XElement("ObjectList", networks.Select((net, i) =>
                        new XElement("SW.Blocks.CompileUnit", new XAttribute("ID", (i + 1).ToString("X")),
                            new XAttribute("CompositionName", "CompileUnits"),
                            new XElement("AttributeList", new XElement("NetworkSource", Graph(net, language == "LAD")),
                                new XElement("ProgrammingLanguage", language))))))));
        }

        private static string Operand(string value) => value.StartsWith("!") ? value.Substring(1) : value;

        private static XElement Graph(LogicNetwork net, bool lad)
        {
            int id = 21;
            var accesses = new List<XElement>();
            var parts = new List<XElement>();
            var wires = new XElement(F + "Wires");
            XAttribute U(int n) => new XAttribute("UId", n);
            XAttribute N(string n) => new XAttribute("Name", n);
            XElement Pin(int part, string pin) => new XElement(F + "NameCon", U(part), N(pin));
            XElement Access(string name)
            {
                int uid = id++;
                accesses.Add(new XElement(F + "Access", U(uid), new XAttribute("Scope", "LocalVariable"),
                    new XElement(F + "Symbol", new XElement(F + "Component", N(Operand(name))))));
                return new XElement(F + "IdentCon", U(uid));
            }
            int Part(string name, int count = 0, IEnumerable<string>? negated = null)
            {
                int uid = id++;
                parts.Add(new XElement(F + "Part", N(name), U(uid),
                    count == 0 ? null : new XElement(F + "TemplateValue", N("Card"), new XAttribute("Type", "Cardinality"), count),
                    negated?.Select(pin => new XElement(F + "Negated", N(pin)))));
                return uid;
            }
            void Wire(params XElement[] ends) => wires.Add(new XElement(F + "Wire", U(id++), ends));

            var rail = new List<XElement> { new XElement(F + "Powerrail") };
            var feeds = new List<XElement>();
            foreach (var branch in net.Branches)
            {
                if (lad)
                {
                    int last = 0;
                    foreach (var item in branch)
                    {
                        int contact = Part("Contact", negated: item.StartsWith("!") ? new[] { "operand" } : null);
                        Wire(Access(item), Pin(contact, "operand"));
                        if (last == 0) rail.Add(Pin(contact, "in"));
                        else Wire(Pin(last, "out"), Pin(contact, "in"));
                        last = contact;
                    }
                    feeds.Add(Pin(last, "out"));
                }
                else if (branch.Length == 1 && !branch[0].StartsWith("!"))
                    feeds.Add(Access(branch[0]));
                else
                {
                    int gate = Part("A", branch.Length, branch.Select((v, i) => v.StartsWith("!") ? "in" + (i + 1) : "").Where(v => v != ""));
                    for (int i = 0; i < branch.Length; i++) Wire(Access(branch[i]), Pin(gate, "in" + (i + 1)));
                    feeds.Add(Pin(gate, "out"));
                }
            }
            if (lad) Wire(rail.ToArray());
            var signal = feeds[0];
            if (feeds.Count > 1)
            {
                int gate = Part("O", feeds.Count);
                for (int i = 0; i < feeds.Count; i++) Wire(feeds[i], Pin(gate, "in" + (i + 1)));
                signal = Pin(gate, "out");
            }
            int coil = Part("Coil");
            Wire(signal, Pin(coil, "in"));
            Wire(Access(net.Output), Pin(coil, "operand"));
            return new XElement(F + "FlgNet", new XElement(F + "Parts", accesses, parts), wires);
        }
    }
}
