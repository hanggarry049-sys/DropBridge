using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DropBridge2.Core.Geometry;
using DropBridge2.Core.Interaction;
using DropBridge2.Core.Layout;
using DropBridge2.Core.Model;
using DropBridge2.Core.Services;
using DropBridge2.Interop;
using DropBridge2.Rendering;
using DropBridge2.Services;

namespace DropBridge2.Views;

internal sealed partial class ClusterWindow
{
    private sealed class HeldBubble(BubbleView source, DragGesture gesture, ContactPreview layout)
    {
        public BubbleView Source { get; } = source;
        public DragGesture Gesture { get; } = gesture;
        public ContactPreview Layout { get; private set; } = layout;
        public readonly ShakeBoost Boost = new();

        public void Flush(BridgeService service)
        {
            Layout = Boost.AdvanceDrag(service, Layout, Source.Item, Gesture.Center);
        }
    }

    private HeldBubble? _drag;
    private Ellipse? _ring;
    private Canvas? _freeGhost;
    private readonly TextBlock _removeHint = new()
    {
        Text = "移除快捷入口", FontSize = 12, Padding = new Thickness(8, 4, 8, 4),
        Background = Brushes.IndianRed, Foreground = Brushes.White, IsHitTestVisible = false
    };

    public bool IsDragging => _input.IsPressed || _input.SuppressForegroundCheck;

