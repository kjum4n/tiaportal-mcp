using System;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.Test
{
    [TestClass]
    public class TestPlcsim
    {
        [TestMethod]
        public void ScalarTypesAndErrorsStaySeparate()
        {
            var values = PlcsimReader.ReadValues(new[] { "Active", "DB.Temp", "Missing", "DB", "Counter" },
                name => name switch
                {
                    "Active" => new { Type = "Bool", Bool = false },
                    "DB.Temp" => new { Type = "Float", Float = 12.5f },
                    "DB" => new { Type = "Struct" },
                    "Counter" => new { Type = "UInt64", UInt64 = ulong.MaxValue },
                    _ => throw new InvalidOperationException("missing")
                });
            Assert.AreEqual("False", values[0].Value);
            Assert.AreEqual("12.5", values[1].Value);
            Assert.AreEqual("missing", values[2].Error);
            Assert.IsNull(values[2].Value);
            Assert.IsNotNull(values[3].Error);
            Assert.AreEqual("18446744073709551615", values[4].Value);
        }

        [TestMethod]
        public void InvalidBatchesFailBeforeLoadingApi()
        {
            Assert.ThrowsExactly<ArgumentException>(() => PlcsimReader.Read("PLC", new string[257]));
            Assert.ThrowsExactly<ArgumentException>(() => PlcsimReader.Read("PLC", Array.Empty<string>()));
            Assert.ThrowsExactly<ArgumentException>(() => PlcsimReader.Read("", new[] { "DB.X" }));
        }

        [TestMethod]
        public void RejectsPhysicalAdapterAndPartialName()
        {
            Assert.IsFalse(Portal.IsSimulationAdapter("Intel Ethernet"));
            Assert.IsFalse(Portal.IsSimulationAdapter("PLCSIM Virtual Ethernet Adapter 2"));
            Assert.IsTrue(Portal.IsSimulationAdapter("Siemens PLCSIM Virtual Ethernet Adapter"));
        }
    }
}
