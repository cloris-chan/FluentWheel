using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Text.Editor;

namespace Cloris.FluentWheel;

internal sealed class TextViewAnimationState : IDisposable
{
    private bool _disposed;
    private readonly UIElement _inputElement;
    private WeakReference<UIElement>? _manipulationTarget;

    public IWpfTextView View { get; }

    public ViewScroller ViewScroller { get; }

    public EditorViewportAdapter ViewportAdapter { get; }

    public IWpfTextViewHost? Host { get; }

    public ScrollAnimation HorizontalScrollAnimation { get; } = new();

    public ScrollAnimation VerticalScrollAnimation { get; } = new();

    public ZoomAnimation ZoomAnimation { get; } = new();

    public bool HasPendingUpdates => HorizontalScrollAnimation.HasPendingUpdate || VerticalScrollAnimation.HasPendingUpdate || ZoomAnimation.HasPendingUpdate;

    public (double Left, double Top) ScrollPosition => (View.ViewportLeft, View.ViewportTop);

    public bool CanQueueAnimation => !_disposed && !View.IsClosed;

    public bool CanAnimateScroller => CanQueueAnimation && !IsManipulating
        && !_inputElement.AreAnyTouchesOver && !_inputElement.AreAnyTouchesCapturedWithin;

    public bool CanZoom { get; }

    private bool IsManipulating => _manipulationTarget?.TryGetTarget(out var target) == true
        && Manipulation.GetManipulationContainer(target) is not null;

    public TextViewAnimationState(IWpfTextView wpfTextView)
    {
        const string ZoomControlMarginFullName = "Microsoft.VisualStudio.Text.Editor.Implementation.ZoomControlMargin";

        View = wpfTextView;
        ViewportAdapter = new EditorViewportAdapter(View);
        ViewScroller = new ViewScroller(this);
        Host = FindHost(View.VisualElement);
        CanZoom = Host?.HostControl.FindDescendants<ComboBox>().OfType<IWpfTextViewMargin>().Any(item => item.GetType().FullName is ZoomControlMarginFullName) is true;
        _inputElement = Host?.HostControl ?? View.VisualElement;
        _inputElement.AddHandler(UIElement.ManipulationStartedEvent, new EventHandler<ManipulationStartedEventArgs>(ManipulationStarted), true);
    }

    private void ManipulationStarted(object sender, ManipulationStartedEventArgs args)
    {
        _manipulationTarget = new((UIElement)args.Device.Target);
        CancelPendingScroll();
        ZoomAnimation.CancelPendingUpdate();
    }

    public void CancelPendingScroll()
    {
        HorizontalScrollAnimation.CancelPendingUpdate();
        VerticalScrollAnimation.CancelPendingUpdate();
    }

    public void PanTouchpad(double translationX, double translationY)
    {
        var dpi = VisualTreeHelper.GetDpi(View.VisualElement);
        var zoom = View.ZoomLevel;
        var x = -translationX * SettingsCache.HorizontalScrollRate / (dpi.DpiScaleX * zoom);
        var y = translationY * SettingsCache.VerticalScrollRate / (dpi.DpiScaleY * zoom);
        if (x == 0 && y == 0)
        {
            return;
        }

        HorizontalScrollAnimation.Pan(x);
        VerticalScrollAnimation.Pan(y);
        WheelEngine.ActivateAnimation(this);
    }

    public void PinchTouchpad(double scaleRatio)
    {
        if (CanZoom && scaleRatio != 1)
        {
            ZoomAnimation.Pinch(View.ZoomLevel, scaleRatio);
            WheelEngine.ActivateAnimation(this);
        }
    }

    public void ApplyPendingAnimations()
    {
        if (!CanQueueAnimation)
        {
            return;
        }

        ApplyScroll(VerticalScrollAnimation, isHorizontal: false);
        ApplyScroll(HorizontalScrollAnimation, isHorizontal: true);

        if (ZoomAnimation.HasPendingUpdate && ViewportAdapter.CanApply)
        {
            try
            {
                var value = ZoomAnimation.SampleValue();
                switch (ViewportAdapter.TrySetZoomLevel(value))
                {
                    case ViewportApplyResult.Applied:
                        ZoomAnimation.MarkApplied(value);
                        break;
                    case ViewportApplyResult.Failed:
                        ZoomAnimation.CancelPendingUpdate();
                        break;
                }
            }
            catch (Exception ex)
            {
                ZoomAnimation.CancelPendingUpdate();
                ExtensionDiagnostics.TraceException("TextViewAnimationState.ApplyZoom", ex);
            }
        }
    }

    private void ApplyScroll(ScrollAnimation animation, bool isHorizontal)
    {
        if (!animation.HasPendingUpdate)
        {
            return;
        }

        try
        {
            if (!ViewportAdapter.CanApply)
            {
                return;
            }

            var value = animation.SampleValue();
            var distance = value - animation.AppliedValue;
            var result = isHorizontal ? ViewportAdapter.TryScrollHorizontally(distance) : ViewportAdapter.TryScrollVertically(distance);
            switch (result)
            {
                case ViewportApplyResult.Applied:
                    animation.MarkApplied(value);
                    break;
                case ViewportApplyResult.Failed:
                    animation.CancelPendingUpdate();
                    break;
            }
        }
        catch (Exception ex)
        {
            animation.CancelPendingUpdate();
            ExtensionDiagnostics.TraceException("TextViewAnimationState.ApplyScroll", ex);
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
            _inputElement.RemoveHandler(UIElement.ManipulationStartedEvent, new EventHandler<ManipulationStartedEventArgs>(ManipulationStarted));
            HorizontalScrollAnimation.Dispose();
            VerticalScrollAnimation.Dispose();
            ZoomAnimation.Dispose();
        }
    }

    private static IWpfTextViewHost? FindHost(DependencyObject element) => element switch
    {
        IWpfTextViewHost host => host,
        FrameworkElement fe => FindHost(fe.Parent),
        _ => null
    };
}