    private void OnBubbleMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Path { Tag: BubbleView view } || Busy || !_service.Items.Contains(view.Item)) return;
        e.Handled = true;
        EndHover();
        if (e.ClickCount % 2 == 0)
        {
            var before = _service.Items.ToDictionary(i => i, Displayed);
            StopReplay();
            var item = view.Item;
            if (!ShellIcon.OpenFolder(item.Path))
            {
                item.Missing = !System.IO.Directory.Exists(item.Path);
                Rejected?.Invoke("无法打开该文件夹，请检查路径与权限。");
                Render();
                return;
            }
            item.Missing = false;
            _service.GrowOnOpen(item);
            _service.Settle(TimeSpan.Zero);
            Present(MotionPlan.FromDisplay(_service.Items, i => before[i]));
            ItemsChanged?.Invoke();
            return;
        }

        var pointer = LocalPointer(e);
        var gesture = new DragGesture(pointer, Displayed(view.Item).Center, KillRadius, CornerLocal);
        var preview = new ContactPreview(_service.Items, view.Item, _frame, Displayed);
        StopReplay();
        if (!CaptureMouse()) { Render(); return; }
        _input.Fire(InteractionEvent.PointerDownOnBubble);
        _drag = new(view, gesture, preview);
    }

    private Vec2 LocalPointer(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return ToLocal(new Vec2(p.X, p.Y));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag is not { } drag) return;
        if (e.LeftButton != MouseButtonState.Pressed || NativeMethods.EscapeDown()) { CancelDrag(); return; }
        var pointer = LocalPointer(e);
        if (pointer == drag.Gesture.Pointer) return;
        drag.Gesture.Move(pointer);
        if (!drag.Gesture.Moved) return;
        if (_input.Fire(InteractionEvent.PointerMovedBeyondThreshold).Changed)
            StartDragVisuals(drag);
        if (drag.Gesture.ShouldExport(_frame) && _input.Fire(InteractionEvent.DraggedBeyondArc).Changed)
        {
            ExportFolder(drag.Source.Item, ShellFolderDrag.Start);
            return;
        }

        // 保持移除区、越过弧线等手势实时响应，几何计算合并到下一帧。
        DetectShake(drag, Environment.TickCount64);
        QueueDragFrame();
    }

    private void DetectShake(HeldBubble drag, long ms) =>
        drag.Boost.Sample(drag.Gesture.Pointer, ms, _frame, _settings, drag.Gesture.InTarget);

    private void QueueDragFrame()
    {
        if (_dragFramePending) return;
        _dragFramePending = true;
        CompositionTarget.Rendering += PaintDrag;
    }

    private void StartDragVisuals(HeldBubble drag)
    {
        _ring = BuildKillRing();
        Panel.SetZIndex(_ring, 301);
        Panel.SetZIndex(_removeHint, 302);
        _root.Children.Add(_ring);
        _root.Children.Add(_removeHint);
        _fanOutline.Visibility = Visibility.Visible;
        drag.Source.SetHovered(true);
    }

    private bool _dragFramePending;

    private void CancelPendingFrame()
    {
        if (!_dragFramePending) return;
        CompositionTarget.Rendering -= PaintDrag;
        _dragFramePending = false;
    }

    private void PaintDrag(object? sender, EventArgs e) => PaintDragAt(Environment.TickCount64, true);

    private void PaintDragAt(long now, bool animate)
    {
        CancelPendingFrame();
        if (_drag is not { } drag) return;
        drag.Flush(_service);
        if (!_service.Items.Contains(drag.Source.Item)) { CancelDrag(); return; }
        drag.Boost.Animate(now, SystemParameters.ClientAreaAnimation);
        if (animate && drag.Boost.Vibrating) QueueDragFrame();
        var target = drag.Gesture;
        if (_ring is not null)
        {
            _ring.StrokeThickness = target.Remove ? 3 : 1.4;
            _ring.Opacity = target.Armed ? 1 : 0.45;
        }
        _removeHint.Text = target.Remove ? "松手移除入口" : "先移出红圈";
        _removeHint.Visibility = target.InTarget ? Visibility.Visible : Visibility.Collapsed;
        Vec2 label = ToWindow(new Vec2(KillRadius + 58, KillRadius + 18));
        Canvas.SetLeft(_removeHint, label.X - 44);
        Canvas.SetTop(_removeHint, label.Y - 13);
        if (target.InTarget)
        {
            if (_freeGhost is null)
            {
                _freeGhost = BuildGhost(drag.Source);
                Panel.SetZIndex(_freeGhost, 300);
                _root.Children.Add(_freeGhost);
                drag.Source.SetSourceGhost(true);
            }
            var c = ToWindow(target.Center);
            Canvas.SetLeft(_freeGhost, c.X - drag.Source.Item.Radius);
            Canvas.SetTop(_freeGhost, c.Y - drag.Source.Item.Radius);
        }
        else RemoveFreeGhost();

        drag.Layout.Move(target.Center);
        Render();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is not { } drag) return;
        drag.Flush(_service);
        var gesture = drag.Gesture;
        // 若最后一次鼠标移动在松手前被合并，已松键时不再启动系统拖放。
        bool moved = gesture.Moved;
        gesture.Move(LocalPointer(e));
        if (!moved || !_service.Items.Contains(drag.Source.Item) || NativeMethods.EscapeDown()
            || gesture.ShouldExport(_frame))
        {
            CancelDrag();
            return;
        }
        ReleaseVisuals();
        _input.Fire(gesture.Remove ? InteractionEvent.PointerUpInKillZone : InteractionEvent.PointerUpInSector);
        if (gesture.Remove)
        {
            _service.Remove(drag.Source.Item);
            ReturnToLayout(drag);
        }
        else CompletePlacement(drag);
        ItemsChanged?.Invoke();
    }

    private void CompletePlacement(HeldBubble drag) =>
        Present(_service.FinishDrag(drag.Layout, drag.Source.Item, drag.Gesture.Center), release: true);

    private void ReturnToLayout(HeldBubble drag) =>
        Present(MotionPlan.FromDisplay(_service.Items, drag.Layout.At), release: true);

    internal void ApplyDrop(BridgeItem item, Vec2 localCenter)
    {
        Present(_service.PlaceAt(item, localCenter));
        ItemsChanged?.Invoke();
    }

    private void RemoveFreeGhost()
    {
        if (_freeGhost is null) return;
        _root.Children.Remove(_freeGhost);
        _freeGhost = null;
        _drag?.Source.SetSourceGhost(false);
    }

    private void ReleaseVisuals()
    {
        CancelPendingFrame();
        _drag?.Flush(_service);
        RemoveFreeGhost();
        _drag?.Source.SetHovered(false);
        _drag = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        if (_ring is not null) _root.Children.Remove(_ring);
        _ring = null;
        _root.Children.Remove(_removeHint);
        _fanOutline.Visibility = Visibility.Collapsed;
    }

    private void CancelDrag()
    {
        if (_drag is not { } drag) return;
        ReleaseVisuals();
        _input.Reset();
        ReturnToLayout(drag);
        if (drag.Boost.Changed) ItemsChanged?.Invoke();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        CancelDrag();
    }

    private void ExportFolder(BridgeItem item,
        Func<Visual, BridgeItem, DragDropEffects, DragDropEffects> startDrag)
    {
        var drag = _drag;
        ReleaseVisuals();
        if (drag is not null)
        {
            ReturnToLayout(drag);
            if (drag.Boost.Changed) ItemsChanged?.Invoke();
        }
        else Render();
        var path = item.Path;
        bool wasDropTarget = AllowDrop;
        bool wasTransparent = (NativeMethods.GetExStyle(_hwnd) & NativeMethods.WS_EX_TRANSPARENT) != 0;
        try
        {
            if (!_service.Items.Contains(item) || !System.IO.Directory.Exists(path)) return;
            // 弧外可能仍在 HWND 矩形内。OLE 期间让出命中，防止自己截获拖放。
            _dropSurface.Visibility = Visibility.Collapsed;
            AllowDrop = false;
            if (!wasTransparent) PassThrough(true);
            const DragDropEffects allowed = DragDropEffects.Move | DragDropEffects.Copy | DragDropEffects.Link;
            var effect = startDrag(_root, item, allowed);
            if (effect != DragDropEffects.None && _service.HandleDisappeared(path) != DisappearAction.None)
                ItemsChanged?.Invoke();
        }
        catch (Exception ex) { Log.Error("拖出文件夹失败", ex); }
        finally
        {
            if (!wasTransparent) PassThrough(false);
            AllowDrop = wasDropTarget;
            _input.Fire(InteractionEvent.OleReturned);
            if (_motion is null) StopReplay();
            Render();
        }
    }

    internal Vec2 ClampGhost(Vec2 windowCenter, double r, bool inKillZone) =>
        inKillZone ? windowCenter : ToWindow(_frame.ClampInto(ToLocal(windowCenter), r));

    private Canvas BuildGhost(BubbleView view)
    {
        double r = view.Item.Radius;
        var layer = new Canvas { Width = r * 2, Height = r * 2, IsHitTestVisible = false };

        var disc = new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Fill = new SolidColorBrush(view.BaseColor),
            Stroke = view.BaseStroke,
            StrokeThickness = view.BaseStroke is null ? 0 : 1,
        };
        layer.Children.Add(disc);

        double iconH = Math.Clamp(r * 0.55, 14, 48);
        var icon = new Image
        {
            Width = iconH,
            Height = iconH,
            Stretch = Stretch.Uniform,
        };
        icon.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding(nameof(Image.Source)) { Source = view.Icon });
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        Canvas.SetLeft(icon, r - iconH / 2);
        Canvas.SetTop(icon, r - iconH / 2 - (r > 30 ? 5 : 0));
        layer.Children.Add(icon);

        if (r > 30)
        {
            var label = new TextBlock
            {
                Text = view.Item.DisplayName,
                TextTrimming = TextTrimming.CharacterEllipsis,
                FontFamily = SystemFonts.IconFontFamily,
                FontStyle = SystemFonts.IconFontStyle,
                FontWeight = SystemFonts.IconFontWeight,
                FontSize = SystemFonts.IconFontSize,
                Foreground = view.Label.Foreground,
                TextAlignment = TextAlignment.Center,
                Width = r * 1.6,
            };
            Canvas.SetLeft(label, r - r * 0.8);
            Canvas.SetTop(label, r + iconH * 0.30);
            layer.Children.Add(label);
        }

        return layer;
    }

}
