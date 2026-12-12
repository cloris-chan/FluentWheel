using System.Runtime.InteropServices;
using System.Windows.Media;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.DirectManipulation;
using static Windows.Win32.Graphics.DirectManipulation.DIRECTMANIPULATION_CONFIGURATION;
using static Windows.Win32.Graphics.DirectManipulation.DIRECTMANIPULATION_INTERACTION_TYPE;
using static Windows.Win32.Graphics.DirectManipulation.DIRECTMANIPULATION_STATUS;
using static Windows.Win32.Graphics.DirectManipulation.DIRECTMANIPULATION_VIEWPORT_OPTIONS;

namespace Cloris.FluentWheel;

internal sealed class TouchpadInput : IDisposable
{
    private readonly HWND _window;
    private IDirectManipulationManager? _manager;
    private readonly IDirectManipulationUpdateManager _updates;
    private GestureViewport? _viewport;

    public TouchpadInput(nint window)
    {
        _window = new HWND(window);
        _manager = (IDirectManipulationManager)new DirectManipulationManager();
        _manager.GetUpdateManager(out _updates);
        _manager.Activate(_window);
    }

    public bool TrySetContact(uint pointerId, TextViewAnimationState? target)
    {
        if (target is null)
        {
            ReleaseViewport();
            return false;
        }
        if (_manager is not { } manager || !PInvoke.GetClientRect(_window, out var rect) || rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        if (_viewport is null || _viewport.Target != target || _viewport.Bounds.Size != rect.Size || _viewport.IsDisposed)
        {
            ReleaseViewport();
            _viewport = new GestureViewport(_window, manager, _updates, target, rect);
        }

        _viewport.SetContact(pointerId);
        return true;
    }

    public void RemoveView(TextViewAnimationState target)
    {
        if (_viewport?.Target == target)
        {
            ReleaseViewport();
        }
    }

    private void ReleaseViewport()
    {
        var viewport = _viewport;
        _viewport = null;
        viewport?.Dispose();
    }

    public void Dispose()
    {
        var manager = _manager;
        _manager = null;
        ReleaseViewport();
        try
        {
            manager?.Deactivate(_window);
        }
        catch (COMException ex)
        {
            ExtensionDiagnostics.TraceException("TouchpadInput.Deactivate", ex);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class GestureViewport : IDirectManipulationViewportEventHandler, IDirectManipulationInteractionEventHandler, IDisposable
    {
        private readonly IDirectManipulationViewport _viewport;
        private readonly IDirectManipulationUpdateManager _updates;
        private readonly float[] _transform = new float[6];
        private readonly uint? _cookie;
        private float _lastScale = 1;
        private float _lastX;
        private float _lastY;
        private bool _isPinching;
        private bool _isRendering;

        public TextViewAnimationState Target { get; }
        public RECT Bounds { get; }
        public bool IsDisposed { get; private set; }

        public GestureViewport(HWND window, IDirectManipulationManager manager, IDirectManipulationUpdateManager updates, TextViewAnimationState target, RECT bounds)
        {
            Target = target;
            Bounds = bounds;
            _updates = updates;
            manager.CreateViewport(null, window, out _viewport);
            try
            {
                var configuration = DIRECTMANIPULATION_CONFIGURATION_INTERACTION
                    | DIRECTMANIPULATION_CONFIGURATION_TRANSLATION_X | DIRECTMANIPULATION_CONFIGURATION_TRANSLATION_Y
                    | DIRECTMANIPULATION_CONFIGURATION_TRANSLATION_INERTIA;
                if (target.CanZoom)
                {
                    configuration |= DIRECTMANIPULATION_CONFIGURATION_SCALING;
                }
                _viewport.ActivateConfiguration(configuration);
                _viewport.SetViewportOptions(DIRECTMANIPULATION_VIEWPORT_OPTIONS_MANUALUPDATE
                    | DIRECTMANIPULATION_VIEWPORT_OPTIONS_EXPLICITHITTEST | DIRECTMANIPULATION_VIEWPORT_OPTIONS_DISABLEPIXELSNAPPING);
                _viewport.SetViewportRect(bounds);
                _viewport.AddEventHandler(window, this, out var cookie);
                _cookie = cookie;
                _viewport.Enable();
                _updates.Update(null);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void SetContact(uint pointerId) => _viewport.SetContact(pointerId);

        void IDirectManipulationInteractionEventHandler.OnInteraction(IDirectManipulationViewport2 viewport, DIRECTMANIPULATION_INTERACTION_TYPE interaction)
        {
            if (!IsDisposed && interaction is DIRECTMANIPULATION_INTERACTION_BEGIN or DIRECTMANIPULATION_INTERACTION_END)
            {
                SetRendering(interaction == DIRECTMANIPULATION_INTERACTION_BEGIN);
            }
        }

        void IDirectManipulationViewportEventHandler.OnContentUpdated(IDirectManipulationViewport viewport, IDirectManipulationContent content)
        {
            if (IsDisposed || !Target.CanQueueAnimation)
            {
                return;
            }

            content.GetContentTransform(_transform);
            var scale = _transform[0];
            var x = _transform[4];
            var y = _transform[5];
            if (!(scale > 0) || (scale == _lastScale && x == _lastX && y == _lastY))
            {
                return;
            }

            _isPinching |= Math.Abs(scale - 1) > 0.00001f;
            if (_isPinching)
            {
                Target.PinchTouchpad((double)scale / _lastScale);
            }
            else
            {
                Target.PanTouchpad(x - _lastX, y - _lastY);
            }
            _lastScale = scale;
            _lastX = x;
            _lastY = y;
        }

        void IDirectManipulationViewportEventHandler.OnViewportStatusChanged(IDirectManipulationViewport viewport, DIRECTMANIPULATION_STATUS current, DIRECTMANIPULATION_STATUS previous)
        {
            if (IsDisposed || current != DIRECTMANIPULATION_READY)
            {
                return;
            }

            _isPinching = false;
            if (_lastScale == 1 && _lastX == 0 && _lastY == 0)
            {
                return;
            }

            _lastScale = 1;
            _lastX = _lastY = 0;
            viewport.ZoomToRect(0, 0, Bounds.Width, Bounds.Height, false);
        }

        void IDirectManipulationViewportEventHandler.OnViewportUpdated(IDirectManipulationViewport viewport) { }

        private void SetRendering(bool rendering)
        {
            if (_isRendering == rendering)
            {
                return;
            }

            _isRendering = rendering;
            if (rendering)
            {
                CompositionTarget.Rendering += Update;
            }
            else
            {
                CompositionTarget.Rendering -= Update;
            }
        }

        private void Update(object? sender, EventArgs args)
        {
            if (!IsDisposed)
            {
                try
                {
                    _updates.Update(null);
                }
                catch (COMException ex)
                {
                    ExtensionDiagnostics.TraceException("TouchpadInput.Update", ex);
                    Dispose();
                }
            }
        }

        public void Dispose()
        {
            if (IsDisposed)
            {
                return;
            }

            IsDisposed = true;
            SetRendering(false);
            try
            {
                try
                {
                    if (_cookie is uint cookie)
                    {
                        _viewport.RemoveEventHandler(cookie);
                    }
                }
                finally
                {
                    _viewport.Abandon();
                }
            }
            catch (COMException ex)
            {
                ExtensionDiagnostics.TraceException("TouchpadInput.Abandon", ex);
            }
        }
    }
}
