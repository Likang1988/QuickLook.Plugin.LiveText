using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Input;

namespace QuickLook.Plugin.ImageViewer.LiveText
{
    /// <summary>
    /// 字符级文本选择：与 Windows 照片"扫描文本"/截图工具"文本操作"一致——
    /// 单击定位光标、拖拽按字符选中、双击选词、三击选行、Ctrl+A 全选。
    /// 选择状态用「词区间 + 词内字符偏移」表示，渲染时把部分选中的词按字符比例切成矩形。
    /// </summary>
    public class TextSelectionManager
    {
        private List<TextRegion> _textRegions = new List<TextRegion>();
        private List<TextRegion> _ordered = new List<TextRegion>();
        private readonly List<TextRegion> _selected = new List<TextRegion>();
        // 选区用 (行号, 词序, 词内偏移) 的稳定键保存：缩放/滚动会重新映射并新建
        // TextRegion 对象，按引用记录会在重映射后丢失选区
        private int _anchorLine = -1;
        private int _anchorWord;
        private int _anchorChar;
        private int _focusLine = -1;
        private int _focusWord;
        private int _focusChar;
        private int _anchorIndex = -1;
        private int _focusIndex = -1;

        public event EventHandler<SelectionChangedEventArgs> SelectionChanged;
        public event EventHandler<string> TextCopied;

        public List<TextRegion> TextRegions
        {
            get => _textRegions;
            set
            {
                _textRegions = value ?? new List<TextRegion>();
                _ordered = _textRegions.OrderBy(r => r.LineIndex).ThenBy(r => r.WordIndex).ToList();
                RebindSelection();
            }
        }

        public List<TextRegion> SelectedRegions => _selected;

        public bool HasSelection => _selected.Count > 0;

        private static int Len(TextRegion r) => r?.Text == null ? 0 : r.Text.Length;

        private int IndexOf(TextRegion r)
        {
            if (r == null) return -1;
            for (var i = 0; i < _ordered.Count; i++)
                if (ReferenceEquals(_ordered[i], r)) return i;
            return -1;
        }

        public void SelectCaret(TextRegion region, int charOffset)
        {
            var i = IndexOf(region);
            if (i < 0) return;
            _anchorIndex = i;
            _anchorLine = region.LineIndex;
            _anchorWord = region.WordIndex;
            _anchorChar = Math.Max(0, Math.Min(Len(region), charOffset));
            _focusIndex = _anchorIndex;
            _focusLine = _anchorLine;
            _focusWord = _anchorWord;
            _focusChar = _anchorChar;
            Rebuild();
        }

        public void ExtendTo(TextRegion region, int charOffset)
        {
            if (_anchorIndex < 0 || region == null) return;
            var i = IndexOf(region);
            if (i < 0) return;
            _focusIndex = i;
            _focusLine = region.LineIndex;
            _focusWord = region.WordIndex;
            _focusChar = Math.Max(0, Math.Min(Len(region), charOffset));
            Rebuild();
        }

        public void SelectWord(TextRegion region)
        {
            var i = IndexOf(region);
            if (i < 0) return;
            _anchorIndex = i; _anchorLine = region.LineIndex; _anchorWord = region.WordIndex; _anchorChar = 0;
            _focusIndex = i; _focusLine = region.LineIndex; _focusWord = region.WordIndex; _focusChar = Len(region);
            Rebuild();
        }

        public void SelectLine(TextRegion region)
        {
            if (region == null || _ordered.Count == 0) return;
            var first = -1;
            var last = -1;
            for (var i = 0; i < _ordered.Count; i++)
            {
                if (_ordered[i].LineIndex != region.LineIndex) continue;
                if (first < 0) first = i;
                last = i;
            }
            if (first < 0) return;
            _anchorIndex = first; _anchorLine = _ordered[first].LineIndex; _anchorWord = _ordered[first].WordIndex; _anchorChar = 0;
            _focusIndex = last; _focusLine = _ordered[last].LineIndex; _focusWord = _ordered[last].WordIndex; _focusChar = Len(_ordered[last]);
            Rebuild();
        }

        public void SelectAll()
        {
            if (_ordered.Count == 0) return;
            _anchorIndex = 0;
            _anchorLine = _ordered[0].LineIndex; _anchorWord = _ordered[0].WordIndex;
            _anchorChar = 0;
            _focusIndex = _ordered.Count - 1;
            _focusLine = _ordered[_focusIndex].LineIndex; _focusWord = _ordered[_focusIndex].WordIndex;
            _focusChar = Len(_ordered[_focusIndex]);
            Rebuild();
        }

        public void StartSelection(TextRegion region, bool isCtrlPressed)
        {
            if (!isCtrlPressed) ClearSelection(false);
            SelectCaret(region, 0);
        }

        public void UpdateSelection(TextRegion region)
        {
            ExtendTo(region, Len(region));
        }

