using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Media;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.Pointer;
using Windows.Win32.UI.InteractionContext;
using Windows.Win32.UI.WindowsAndMessaging;
using static Windows.Win32.UI.InteractionContext.INTERACTION_CONFIGURATION_FLAGS;
using static Windows.Win32.UI.InteractionContext.INTERACTION_FLAGS;

namespace Cloris.FluentWheel;

internal sealed unsafe class TouchpadPointerInput : IDisposable
{
    private readonly HWND _window;
    private readonly Func<Point, TextViewAnimationState?> _hitTest;
    private readonly DestroyInteractionContextSafeHandle _context;
    private readonly INTERACTION_CONTEXT_OUTPUT_CALLBACK _callback;
    private readonly HashSet<uint> _contacts = [];
    private POINTER_TOUCH_INFO[] _touches = [];
    private POINTER_TYPE_INFO[] _packets = [];
    private TextViewAnimationState? _target;
    private uint? _lastFrame;
    private bool _ownsContacts;
    private bool _pinching;
    private (double Left, double Top)? _inertiaPosition;
    private bool _reportedInertia;

    private TouchpadPointerInput(HWND window, Func<Point, TextViewAnimationState?> hitTest)
    {
        _window = window;
        _hitTest = hitTest;
        _callback = OnInteraction;
        try
        {
            PInvoke.CreateInteractionContext(out _context).ThrowOnFailure();
            PInvoke.SetPropertyInteractionContext(_context, INTERACTION_CONTEXT_PROPERTY.INTERACTION_CONTEXT_PROPERTY_FILTER_POINTERS, 0).ThrowOnFailure();
            PInvoke.RegisterOutputCallbackInteractionContext(_context, _callback, null).ThrowOnFailure();
        }
        catch
        {
            _context?.Dispose();
            PInvoke.RegisterTouchpadCapableWindow(_window, false);
            throw;
        }
    }

