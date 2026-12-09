using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using QuickLook.Plugin.ImageViewer.LiveText;

namespace TableFmt
{
    internal static class Program
    {
        private static int Main()
        {
            var fails = 0;

            void Check(string name, string expect, string actual)
            {
                var ok = expect == null ? actual == null : expect == actual;
                Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
                if (!ok)
                {
                    fails++;
                    Console.WriteLine("  expect: " + (expect ?? "<null>").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"));
                    Console.WriteLine("  actual: " + (actual ?? "<null>").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t"));
                }
            }

            // 1) 3 列 × 3 行规整表格
            Check("grid3x3", "A1\tB1\tC1\r\nA2\tB2\tC2\r\nA3\tB3\tC3\r\n",
                TableText.TryFormat(Grid(3, 3)));

            // 2) 单列 → 不是表格
            Check("single-column", null, TableText.TryFormat(Grid(1, 4)));

            // 3) 双栏正文：单元格长（30 字）且两端对齐 → 不能当表格
            Check("two-column-prose", null, TableText.TryFormat(Prose(2, 21, 30)));

            // 4) 双栏正文变体：20 字、列宽整齐 → 仍排除
            Check("two-column-prose-equal-width", null, TableText.TryFormat(Prose(2, 21, 20)));

            // 5) 缺格：第二行只有第 1、3 列 → 中间补空
            var sparse = Grid(3, 3);
            sparse.RemoveAll(r => r.LineIndex == 1 && r.WordIndex == 1);
            Check("missing-cell", "A1\tB1\tC1\r\nA2\t\tC2\r\nA3\tB3\tC3\r\n",
                TableText.TryFormat(sparse));

            // 6) 列宽参差的 2 列短表格 → 表格
            var ragged = new List<TextRegion>
            {
                Word("姓名", 0, 0, 40, 24), Word("金额", 1, 0, 120, 24),
                Word("张三", 0, 1, 60, 24), Word("1,200", 1, 1, 40, 24),
                Word("欧阳锋", 0, 2, 30, 24), Word("99", 1, 2, 200, 24),
            };
            Check("ragged-2col-table", "姓名\t金额\r\n张三\t1,200\r\n欧阳锋\t99\r\n",
                TableText.TryFormat(ragged));

            // 7) 单行 2 格 → 不足以成表
            Check("one-row", null, TableText.TryFormat(new List<TextRegion>
            {
                Word("合计", 0, 0, 40, 24), Word("88", 1, 0, 120, 24),
            }));

            // 8) 表格上方有标题行：标题按单格行保留，不丢内容
            var withTitle = Grid(3, 2);
            withTitle.Add(new TextRegion("Report", new Rect(0, -60, 120, 24), 0.9) { LineIndex = -1, WordIndex = 0 });
            Check("title-row-kept", "Report\r\nA1\tB1\tC1\r\nA2\tB2\tC2\r\n",
                TableText.TryFormat(withTitle));

            // 9) OCR 多路合并后的乱行号：同一视觉行被拆成不同 LineIndex，仍要按几何聚成一行
            var scrambled = new List<TextRegion>();
            var texts = new[] { new[] { "姓名", "部门", "金额" }, new[] { "张三", "财务部", "1200.00" } };
            var lineNo = 0;
            for (var r = 0; r < 2; r++)
                for (var c = 0; c < 3; c++)
                    scrambled.Add(new TextRegion(texts[r][c], new Rect(c * 300, r * 60, 60, 30), 0.9)
                    {
                        LineIndex = lineNo++,
                        WordIndex = 0
                    });
            Check("scrambled-line-ids", "姓名\t部门\t金额\r\n张三\t财务部\t1200.00\r\n",
                TableText.TryFormat(scrambled));

            Console.WriteLine(fails == 0 ? "ALL PASS" : ("FAILURES: " + fails));
            return fails == 0 ? 0 : 1;
        }

        private static List<TextRegion> Grid(int cols, int rows)
        {
            var list = new List<TextRegion>();
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    list.Add(Word("" + (char)('A' + c) + (r + 1), c, r, 60, 24));
            return list;
        }

        private static List<TextRegion> Prose(int cols, int rows, int chars)
        {
            var list = new List<TextRegion>();
            var text = new string('x', chars);
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    list.Add(Word(text, c, r, 600, 24));
            return list;
        }

        private static TextRegion Word(string text, int col, int row, double width, double height)
        {
            return new TextRegion(text, new Rect(col * 800, row * 40, width, height), 0.9)
            {
                LineIndex = row,
                WordIndex = col
            };
        }
    }
}