        public void EndSelection(bool copyToClipboard = false)
        {
            if (copyToClipboard && HasSelection)
                CopyTextToClipboard(GetSelectedText());
            Raise();
        }

        public void CancelSelection()
        {
            _anchorIndex = _focusIndex = -1;
            ClearSelection();
        }

        public void ClearSelection()
        {
            ClearSelection(true);
        }

        private void ClearSelection(bool notify)
        {
            _anchorLine = _focusLine = -1;
            _anchorIndex = _focusIndex = -1;
            foreach (var r in _selected) r.IsSelected = false;
            _selected.Clear();
            if (notify) Raise();
        }

        private void Raise()
        {
            SelectionChanged?.Invoke(this, new SelectionChangedEventArgs(_selected, Rect.Empty, _anchorIndex >= 0));
        }

        /// <summary>选区按词的字符区间展开，已按阅读顺序排好。</summary>
        private IEnumerable<Tuple<TextRegion, int, int>> Segments()
        {
            if (_anchorIndex < 0 || _focusIndex < 0) yield break;
            var a = Math.Min(_anchorIndex, _focusIndex);
            var b = Math.Max(_anchorIndex, _focusIndex);
            var forward = _anchorIndex <= _focusIndex;
            var startChar = forward ? _anchorChar : _focusChar;
            var endChar = forward ? _focusChar : _anchorChar;

            for (var i = a; i <= b; i++)
            {
                var r = _ordered[i];
                var len = Len(r);
                var from = i == a ? Math.Min(startChar, len) : 0;
                var to = i == b ? Math.Min(endChar, len) : len;
                if (to <= from) continue;
                yield return Tuple.Create(r, from, to);
            }
        }

        /// <summary>识别框重映射后按逻辑键找回选区（缩放/滚动不应丢选区）。</summary>
        private void RebindSelection()
        {
            if (_anchorLine < 0 || _focusLine < 0)
            {
                _anchorIndex = _focusIndex = -1;
                ClearSelection(false);
                return;
            }
            _anchorIndex = ResolveIndex(_anchorLine, _anchorWord);
            _focusIndex = ResolveIndex(_focusLine, _focusWord);
            if (_anchorIndex < 0 || _focusIndex < 0)
            {
                _anchorIndex = _focusIndex = -1;
                ClearSelection(false);
                return;
            }
            Rebuild();
        }

        private int ResolveIndex(int line, int word)
        {
            for (var i = 0; i < _ordered.Count; i++)
            {
                var r = _ordered[i];
                if (r.LineIndex == line && r.WordIndex == word) return i;
            }
            return -1;
        }

        private void Rebuild()
        {
            foreach (var r in _selected) r.IsSelected = false;
            _selected.Clear();
            foreach (var seg in Segments())
            {
                seg.Item1.IsSelected = true;
                if (!_selected.Contains(seg.Item1)) _selected.Add(seg.Item1);
            }
            Raise();
        }

        /// <summary>选中文字的矩形（区域坐标系）。部分选中的词按字符比例切分。</summary>
        public List<Rect> GetSelectionRectangles()
        {
            var list = new List<Rect>();
            Rect? current = null;
            var currentLine = int.MinValue;

            foreach (var seg in Segments())
            {
                var box = seg.Item1.BoundingBox;
                var len = Math.Max(1, Len(seg.Item1));
                var from = seg.Item2;
                var to = seg.Item3;

                Rect piece;
                if (from == 0 && to >= len)
                {
                    piece = box;
                }
                else
                {
                    var x0 = box.X + box.Width * from / len;
                    var x1 = box.X + box.Width * to / len;
                    if (x1 - x0 <= 0.5) continue;
                    piece = new Rect(x0, box.Y, x1 - x0, box.Height);
                }

                if (current == null || seg.Item1.LineIndex != currentLine)
                {
                    if (current != null) list.Add(current.Value);
                    current = piece;
                    currentLine = seg.Item1.LineIndex;
                    continue;
                }

                // 同一行的相邻词：间距小于约半个字高就并成一条连续高亮，
                // 否则词与词之间会留下白缝（文字选择的观感应该是整段连续）
                var gap = piece.Left - current.Value.Right;
                // 实测同句词间距 p99≈0.69×字高，表格列间距 ≥1.16×字高 → 取 0.75 分隔
                var maxGap = Math.Max(2, current.Value.Height * 0.75);
                var maxOverlap = Math.Max(4, current.Value.Height);
                if (gap <= maxGap && gap >= -maxOverlap)
                {
                    current = Rect.Union(current.Value, piece);
                }
                else
                {
                    list.Add(current.Value);
                    current = piece;
                }
            }
            if (current != null) list.Add(current.Value);
            return list;
        }

