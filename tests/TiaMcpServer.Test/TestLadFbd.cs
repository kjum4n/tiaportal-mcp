using System;
using System.Linq;
using System.Xml.Linq;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.Test
{
    [TestClass]
    public class TestLadFbd
    {
        private static LogicNetwork Example() => new LogicNetwork
        {
            Output = "Run",
            Branches = [["StartBtn", "!Fault"], ["Manual"]]
        };

        [TestMethod]
        [DataRow("LAD", "Contact,Contact,Contact,O,Coil", "operand")]
        [DataRow("FBD", "A,O,Coil", "in2")]
        public void GeneratesParallelLogic(string language, string expected, string negation)
        {
            var doc = LadFbd.Build("Motor", language, [Example()]);
            var graph = doc.Descendants().Single(x => x.Name.LocalName == "FlgNet");
            XNamespace ns = graph.Name.Namespace;
            Assert.AreEqual(expected, string.Join(",", graph.Descendants(ns + "Part").Select(p => p.Attribute("Name")!.Value)));
            Assert.AreEqual(negation, graph.Descendants(ns + "Negated").Single().Attribute("Name")!.Value);
            Assert.AreEqual(language == "LAD", graph.Descendants(ns + "Powerrail").Any());
            var ids = graph.Element(ns + "Parts")!.Elements().Select(e => e.Attribute("UId")!.Value).ToArray();
            Assert.AreEqual(ids.Length, ids.Distinct().Count());
            foreach (var pin in graph.Descendants(ns + "Wire").Elements().Attributes("UId"))
                CollectionAssert.Contains(ids, pin.Value);
        }

        [TestMethod]
        [DataRow("TON", "TON", "TON_TIME")]
        [DataRow("TOF", "TOF", "TOF_TIME")]
        [DataRow("TP", "TP", "TP_TIME")]
        [DataRow("CTU", "CTU", "CTU_INT")]
        [DataRow("CTD", "CTD", "CTD_INT")]
        [DataRow("R_TRIG", "PBox", "Bool")]
        [DataRow("F_TRIG", "NBox", "Bool")]
        [DataRow("SR", "SR", "Bool")]
        [DataRow("RS", "RS", "Bool")]
        public void BuildsStaticMemory(string op, string part, string type)
        {
            foreach (var language in new[] { "LAD", "FBD" })
            {
                var n = Example();
                n.Instruction = op;
                if (op is "CTU" or "CTD" or "SR" or "RS") n.Control = "Ctrl";
                if (type != "Bool")
                {
                    n.Preset = 123;
                    n.ValueOutput = "Actual";
                }
                var doc = LadFbd.Build("Logic", language, [n]);
                Assert.IsNotNull(doc.Root!.Element("SW.Blocks.FB"));
                var state = doc.Descendants().Single(e => (string?)e.Attribute("Name") == "Static").Elements().Single();
                Assert.AreEqual(type, state.Attribute("Datatype")!.Value);
                Assert.AreEqual("Mem_Run", state.Attribute("Name")!.Value);
                Assert.IsTrue(doc.Descendants().Any(e => e.Name.LocalName == "Part" && (string?)e.Attribute("Name") == part));
                if (type == "Bool") continue;
                var actual = doc.Descendants().Single(e => e.Name.LocalName == "Member" && (string?)e.Attribute("Name") == "Actual");
                Assert.AreEqual(op.StartsWith("CT") ? "Int" : "Time", actual.Attribute("Datatype")!.Value);
                Assert.AreEqual(op.StartsWith("CT") ? "123" : "T#123MS",
                    doc.Descendants().Single(e => e.Name.LocalName == "ConstantValue").Value);
            }
        }

        [TestMethod]
        public void RejectsInvalidState()
        {
            var n = Example();
            void Reject() => Assert.ThrowsExactly<ArgumentException>(() => LadFbd.Build("Logic", "LAD", [n]));
            n.Instruction = "TON";
            Reject();
            n.Preset = -1;
            Reject();
            n.Preset = 20;
            n.Instruction = "CTU";
            Reject();
            n.Control = "ResetBtn";
            n.Preset = 32768;
            Reject();
            n.Preset = 10;
            n.Instance = "run";
            Reject();
            n.Instance = "Counter";
            n.ValueOutput = "Fault";
            Reject();
            n.Instruction = "BAD";
            Reject();
        }

        [TestMethod]
        public void RejectsInvalidNetworks()
        {
            void Reject(params LogicNetwork[] networks) =>
                Assert.ThrowsExactly<ArgumentException>(() => LadFbd.Build("Motor", "LAD", networks));
            Reject();
            Reject(Example(), Example());
            Reject(new LogicNetwork { Output = "Run", Branches = [["run"]] });
            Reject(new LogicNetwork { Output = "Run", Branches = [[]] });
            Reject(new LogicNetwork { Output = "Run", Branches = [["!"]] });
            Assert.ThrowsExactly<ArgumentException>(() => LadFbd.Build("Motor", "SCL", [Example()]));
        }
    }
}
