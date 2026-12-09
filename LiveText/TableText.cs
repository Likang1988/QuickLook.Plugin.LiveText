using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 表格文本排版：把「多行 × 多列」的识别区域排成 TSV——列间 \t、行间 \r\n，
    /// 复制出来粘到 Excel/WPS 直接落格。不是表格返回 null，调用方保持原行为。
    ///
    /// 判据全部来自包围盒几何，不依赖内容语义：
    ///   1) 行由 LineIndex 给出（识别器给的就是视觉行）；
    ///   2) 行内按词间距切单元格：间距 > 0.9×行高即换列
    ///      （实测同句词间距 p99≈0.69×字高，表格列间距 ≥1.16×字高，0.9 正好落在中间）；
    ///   3) 只有「≥2 个格子」的行参与列聚类，单格行（标题、说明）按最近的列输出，不丢内容；
    ///   4) 同一行里一格不能占两列；
    ///   5) 排除双栏正文：只有 2 列、单元格文字普遍很长（≥16 字）、且每列宽度几乎一致
    ///      （两端对齐的版式特征），表格的列宽是参差的。
    /// </summary>
    public static class TableText
    {
        private const double CellGapFactor = 0.9;
        private const double ColumnTolFactor = 1.0;
        private const int MinRows = 2;
        private const int MinCols = 2;
        private const int BodyTextChars = 16;
        private const int ProseChars = 24;
        private const double BodyWidthSpread = 0.25;

        /// <summary>识别成表格时返回 TSV 文本，否则返回 null。</summary>
        public static string TryFormat(IEnumerable<TextRegion> regions)
        {
            var rows = BuildRows(regions);
            var wide = rows.Where(r => r.Cells.Count >= 2).ToList();
            if (wide.Count < MinRows) return null;

            var cells = wide.SelectMany(r => r.Cells).ToList();
            var height = Median(cells.Select(c => c.Box.Height));
            if (height <= 0) return null;
            var colTol = Math.Max(8d, height * ColumnTolFactor);

            // 左边缘聚类：按 Left 排序，逐个并入上一个列簇（单链，容差 colTol）
            var sorted = cells.OrderBy(c => c.Box.Left).ToList();
            var columns = new List<List<Cell>>();
            foreach (var c in sorted)
            {
                var last = columns.Count > 0 ? columns[columns.Count - 1] : null;
                if (last != null && c.Box.Left - last[last.Count - 1].Box.Left <= colTol)
                    last.Add(c);
                else
                    columns.Add(new List<Cell> { c });
            }
            if (columns.Count < MinCols) return null;

            // 每一格落到最近且够近的列；落不上就说明列结构不成立
            var grid = new Dictionary<Cell, int>();
            foreach (var row in rows)
            {
                var seen = new HashSet<int>();
                foreach (var c in row.Cells)
                {
                    var best = -1;
                    var bestD = double.MaxValue;
                    for (var i = 0; i < columns.Count; i++)
                    {
                        var d = Math.Abs(c.Box.Left - columns[i][0].Box.Left);
                        if (d < bestD) { bestD = d; best = i; }
                    }
                    if (best < 0) return null;
                    if (row.Cells.Count > 1)
                    {
                        if (bestD > colTol) return null;
                        if (!seen.Add(best)) return null; // 同一行两格挤进同一列：不是表格
                    }
                    grid[c] = best;
                }
            }

            if (LooksLikeTwoColumnBody(wide, cells, columns)) return null;

            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                var byCol = new string[columns.Count];
                foreach (var c in row.Cells)
                    byCol[grid[c]] = c.Text;
                var lastCol = -1;
                for (var i = 0; i < byCol.Length; i++)
                    if (!string.IsNullOrEmpty(byCol[i])) lastCol = i;
                for (var i = 0; i <= lastCol; i++)
                {
                    if (i > 0) sb.Append('\t');
                    sb.Append(byCol[i] ?? string.Empty);
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        /// <summary>双栏正文 vs 表格：正文单元格长、两端对齐（列宽几乎一致）。</summary>
        private static bool LooksLikeTwoColumnBody(List<Row> wide, List<Cell> cells, List<List<Cell>> columns)
        {
            var medLen = Median(cells.Select(c => (double)c.Text.Length));
            if (medLen >= ProseChars) return true;

            if (columns.Count != 2 || wide.Count < 3) return false;
            if (medLen < BodyTextChars) return false;

            foreach (var col in columns)
            {
                var widths = col.Select(c => c.Box.Width).OrderBy(v => v).ToList();
                var med = Median(widths);
                if (med <= 0) return false;
                var spread = (widths[widths.Count - 1] - widths[0]) / med;
                if (spread > BodyWidthSpread) return false;
            }
            return true;
        }

        private sealed class Cell
        {
            public string Text;
            public Rect Box;
        }

        private sealed class Row
        {
            public int LineIndex;
            public List<Cell> Cells;
        }

        private static List<Row> BuildRows(IEnumerable<TextRegion> regions)
        {
            var rows = new List<Row>();
            if (regions == null) return rows;

            // 按几何聚类成行，不信 LineIndex：OCR 多路合并后同一视觉行常被拆成多个行号，
            // PDF 文本层则相反（行号可信）。几何聚类对两边都成立。
            var items = regions
                .Where(r => r != null && !string.IsNullOrEmpty(r.Text) && r.BoundingBox.Width > 0)
                .OrderBy(r => (r.BoundingBox.Top + r.BoundingBox.Bottom) / 2)
                .ThenBy(r => r.BoundingBox.Left)
                .ToList();
            if (items.Count == 0) return rows;

            var height = Median(items.Select(r => r.BoundingBox.Height));
            var rowTol = Math.Max(6d, height * 0.6);

            var current = new List<TextRegion>();
            double anchor = double.NaN;
            foreach (var r in items)
            {
                var cy = (r.BoundingBox.Top + r.BoundingBox.Bottom) / 2;
                if (double.IsNaN(anchor)) anchor = cy;
                if (cy - anchor > rowTol && current.Count > 0)
                {
                    rows.Add(BuildRow(current));
                    current = new List<TextRegion>();
                    anchor = cy;
                }
                current.Add(r);
            }
            if (current.Count > 0) rows.Add(BuildRow(current));

            rows = rows.Where(r => r.Cells.Count > 0).ToList();
            return rows;
        }

        private static Row BuildRow(List<TextRegion> lineItems)
        {
            var items = lineItems.OrderBy(r => r.BoundingBox.Left).ToList();
            var lineHeight = Median(items.Select(r => r.BoundingBox.Height));
            var cellGap = Math.Max(6d, lineHeight * CellGapFactor);

            var row = new List<Cell>();
            Cell cur = null;
            var prev = '\0';
            foreach (var r in items)
            {
                var text = r.Text ?? string.Empty;
                if (text.Length == 0) continue;
                // 多路 OCR 合并会留下「同位置同文本」的重复框，跳过以免同一行两格挤进同一列
                var dup = row.Any(c => c.Text == text &&
                                       Math.Abs(c.Box.Left - r.BoundingBox.Left) < Math.Max(2d, lineHeight * 0.5) &&
                                       Math.Abs(c.Box.Top - r.BoundingBox.Top) < Math.Max(2d, lineHeight * 0.5));
                if (dup) continue;

                var gap = cur == null ? double.MaxValue : r.BoundingBox.Left - cur.Box.Right;
                if (cur == null || gap > cellGap)
                {
                    if (cur != null) row.Add(cur);
                    cur = new Cell { Text = text, Box = r.BoundingBox };
                }
                else
                {
                    if (NeedsSpace(prev, text[0])) cur.Text += ' ';
                    cur.Text += text;
                    cur.Box = Rect.Union(cur.Box, r.BoundingBox);
                }
                prev = text[text.Length - 1];
            }
            if (cur != null) row.Add(cur);
            return new Row { Cells = row };
        }

        private static bool NeedsSpace(char left, char right)
        {
            if (char.IsWhiteSpace(left) || char.IsWhiteSpace(right)) return false;
            return !IsCjk(left) && !IsCjk(right);
        }

        private static bool IsCjk(char c)
            => c >= 0x3000 && c <= 0x9FFF || c >= 0xFF00 && c <= 0xFFEF || c >= 0xAC00 && c <= 0xD7AF;

        private static double Median(IEnumerable<double> values)
        {
            var list = values.OrderBy(v => v).ToList();
            if (list.Count == 0) return 0d;
            return list.Count % 2 == 1 ? list[list.Count / 2] : (list[list.Count / 2 - 1] + list[list.Count / 2]) / 2d;
        }
    }
}
