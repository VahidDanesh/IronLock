using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using static IronLock.App.Ui;

namespace IronLock.App;

internal static class PresetReorder
{
    public static bool Dragging { get; private set; }

    public static void Attach(StackPanel list, IReadOnlyList<Border> items, IReadOnlyList<CheckBox> toggles, Action<string[]> save)
    {
        var rows = items.ToList();
        foreach (var row in rows)
        {
            row.RenderTransform = new TranslateTransform();
            row.BorderThickness = new(1);
            row.BorderBrush = Brushes.Transparent;
            row.Cursor = Cursors.SizeAll;
            row.CornerRadius = new(8);
        }
        list.Background = Brushes.Transparent;
        list.ClipToBounds = false;

        int from = -1, dest = -1;
        Point start = default;
        double startViewY = 0, startOffset = 0;
        double[] tops = [], heights = [], targets = [];
        bool tracking = false, moving = false, settling = false;
        ScrollViewer? scroller = null;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var autoScroll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };

        ScrollViewer? FindScroller()
        {
            DependencyObject? node = list;
            while (node != null)
            {
                if (node is ScrollViewer sv) return sv;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        TranslateTransform Shift(Border row) => (TranslateTransform)row.RenderTransform;

        void SlideTo(Border row, double y, int ms)
        {
            var shift = Shift(row);
            if (ms <= 0)
            {
                shift.BeginAnimation(TranslateTransform.YProperty, null);
                shift.Y = y;
                return;
            }
            double current = shift.Y;
            if (Math.Abs(current - y) < 0.5)
            {
                shift.BeginAnimation(TranslateTransform.YProperty, null);
                shift.Y = y;
                return;
            }
            var anim = new DoubleAnimation(current, y, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease
            };
            shift.BeginAnimation(TranslateTransform.YProperty, anim, HandoffBehavior.SnapshotAndReplace);
        }

        void PaintIdle()
        {
            foreach (var row in rows)
            {
                row.Opacity = 1;
                row.Background = Brushes.Transparent;
                row.BorderBrush = Brushes.Transparent;
                Panel.SetZIndex(row, 0);
                SlideTo(row, 0, 0);
            }
        }

        int DestAt(double centerY)
        {
            int next = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == from) continue;
                if (centerY > tops[i] + heights[i] / 2) next++;
            }
            return next;
        }

        int NewIndex(int i, int target)
        {
            if (i == from) return target;
            if (from < target && i > from && i <= target) return i - 1;
            if (target < from && i >= target && i < from) return i + 1;
            return i;
        }

