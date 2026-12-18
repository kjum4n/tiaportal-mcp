using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpServer.Siemens
{
    public sealed class LogicNetwork
    {
        public string Instruction { get; set; } = "BOOL";
        public int? Preset { get; set; }
        public string? ValueOutput { get; set; }
        public string? Control { get; set; }
        public string? Instance { get; set; }
        public string Output { get; set; } = "";
        public string[][] Branches { get; set; } = Array.Empty<string[]>();
    }

    public static class LadFbd
    {
        private const string Root = "http://www.siemens.com/automation/Openness/SW/";
        private static readonly XNamespace F = Root + "NetworkSource/FlgNet/v5";
        internal static string State(LogicNetwork net) => net.Instance ?? "Mem_" + net.Output;

        internal static string? StateType(LogicNetwork net) => net.Instruction switch
        {
            "BOOL" => null,
            "TON" or "TOF" or "TP" => net.Instruction + "_TIME",
            "CTU" or "CTD" => net.Instruction + "_INT",
            "R_TRIG" or "F_TRIG" or "SR" or "RS" => "Bool",
            _ => throw new ArgumentException("Expected BOOL, TON, TOF, TP, CTU, CTD, R_TRIG, F_TRIG, SR or RS.")
        };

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
            var outputs = new List<XElement>();
            var statics = new List<XElement>();
            var symbols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var net in networks)
            {
                if (net?.Branches == null || net.Branches.Length < 1 || net.Branches.Length > 16)
                    throw new ArgumentException("Specify 1..16 parallel branches per network.");
                Check(net.Output);
                if (!symbols.Add(net.Output)) throw new ArgumentException("Repeated output or input/output collision.");
                outputs.Add(new XElement(S + "Member", new XAttribute("Name", net.Output), new XAttribute("Datatype", "Bool")));
                var type = StateType(net);
                bool counter = net.Instruction is "CTU" or "CTD";
                bool timer = net.Instruction is "TON" or "TOF" or "TP";
                if (timer || counter)
                {
                    if (!net.Preset.HasValue || net.Preset < 0 || (counter && net.Preset > short.MaxValue))
                        throw new ArgumentException("Specify non-negative preset (timer ms or INT count).");
                }
                else if (net.Preset != null) throw new ArgumentException("Unexpected preset.");
                if (net.ValueOutput != null)
                {
                    if (!timer && !counter) throw new ArgumentException("Only timers and counters have ET or CV.");
                    Check(net.ValueOutput);
                    if (!symbols.Add(net.ValueOutput)) throw new ArgumentException("Duplicate ET/CV output.");
                    outputs.Add(new XElement(S + "Member", new XAttribute("Name", net.ValueOutput),
                        new XAttribute("Datatype", timer ? "Time" : "Int")));
                }
                if (type != null)
                {
                    string state = State(net);
                    Check(state);
                    if (!symbols.Add(state)) throw new ArgumentException($"Duplicate state '{state}'.");
                    statics.Add(new XElement(S + "Member", new XAttribute("Name", state), new XAttribute("Datatype", type)));
                }
                else if (net.Instance != null) throw new ArgumentException("BOOL does not use state.");
                if (counter || net.Instruction is "SR" or "RS")
                {
                    Check(net.Control ?? "");
                    if (symbols.Add(net.Control!)) inputs.Add(net.Control!);
                    else if (!inputs.Contains(net.Control!)) throw new ArgumentException("Control must be a BOOL input.");
                }
                else if (net.Control != null) throw new ArgumentException("Unexpected control.");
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
            var sections = new XElement(S + "Sections", Section("Input", inputs), new XElement(S + "Section", new XAttribute("Name", "Output"), outputs),
                Section("InOut", Array.Empty<string>()),
                statics.Count == 0 ? null : new XElement(S + "Section", new XAttribute("Name", "Static"), statics),
                Section("Temp", Array.Empty<string>()),
                Section("Constant", Array.Empty<string>()),
                statics.Count > 0 ? null : new XElement(S + "Section", new XAttribute("Name", "Return"),
                    new XElement(S + "Member", new XAttribute("Name", "Ret_Val"), new XAttribute("Datatype", "Void"))));
            return new XDocument(new XElement("Document", new XElement("Engineering", new XAttribute("version", "V21")),
                new XElement(statics.Count == 0 ? "SW.Blocks.FC" : "SW.Blocks.FB", new XAttribute("ID", "0"),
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
            var op = net.Instruction;
            if (op is "R_TRIG" or "F_TRIG")
            {
                int edge = Part(op == "R_TRIG" ? "PBox" : "NBox");
                Wire(signal, Pin(edge, "in"));
                Wire(Access(State(net)), Pin(edge, "bit"));
                signal = Pin(edge, "out");
            }
            else if (op is "SR" or "RS")
            {
                int latch = Part(op);
                Wire(signal, Pin(latch, op == "SR" ? "s" : "r"));
                Wire(Access(State(net)), Pin(latch, "operand"));
                Wire(Access(net.Control!), Pin(latch, op == "SR" ? "r1" : "s1"));
                signal = Pin(latch, "q");
            }
            else if (op != "BOOL")
            {
                bool counter = op is "CTU" or "CTD";
                int box = Part(op);
                parts.Last().Add(new XAttribute("Version", "1.0"),
                    new XElement(F + "Instance", new XAttribute("Scope", "LocalVariable"), U(id++),
                        new XElement(F + "Component", N(State(net)))),
                    new XElement(F + "TemplateValue", N(counter ? "value_type" : "time_type"),
                        new XAttribute("Type", "Type"), counter ? "Int" : "Time"));
                Wire(signal, Pin(box, op == "CTU" ? "CU" : op == "CTD" ? "CD" : "IN"));
                if (counter) Wire(Access(net.Control!), Pin(box, op == "CTU" ? "R" : "LD"));
                int literal = id++;
                accesses.Add(new XElement(F + "Access", U(literal), new XAttribute("Scope", counter ? "LiteralConstant" : "TypedConstant"),
                    new XElement(F + "Constant", counter ? new XElement(F + "ConstantType", "Int") : null,
                        new XElement(F + "ConstantValue", counter ? net.Preset.ToString() : $"T#{net.Preset}MS"))));
                Wire(new XElement(F + "IdentCon", U(literal)), Pin(box, counter ? "PV" : "PT"));
                if (net.ValueOutput == null) Wire(Pin(box, counter ? "CV" : "ET"), new XElement(F + "OpenCon", U(id++)));
                else Wire(Pin(box, counter ? "CV" : "ET"), Access(net.ValueOutput));
                signal = Pin(box, "Q");
            }
            int coil = Part("Coil");
            Wire(signal, Pin(coil, "in"));
            Wire(Access(net.Output), Pin(coil, "operand"));
            return new XElement(F + "FlgNet", new XElement(F + "Parts", accesses, parts), wires);
        }
    }
}