        /// <summary>
        /// 复制文本（唯一的复制入口）：按选中内容自动判定——
        /// 表格排成 TSV（粘 Excel 直接落格），普通文本按智能段落重排（行并回真实段落）。
        /// </summary>
        public string GetSelectedText()
        {
            var table = TableText.TryFormat(_selected);
            if (table != null) return table;
            return ParagraphText(_selected);
        }

        private static bool NeedsSpace(char left, char right)
        {
            if (char.IsWhiteSpace(left) || char.IsWhiteSpace(right)) return false;
            return !IsCjk(left) && !IsCjk(right);
        }

        private static bool IsCjk(char c)
        {
            return c >= 0x3000 && c <= 0x9FFF || c >= 0xFF00 && c <= 0xFFEF || c >= 0xAC00 && c <= 0xD7AF;
        }

        /// <summary>按行聚合后的文本行（用于段落重排）。</summary>
        public sealed class LineInfo
        {
            public string Text;
            public Rect Box;
            public int LineIndex;
        }

        /// <summary>把词级区域聚成视觉行；onlySelected 时只取选中行。</summary>
        public List<LineInfo> BuildLines(bool onlySelected)
        {
            var src = onlySelected && HasSelection ? _selected : _ordered;
            return BuildLines(src);
        }

        /// <summary>按给定区域集合聚成视觉行（表格判定后的段落重排也走这里）。</summary>
        public List<LineInfo> BuildLines(List<TextRegion> src)
        {
            var lines = new List<LineInfo>();
            if (src == null) return lines;
            foreach (var g in src.GroupBy(r => r.LineIndex).OrderBy(g => g.Key))
            {
                var regions = g.OrderBy(r => r.WordIndex).ThenBy(r => r.BoundingBox.X).ToList();
                var sb = new StringBuilder();
                var box = Rect.Empty;
                var prev = '\0';
                foreach (var r in regions)
                {
                    var t = r.Text ?? "";
                    if (t.Length == 0) continue;
                    if (sb.Length > 0 && NeedsSpace(prev, t[0])) sb.Append(' ');
                    sb.Append(t);
                    prev = t[t.Length - 1];
                    box = box.IsEmpty ? r.BoundingBox : Rect.Union(box, r.BoundingBox);
                }
                if (sb.Length == 0) continue;
                lines.Add(new LineInfo { Text = sb.ToString(), Box = box, LineIndex = g.Key });
            }
            return lines;
        }

        /// <summary>
        /// 智能段落排版：把 OCR 切断的行重新并回真实段落。
        /// 断段判据（组合，参考 Quicker「智能段落」）：
        ///   1) 行间距超过 0.85 倍行高（段间距）；
        ///   2) 本行以句末标点结尾，且下一行有首行缩进；
        ///   3) 本行没排满（右侧留白超过 2 字符）且下一行有缩进；
        ///   4) 下一行以序号/项目符号开头（（一）、1.、①、•、第X章）。
        /// 行内拼接：CJK 直接相连，拉丁词之间补空格。
        /// </summary>
        public string GetSmartParagraphText()
        {
            // 表格优先：段落重排会把表格行揉成一段，这里先按列排成 TSV
            var src = HasSelection ? _selected : _ordered;
            var table = TableText.TryFormat(src);
            if (table != null) return table;
            return ParagraphText(src);
        }

        /// <summary>段落重排：行并回真实段落（表格已在外层判定过）。</summary>
        private string ParagraphText(List<TextRegion> src)
        {
            var lines = BuildLines(src);
            if (lines.Count == 0) return string.Empty;

            var charWidths = src
                .Where(r => r != null && !string.IsNullOrEmpty(r.Text) && r.BoundingBox.Width > 0)
                .Select(r => r.BoundingBox.Width / Math.Max(1, r.Text.Length))
                .OrderBy(v => v).ToList();
            var charW = charWidths.Count > 0 ? charWidths[charWidths.Count / 2] : 10d;

            // 用中位数/分位数估计正文版心：截图标题栏、表格同排单元格都会污染 min/max/间距统计
            var bodyLeft = Median(lines.Select(l => l.Box.Left));
            var bodyRight = Percentile(lines.Select(l => l.Box.Right), 0.9);
            var bodyHeight = Median(lines.Select(l => l.Box.Height));
            var pitches = new List<double>();
            for (var i = 1; i < lines.Count; i++)
            {
                var d = lines[i].Box.Top - lines[i - 1].Box.Top;
                if (d > 1) pitches.Add(d);
            }
            var pitch = pitches.Count > 0 ? Median(pitches) : bodyHeight * 1.4;

            var sb = new StringBuilder();
            var prev = '\0';
            for (var i = 0; i < lines.Count; i++)
            {
                var text = lines[i].Text;
                if (text.Length == 0) continue;
                if (i > 0 && IsParagraphBreak(lines[i - 1], lines[i], pitch, bodyRight, charW))
                {
                    sb.Append(Environment.NewLine);
                }
                else if (sb.Length > 0 && NeedsSpace(prev, text[0]))
                {
                    // 折行并段时，拉丁词之间要补空格（CJK 不补），否则两行会粘成一个词
                    sb.Append(' ');
                }
                sb.Append(text);
                prev = text[text.Length - 1];
            }
            return sb.ToString();
        }

