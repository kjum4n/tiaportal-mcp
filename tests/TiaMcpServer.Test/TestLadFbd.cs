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
