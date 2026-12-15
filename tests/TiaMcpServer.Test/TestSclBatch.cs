using System;
using System.IO;
using System.Linq;
using System.Text;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.Test
{
    [TestClass]
    public class TestSclBatch
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        [TestInitialize]
        public void Setup() => Directory.CreateDirectory(root);

        [TestCleanup]
        public void Cleanup() => Directory.Delete(root, true);

        [TestMethod]
        public void ReadsDeclarationsInsteadOfFileNames()
        {
            var path = Path.Combine(root, "batch.scl");
            File.WriteAllText(path, "// FUNCTION Wrong\nFUNCTION \"温度\" : Int\nBEGIN\n" +
                "s := 'END_FUNCTION'; (* FUNCTION No *)\nEND_FUNCTION\nDATA_BLOCK \"Данные\"\nEND_DATA_BLOCK",
                new UTF8Encoding(false));
            CollectionAssert.AreEqual(new[] { "温度", "Данные" }, SclBatch.Read(path, false).Result.Files.Single().Value);
        }

        [TestMethod]
        public void RecursesOnlyOnRequestAndRejectsDuplicateNames()
        {
            string nested = Directory.CreateDirectory(Path.Combine(root, "sub")).FullName;
            File.WriteAllText(Path.Combine(root, "a.scl"), "FUNCTION_BLOCK Motor END_FUNCTION_BLOCK");
            File.WriteAllText(Path.Combine(nested, "b.SCL"), "FUNCTION motor : Void END_FUNCTION");
            File.WriteAllText(Path.Combine(root, "ignore.txt"), "bad");
            Assert.AreEqual(1, SclBatch.Read(root, false).Result.Files.Count);
            Assert.ThrowsExactly<InvalidDataException>(() => SclBatch.Read(root, true));
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("FUNCTION_BLOCK FB1 END_FUNCTION_BLOCK")]
        [DataRow("FUNCTION_BLOCK \"Test\"")]
        [DataRow("TYPE T END_TYPE")]
        [DataRow("DATA_BLOCK \"Main\" END_DATA_BLOCK extra")]
        public void RefusesAmbiguousSources(string source)
        {
            File.WriteAllText(Path.Combine(root, "test.scl"), source);
            Assert.ThrowsExactly<InvalidDataException>(() => SclBatch.Read(root, false));
        }
    }
}
