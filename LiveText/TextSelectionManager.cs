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
        private int _anchorIndex = -1;
        private int _anchorChar;
        private int _focusIndex = -1;
        private int _focusChar;

        public event EventHandler<SelectionChangedEventArgs> SelectionChanged;
        public event EventHandler<string> TextCopied;

        public List<TextRegion> TextRegions
        {
            get => _textRegions;
            set
            {
                _textRegions = value ?? new List<TextRegion>();
                _ordered = _textRegions.OrderBy(r => r.LineIndex).ThenBy(r => r.WordIndex).ToList();
                ClearSelection(false);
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
            _anchorChar = Math.Max(0, Math.Min(Len(region), charOffset));
            _focusIndex = _anchorIndex;
            _focusChar = _anchorChar;
            Rebuild();
        }

        public void ExtendTo(TextRegion region, int charOffset)
        {
            if (_anchorIndex < 0 || region == null) return;
            var i = IndexOf(region);
            if (i < 0) return;
            _focusIndex = i;
            _focusChar = Math.Max(0, Math.Min(Len(region), charOffset));
            Rebuild();
        }

        public void SelectWord(TextRegion region)
        {
            var i = IndexOf(region);
            if (i < 0) return;
            _anchorIndex = i; _anchorChar = 0;
            _focusIndex = i; _focusChar = Len(region);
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
            _anchorIndex = first; _anchorChar = 0;
            _focusIndex = last; _focusChar = Len(_ordered[last]);
            Rebuild();
        }

        public void SelectAll()
        {
            if (_ordered.Count == 0) return;
            _anchorIndex = 0;
            _anchorChar = 0;
            _focusIndex = _ordered.Count - 1;
            _focusChar = Len(_ordered[_ordered.Count - 1]);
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

        public string GetSelectedText()
        {
            var sb = new StringBuilder();
            var prevLine = -1;
            var prevChar = '\0';
            foreach (var seg in Segments())
            {
                var piece = seg.Item1.Text.Substring(seg.Item2, seg.Item3 - seg.Item2);
                if (piece.Length == 0) continue;
                if (prevLine >= 0 && seg.Item1.LineIndex != prevLine)
                    sb.Append(Environment.NewLine);
                else if (prevLine >= 0 && NeedsSpace(prevChar, piece[0]))
                    sb.Append(' ');
                sb.Append(piece);
                prevLine = seg.Item1.LineIndex;
                prevChar = piece[piece.Length - 1];
            }
            return sb.ToString();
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
