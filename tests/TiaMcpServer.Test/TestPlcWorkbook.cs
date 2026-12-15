using ClosedXML.Excel;
using System;
using System.IO;
using TiaMcpServer.Siemens;

namespace TiaMcpServer.Test
{
    [TestClass]
    public class TestPlcWorkbook
    {
        private readonly string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");

        [TestCleanup]
        public void Cleanup() => File.Delete(path);

        [TestMethod]
        public void RoundTripPreservesUnicodeLiteralTextAndEmptyDb()
        {
            var source = new PlcWorkbook();
            source.Tags.Add(new[] { "Насос", "Bool", "%I0.0", "=1+1", "I/O变量表" });
            source.DB.Add(new[] { "数据", "Текст", "String", "'test'", "Строка", "Retain", "", "Optimized" });
            source.DB.Add(new[] { "Empty", "", "", "", "", "", "", "Standard" });
            source.Save(path, false);
            var result = PlcWorkbook.Load(path);
            CollectionAssert.AreEqual(source.Tags[0], result.Tags[0]);
            CollectionAssert.AreEqual(source.DB[0], result.DB[0]);
            CollectionAssert.AreEqual(source.DB[1], result.DB[1]);
            Assert.ThrowsExactly<IOException>(() => source.Save(path, false));
        }

        [TestMethod]
        public void RejectsDuplicateTagsAndFormulas()
        {
            var book = new PlcWorkbook();
            book.Tags.Add(new[] { "A", "Int", "%MW44", "", "Signals" });
            book.Tags.Add(new[] { "a", "Int", "%MW46", "", "Other" });
            book.Save(path, false);
            Assert.ThrowsExactly<InvalidDataException>(() => PlcWorkbook.Load(path));
            using (var edit = new XLWorkbook(path))
            {
                edit.Worksheet("Tags").Cell("A3").Value = "B";
                edit.Worksheet("Tags").Cell("D2").FormulaA1 = "1+2";
                edit.Save();
            }
            Assert.ThrowsExactly<InvalidDataException>(() => PlcWorkbook.Load(path));
        }

        [TestMethod]
        public void ReadsOnlyDbWithReorderedColumns()
        {
            using (var book = new XLWorkbook())
            {
                var sheet = book.AddWorksheet("DB");
                sheet.Cell(1, 1).InsertData(new[] {
                    new[] { "MemberName", "DbName", "Comment", "InitialValue", "DataType", "Retain" },
                    new[] { "X", "Test", "", "16#10", "Word", "false" }
                });
                book.SaveAs(path);
            }
            var result = PlcWorkbook.Load(path);
            Assert.AreEqual(0, result.Tags.Count);
            Assert.AreEqual("Test", result.DB[0][0]);
            Assert.AreEqual("NonRetain", result.DB[0][5]);
        }
    }
}