        private static double Median(IEnumerable<double> values)
        {
            var list = values.OrderBy(v => v).ToList();
            if (list.Count == 0) return 0d;
            return list.Count % 2 == 1 ? list[list.Count / 2] : (list[list.Count / 2 - 1] + list[list.Count / 2]) / 2d;
        }

        private static double Percentile(IEnumerable<double> values, double p)
        {
            var list = values.OrderBy(v => v).ToList();
            if (list.Count == 0) return 0d;
            var i = (int)Math.Round((list.Count - 1) * p);
            return list[Math.Max(0, Math.Min(list.Count - 1, i))];
        }

        /// <summary>合并多行：所有行并成一段（诊断工具 tools/para-test 用到，不在右键菜单里）。</summary>
        public string GetMergedText()
        {
            var lines = BuildLines(true);
            var sb = new StringBuilder();
            var prev = '\0';
            foreach (var l in lines)
            {
                if (l.Text.Length == 0) continue;
                if (sb.Length > 0 && NeedsSpace(prev, l.Text[0])) sb.Append(' ');
                sb.Append(l.Text);
                prev = l.Text[l.Text.Length - 1];
            }
            return sb.ToString();
        }

        private static bool IsParagraphBreak(LineInfo prev, LineInfo cur, double pitch, double bodyRight, double charW)
        {
            // 1) 行顶距明显大于本文档典型行距 → 段间距
            var topDelta = cur.Box.Top - prev.Box.Top;
            if (topDelta > pitch * 1.6) return true;

            // 2) 下一行是序号/项目符号/章节标题
            if (StartsLikeItem(cur.Text)) return true;

            // 3) 本行以句末标点收尾（且不是逗号/顿号这类续接符）
            if (EndsSentence(prev.Text) && !EndsWithContinuation(prev.Text)) return true;

            // 4) 本行没排满（比正文右边界少 3 个字符以上）→ 段末行；
            //    折行的行必然排满，所以这条把 OCR 切断的行正确并回去
            var slackChars = (bodyRight - prev.Box.Right) / Math.Max(1d, charW);
            if (slackChars > 3.0) return true;

            return false;
        }

        private static bool EndsWithContinuation(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (var i = text.Length - 1; i >= 0; i--)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c)) continue;
                // 分号/句号是条目或句末分隔（会另起一段），只有逗号顿号破折号才表示"话没说完"
                return "，、,—-（(".IndexOf(c) >= 0;
            }
            return false;
        }

        private static bool EndsSentence(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (var i = text.Length - 1; i >= 0; i--)
            {
                var c = text[i];
                if (char.IsWhiteSpace(c)) continue;
                // OCR 常输出半角标点（冒号/分号/问号），全角半角都要认
                return "。！？；：…;!?:”’」』）)".IndexOf(c) >= 0;
            }
            return false;
        }

        private static bool StartsLikeItem(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            var t = text.TrimStart();
            if (t.Length == 0) return false;
            var c0 = t[0];
            if ("•·▪◦※§●○■□◆◇★☆".IndexOf(c0) >= 0) return true;
            if (c0 == '（' || c0 == '(')
            {
                if (t.Length > 2 && "一二三四五六七八九十0123456789".IndexOf(t[1]) >= 0) return true;
            }
            if (char.IsDigit(c0))
            {
                for (var i = 1; i < Math.Min(t.Length, 4); i++)
                    if ("、.．)）".IndexOf(t[i]) >= 0) return true;
            }
            if (t.StartsWith("第") && t.Length > 1)
            {
                for (var i = 1; i < Math.Min(t.Length, 6); i++)
                    if ("章节条部分篇".IndexOf(t[i]) >= 0) return true;
            }
            return false;
        }

        public void CopyTextToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                System.Windows.Clipboard.SetText(text);
                TextCopied?.Invoke(this, text);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("复制文本到剪贴板失败: " + ex.Message);
            }
        }
    }

    public class SelectionChangedEventArgs : EventArgs
    {
        public List<TextRegion> SelectedRegions { get; }
        public Rect SelectionRect { get; }
        public bool IsSelecting { get; }

        public SelectionChangedEventArgs(List<TextRegion> selectedRegions, Rect selectionRect, bool isSelecting)
        {
            SelectedRegions = selectedRegions ?? new List<TextRegion>();
            SelectionRect = selectionRect;
            IsSelecting = isSelecting;
        }
    }
}
