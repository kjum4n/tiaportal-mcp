using System.IO;
using System.Reflection;
using System.Xml.Linq;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.Test
{
    [TestClass]
    public class Test9WriteV21
    {
        private static MethodInfo Helper(string name) =>
            typeof(Portal).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!;

        [TestMethod]
        public void NextDbNumber_SkipsZeroAndUsedNumbers()
        {
            Assert.AreEqual(1, Helper("NextDbNumber").Invoke(null, new object[] { new int[0] }));
            Assert.AreEqual(3, Helper("NextDbNumber").Invoke(null, new object[] { new[] { 2, 0, 1, 4, 2 } }));
        }

        [TestMethod]
        [DataRow("SW.Blocks.FB")]
        [DataRow("SW.Types.PlcStruct")]
        public void PrepareCopy_RenamesOnlyTopLevelObject(string kind)
        {
            var file = new FileInfo(Path.GetTempFileName());
            try
            {
                var attributes = new XElement("AttributeList", new XElement("Name", "Original"),
                    new XElement("Interface", new XElement("Name", "Original")));
                if (kind == "SW.Blocks.FB")
                {
                    attributes.Add(new XElement("Number", 7), new XElement("AutoNumber", false));
                }

                new XDocument(new XElement("Document", new XElement("Engineering"),
                    new XElement(kind, attributes))).Save(file.FullName);
                Helper("PrepareCopy").Invoke(null, new object[] { file, "Copy & 2" });

                var copy = XDocument.Load(file.FullName).Root!.Element(kind)!.Element("AttributeList")!;
                Assert.AreEqual("Copy & 2", copy.Element("Name")!.Value);
                Assert.AreEqual("Original", copy.Element("Interface")!.Element("Name")!.Value);
                Assert.IsNull(copy.Element("Number"));
                Assert.AreEqual(kind == "SW.Blocks.FB" ? "true" : null, copy.Element("AutoNumber")?.Value);
            }
            finally
            {
                file.Delete();
            }
        }
    }
}