        void OpenGap(int target)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (i == from) continue;
                double nextY = tops[NewIndex(i, target)] - tops[i];
                if (Math.Abs(targets[i] - nextY) < 0.5) continue;
                targets[i] = nextY;
                SlideTo(rows[i], nextY, 150);
            }
        }

        double Follow(double delta)
        {
            double min = tops[0] - tops[from];
            double max = tops[^1] + heights[^1] - heights[from] - tops[from];
            double clamped = Math.Clamp(delta, min, max);
            SlideTo(rows[from], clamped, 0);
            return clamped;
        }

        void UpdateDrag(double delta)
        {
            double clamped = Follow(delta);
            int next = DestAt(tops[from] + heights[from] / 2 + clamped);
            if (next != dest) { dest = next; OpenGap(dest); }
        }

        double CurrentDelta(Point listPos) => scroller != null
            ? (Mouse.GetPosition(scroller).Y - startViewY) + (scroller.VerticalOffset - startOffset)
            : listPos.Y - start.Y;

        autoScroll.Tick += (_, _) =>
        {
            if (!moving || scroller == null || scroller.ScrollableHeight <= 0) return;
            double viewY = Mouse.GetPosition(scroller).Y;
            const double edge = 44;
            double step = 0;
            if (viewY < edge)
                step = -Math.Ceiling(Math.Clamp((edge - viewY) / edge, 0.15, 1.0) * 10);
            else if (viewY > scroller.ViewportHeight - edge)
                step = Math.Ceiling(Math.Clamp((viewY - (scroller.ViewportHeight - edge)) / edge, 0.15, 1.0) * 10);
            if (step == 0) return;
            double nextOffset = Math.Clamp(scroller.VerticalOffset + step, 0, scroller.ScrollableHeight);
            if (Math.Abs(nextOffset - scroller.VerticalOffset) < 0.5) return;
            scroller.ScrollToVerticalOffset(nextOffset);
            UpdateDrag((viewY - startViewY) + (nextOffset - startOffset));
        };

        bool OnToggle(DependencyObject? source)
        {
            while (source != null)
            {
                if (toggles.Any(toggle => toggle == source)) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        int Hit(Point point)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                double top = rows[i].TranslatePoint(new Point(0, 0), list).Y;
                if (point.Y >= top && point.Y < top + rows[i].ActualHeight) return i;
            }
            return -1;
        }

        void BeginMove()
        {
            moving = true;
            Dragging = true;
            tops = rows.Select(row => row.TranslatePoint(new Point(0, 0), list).Y).ToArray();
            heights = rows.Select(row => row.ActualHeight).ToArray();
            targets = new double[rows.Count];
            dest = from;
            var row = rows[from];
            row.Background = Brush("Selected");
            row.BorderBrush = Brush("Accent");
            Panel.SetZIndex(row, 10);
            if (scroller is { ScrollableHeight: > 0 }) autoScroll.Start();
        }

        void Finish()
        {
            autoScroll.Stop();
            if (settling || (!tracking && !moving)) return;
            bool wasMoving = moving;
            tracking = false;
            settling = true;
            if (list.IsMouseCaptured) list.ReleaseMouseCapture();
            if (!wasMoving)
            {
                settling = false;
                from = -1;
                return;
            }
            int finalDest = dest < 0 ? from : dest;
            // Capture each row's exact visual Y before reordering children.
            var visual = rows.Select(row => (row, y: row.TranslatePoint(new Point(0, 0), list).Y)).ToArray();
            var moved = rows[from];
            rows.RemoveAt(from);
            rows.Insert(finalDest, moved);
            list.Children.Clear();
            foreach (var row in rows)
            {
                SlideTo(row, 0, 0);
                list.Children.Add(row);
            }
            list.UpdateLayout();
            foreach (var (row, y) in visual)
            {
                double baseY = row.TranslatePoint(new Point(0, 0), list).Y;
                double offset = y - baseY;
                if (Math.Abs(offset) < 0.5) continue;
                SlideTo(row, offset, 0);
                SlideTo(row, 0, 150);
            }
            save(rows.Select(row => (string)row.Tag!).ToArray());
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(165) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                PaintIdle();
                moving = false;
                settling = false;
                Dragging = false;
                from = -1;
                dest = -1;
            };
            timer.Start();
        }

        list.Unloaded += (_, _) => autoScroll.Stop();
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (settling || OnToggle(e.OriginalSource as DependencyObject)) return;
            var point = e.GetPosition(list);
            from = Hit(point);
            if (from < 0) return;
            start = point;
            scroller = FindScroller();
            startViewY = scroller != null ? e.GetPosition(scroller).Y : 0;
            startOffset = scroller?.VerticalOffset ?? 0;
            tracking = true;
            moving = false;
            list.CaptureMouse();
            e.Handled = true;
        };
        list.PreviewMouseMove += (_, e) =>
        {
            if (!tracking || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(list);
            if (!moving && Math.Abs(now.X - start.X) < 4 && Math.Abs(now.Y - start.Y) < 4) return;
            if (!moving) BeginMove();
            UpdateDrag(CurrentDelta(now));
        };
        list.PreviewMouseLeftButtonUp += (_, _) => Finish();
        list.LostMouseCapture += (_, _) => Finish();

        foreach (var row in rows)
        {
            row.MouseEnter += (_, _) => { if (!moving && !settling) row.Background = Brush("Hover"); };
            row.MouseLeave += (_, _) => { if (!moving && !settling) row.Background = Brushes.Transparent; };
        }
    }

    public static void AttachDrop(IReadOnlyList<Border> items, IReadOnlyList<CheckBox> toggles, Action<string[]> save)
    {
        var rows = items.ToList();
        foreach (var row in rows)
        {
            row.Cursor = Cursors.SizeAll;
            row.CornerRadius = new(8);
        }

        Border? from = null;
        Point start = default;
        bool dragging = false, finishing = false;

        bool OnToggle(DependencyObject? source)
        {
            while (source != null)
            {
                if (toggles.Any(toggle => toggle == source)) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        int Hit(Point screen)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                var local = rows[i].PointFromScreen(screen);
                if (local.X >= 0 && local.Y >= 0 && local.X < rows[i].ActualWidth && local.Y < rows[i].ActualHeight)
                    return i;
            }
            return -1;
        }

        void Finish(Border row, MouseButtonEventArgs e)
        {
            if (finishing || from != row) return;
            finishing = true;
            if (row.IsMouseCaptured) row.ReleaseMouseCapture();
            row.Opacity = 1;
            row.Background = Brushes.Transparent;
            bool moved = dragging;
            dragging = false;
            Dragging = false;
            from = null;
            finishing = false;
            if (!moved) return;
            int dest = Hit(row.PointToScreen(e.GetPosition(row)));
            int src = rows.IndexOf(row);
            if (dest < 0 || dest == src) return;
            var item = rows[src];
            rows.RemoveAt(src);
            rows.Insert(dest, item);
            save(rows.Select(entry => (string)entry.Tag!).ToArray());
        }

        foreach (var row in rows)
        {
            row.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (OnToggle(e.OriginalSource as DependencyObject)) return;
                from = row;
                start = e.GetPosition(row);
                dragging = false;
                row.CaptureMouse();
            };
            row.PreviewMouseMove += (_, e) =>
            {
                if (from != row || e.LeftButton != MouseButtonState.Pressed) return;
                var now = e.GetPosition(row);
                if (!dragging && Math.Abs(now.X - start.X) < 4 && Math.Abs(now.Y - start.Y) < 4) return;
                dragging = true;
                Dragging = true;
                row.Opacity = 0.7;
                row.Background = Brush("Selected");
            };
            row.PreviewMouseLeftButtonUp += (_, e) => Finish(row, e);
            row.LostMouseCapture += (_, e) =>
            {
                if (finishing || from != row) return;
                row.Opacity = 1;
                row.Background = Brushes.Transparent;
                dragging = false;
                Dragging = false;
                from = null;
            };
            row.MouseEnter += (_, _) => { if (!dragging) row.Background = Brush("Hover"); };
            row.MouseLeave += (_, _) => { if (!dragging) row.Background = Brushes.Transparent; };
        }
    }
}