    public static TouchpadPointerInput? TryCreate(nint hwnd, Func<Point, TextViewAnimationState?> hitTest)
    {
        var window = new HWND(hwnd);
        try
        {
            Marshal.PrelinkAll(typeof(OrdinalImports));
            return PInvoke.RegisterTouchpadCapableWindow(window, true) ? new TouchpadPointerInput(window, hitTest) : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        catch (Exception ex)
        {
            ExtensionDiagnostics.TraceException("TouchpadPointerInput.TryCreate", ex);
            return null;
        }
    }

    public bool ProcessPointer(int message, uint id)
    {
        var endsContact = message is (int)PInvoke.WM_POINTERUP or (int)PInvoke.WM_POINTERCAPTURECHANGED;
        if (message != PInvoke.WM_POINTERDOWN)
        {
            var tracked = endsContact ? _contacts.Remove(id) : _contacts.Contains(id);
            if (!tracked || !_ownsContacts)
            {
                return false;
            }
        }

        if (message == PInvoke.WM_POINTERCAPTURECHANGED || !PInvoke.GetPointerInfo(id, out var pointer))
        {
            if (endsContact)
            {
                StopGesture();
            }
            return message != PInvoke.WM_POINTERDOWN;
        }

        if (message == PInvoke.WM_POINTERDOWN)
        {
            if (pointer.pointerType != POINTER_INPUT_TYPE.PT_TOUCHPAD)
            {
                return false;
            }
            if (_contacts.Count == 0)
            {
                StopGesture();
                var target = _hitTest(pointer.ptPixelLocation);
                _ownsContacts = target is not null && ConfigureManipulation(target.CanZoom);
                _target = _ownsContacts ? target : null;
            }
            _contacts.Add(id);
        }

        if (_target is not null && pointer.frameId != _lastFrame && !ProcessFrame(id))
        {
            if (_lastFrame is null)
            {
                _ownsContacts = false;
            }
            StopGesture();
        }
        return _ownsContacts;
    }

    private bool ConfigureManipulation(bool canZoom)
    {
        var flags = INTERACTION_CONFIGURATION_FLAG_MANIPULATION | INTERACTION_CONFIGURATION_FLAG_MANIPULATION_TRANSLATION_INERTIA;
        if (SettingsCache.HorizontalScrollRate != 0)
        {
            flags |= INTERACTION_CONFIGURATION_FLAG_MANIPULATION_TRANSLATION_X;
        }
        if (SettingsCache.VerticalScrollRate != 0)
        {
            flags |= INTERACTION_CONFIGURATION_FLAG_MANIPULATION_TRANSLATION_Y;
        }
        if (canZoom)
        {
            flags |= INTERACTION_CONFIGURATION_FLAG_MANIPULATION_SCALING;
        }
        return PInvoke.SetInteractionConfigurationInteractionContext(_context, [new INTERACTION_CONTEXT_CONFIGURATION
        {
            interactionId = INTERACTION_ID.INTERACTION_ID_MANIPULATION,
            enable = flags,
        }]).Succeeded;
    }

    private bool ProcessFrame(uint id)
    {
        uint frames = 0, pointers = 0;
        if (!PInvoke.GetPointerFrameTouchpadInfoHistory(id, ref frames, ref pointers) || frames == 0 || pointers == 0)
        {
            return false;
        }

        var count = checked((int)(frames * pointers));
        if (count > _touches.Length)
        {
            _touches = new POINTER_TOUCH_INFO[count];
            _packets = new POINTER_TYPE_INFO[count];
        }
        fixed (POINTER_TOUCH_INFO* touches = _touches)
        {
            if (!PInvoke.GetPointerFrameTouchpadInfoHistory(id, &frames, &pointers, touches)
                || (ulong)frames * pointers > (uint)count)
            {
                return false;
            }
        }

        uint newFrames = 0;
        while (newFrames < frames && _touches[newFrames * pointers].pointerInfo.frameId != _lastFrame)
        {
            newFrames++;
        }
        if (newFrames == 0)
        {
            return true;
        }
        for (var i = 0; i < newFrames * pointers; i++)
        {
            _packets[i].type = POINTER_INPUT_TYPE.PT_TOUCHPAD;
            _packets[i].Anonymous.touchInfo = _touches[i];
        }
        fixed (POINTER_TYPE_INFO* packets = _packets)
        {
            if (OrdinalImports.ProcessPointerFramesInteractionContext2(_context, newFrames, pointers, packets).Failed)
            {
                return false;
            }
        }
        _lastFrame = _touches[0].pointerInfo.frameId;
        return true;
    }

    private void OnInteraction(void* data, INTERACTION_CONTEXT_OUTPUT* output)
    {
        try
        {
            if (_target is not { CanQueueAnimation: true } target)
            {
                return;
            }
            var flags = output->interactionFlags;
            ref var motion = ref output->arguments.manipulation;
            if ((flags & INTERACTION_FLAG_CANCEL) == 0)
            {
                _pinching |= Math.Abs(motion.cumulative.scale - 1) > 0.00001f;
                if (_pinching)
                {
                    target.PinchTouchpad(motion.delta.scale);
                }
                else if (motion.delta.translationX != 0 || motion.delta.translationY != 0)
                {
                    target.PanTouchpad(motion.delta.translationX, motion.delta.translationY);
                }
            }

            const INTERACTION_FLAGS inertiaMask = INTERACTION_FLAG_INERTIA | INTERACTION_FLAG_END | INTERACTION_FLAG_CANCEL;
            if (_pinching || (flags & inertiaMask) != INTERACTION_FLAG_INERTIA)
            {
                StopTrackingInertia();
            }
            else if (_inertiaPosition is null)
            {
                _inertiaPosition = target.ScrollPosition;
                CompositionTarget.Rendering += UpdateInertia;
            }
        }
        catch (Exception ex)
        {
            _target = null;
            StopTrackingInertia();
            ExtensionDiagnostics.TraceException("TouchpadPointerInput.OnInteraction", ex);
        }
    }

    public void RemoveView(TextViewAnimationState target)
    {
        if (_target == target)
        {
            StopGesture();
        }
    }

    private void StopGesture()
    {
        if (_reportedInertia)
        {
            _target?.CancelPendingScroll();
        }
        _target = null;
        StopTrackingInertia();
        if (_ownsContacts)
        {
            PInvoke.StopInteractionContext(_context);
        }
        _lastFrame = null;
        _pinching = false;
    }

    private void StopTrackingInertia()
    {
        if (_inertiaPosition is null)
        {
            return;
        }
        CompositionTarget.Rendering -= UpdateInertia;
        _inertiaPosition = null;
        if (_reportedInertia)
        {
            OrdinalImports.ReportWindowContentInertia(_window, false);
            _reportedInertia = false;
        }
    }

    public void StopInertia()
    {
        if (_inertiaPosition.HasValue)
        {
            StopGesture();
        }
    }

    private void UpdateInertia(object? sender, EventArgs args)
    {
        if (_inertiaPosition is not { } previous || _target is not { CanQueueAnimation: true } target)
        {
            return;
        }

        var position = target.ScrollPosition;
        if (position != previous)
        {
            _inertiaPosition = position;
            if (!_reportedInertia)
            {
                _reportedInertia = OrdinalImports.ReportWindowContentInertia(_window, true);
            }
        }
        else if (_reportedInertia && !target.HasPendingUpdates)
        {
            StopGesture();
            return;
        }

        if (PInvoke.ProcessInertiaInteractionContext(_context).Failed)
        {
            StopGesture();
        }
    }

    public void Dispose()
    {
        StopGesture();
        PInvoke.RegisterTouchpadCapableWindow(_window, false);
        _context.Dispose();
    }

    private static class OrdinalImports
    {
        [DllImport("ninput.dll", EntryPoint = "#2507", ExactSpelling = true)]
        public static extern HRESULT ProcessPointerFramesInteractionContext2(DestroyInteractionContextSafeHandle context, uint frames, uint pointers, POINTER_TYPE_INFO* packets);

        [DllImport("user32.dll", EntryPoint = "#2695", ExactSpelling = true)]
        public static extern BOOL ReportWindowContentInertia(HWND window, BOOL inertia);
    }
}
