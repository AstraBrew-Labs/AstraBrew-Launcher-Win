using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace AstraBrew_Launcher.Views.Controls
{
    /// <summary>
    /// 横向铺开、到边换行的面板。WinUI 3 没有 FlexLayout，标签与关键词的换行靠这个最小实现。
    /// </summary>
    public sealed class WrapPanel : Panel
    {
        public double HorizontalSpacing { get; set; }

        public double VerticalSpacing { get; set; }

        /// <summary>
        /// 上一次测量时拿到的可用宽度。
        ///
        /// Arrange 必须按同一个宽度换行：外层 ScrollViewer 可能把 finalSize.Width 传成「内容想要的宽度」
        /// （比视口宽），拿它来换行就等于没换行——标签会一路排到卡片外面被裁掉。
        /// </summary>
        private double _limit = double.PositiveInfinity;

        protected override Size MeasureOverride(Size availableSize)
        {
            double limit = double.IsInfinity(availableSize.Width) ? double.PositiveInfinity : availableSize.Width;
            _limit = limit;
            double x = 0;
            double y = 0;
            double lineHeight = 0;
            double widest = 0;

            foreach (UIElement child in Children)
            {
                child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Size desired = child.DesiredSize;

                if (x > 0 && x + desired.Width > limit)
                {
                    x = 0;
                    y += lineHeight + VerticalSpacing;
                    lineHeight = 0;
                }

                x += desired.Width + HorizontalSpacing;
                widest = Math.Max(widest, x - HorizontalSpacing);
                lineHeight = Math.Max(lineHeight, desired.Height);
            }

            double width = double.IsInfinity(limit) ? widest : Math.Min(widest, limit);
            return new Size(width, y + lineHeight);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            // 取测量宽度与最终宽度的较小者：谁更窄就按谁换行
            double limit = Math.Min(finalSize.Width, _limit);
            double x = 0;
            double y = 0;
            double lineHeight = 0;

            foreach (UIElement child in Children)
            {
                Size desired = child.DesiredSize;
                if (x > 0 && x + desired.Width > limit)
                {
                    x = 0;
                    y += lineHeight + VerticalSpacing;
                    lineHeight = 0;
                }

                child.Arrange(new Rect(x, y, desired.Width, desired.Height));
                x += desired.Width + HorizontalSpacing;
                lineHeight = Math.Max(lineHeight, desired.Height);
            }

            return finalSize;
        }
    }

    /// <summary>
    /// 等宽多列面板。普通卡片同行等高，世界书编辑器可让展开项独占一行。
    /// </summary>
    public sealed class ColumnGrid : Panel
    {
        private int _columns = 2;

        public int Columns
        {
            get => _columns;
            set
            {
                if (_columns == value)
                {
                    return;
                }

                _columns = value;
                InvalidateMeasure();
            }
        }

        public double ColumnSpacing { get; set; }

        public double RowSpacing { get; set; }

        /// <summary>仅世界书编辑列表启用；预设和内嵌世界书仍用固定列宽。</summary>
        public bool ExpandEntryRows { get; set; }

        // 两个布局阶段必须使用相同的分行规则，否则关键词换行后的编辑区会被裁切。
        private (int End, double Width) RowAt(int start, double width)
        {
            int columns = Math.Max(1, Columns);
            int end = Math.Min(start + columns, Children.Count);
            if (ExpandEntryRows)
            {
                for (int i = start; i < end; i++)
                {
                    if (Children[i] is ContentPresenter { Content: EntryForm { IsExpanded: true } })
                    {
                        // 展开项前的短行平分可用宽度，不留空格，也不挪动条目顺序。
                        end = i == start ? start + 1 : i;
                        break;
                    }
                }
                columns = end - start;
            }
            return (end, CellWidth(width, columns));
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            double height = 0;
            double widest = 0;
            for (int start = 0; start < Children.Count;)
            {
                var (end, cell) = RowAt(start, availableSize.Width);
                double rowHeight = 0;
                for (int i = start; i < end; i++)
                {
                    UIElement child = Children[i];
                    child.Measure(new Size(cell, double.PositiveInfinity));
                    rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                    widest = Math.Max(widest, child.DesiredSize.Width);
                }
                height += rowHeight + (start == 0 ? 0 : RowSpacing);
                start = end;
            }

            double width = double.IsInfinity(availableSize.Width) ? widest : availableSize.Width;
            return new Size(width, height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double y = 0;
            for (int start = 0; start < Children.Count;)
            {
                var (end, cell) = RowAt(start, finalSize.Width);
                double rowHeight = 0;
                for (int i = start; i < end; i++)
                {
                    rowHeight = Math.Max(rowHeight, Children[i].DesiredSize.Height);
                }

                for (int i = start; i < end; i++)
                {
                    double x = (i - start) * (cell + ColumnSpacing);
                    Children[i].Arrange(new Rect(x, y, cell, rowHeight));
                }

                y += rowHeight + RowSpacing;
                start = end;
            }

            return finalSize;
        }

        private double CellWidth(double available, int columns)
        {
            if (double.IsInfinity(available))
            {
                return 320;
            }

            return Math.Max(0, (available - ((columns - 1) * ColumnSpacing)) / columns);
        }
    }
}
