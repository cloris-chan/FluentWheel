using Microsoft.VisualStudio.Text.Editor;

namespace Cloris.FluentWheel;

internal sealed class ZoomAnimation : AnimationBase
{
    private static readonly int[] _fixedZoomLevels = [20, 25, 35, 50, 75, 100, 125, 150, 175, 200, 250, 300, 350, 400];

    protected override double Duration => SettingsCache.ZoomDuration;

    public void Pinch(double currentZoomLevel, double scaleRatio)
    {
        var start = HasPendingUpdate && !IsAnimating ? _targetValue : currentZoomLevel;
        SetImmediateValue(currentZoomLevel, ClampZoomLevel(start * scaleRatio));
    }

    public void Zoom(double currentZoomLevel, double scale, bool useFixedZoomLevels)
    {
        if (scale == 0)
        {
            return;
        }

        double startValue, targetValue;

        if (HasPendingUpdate)
        {
            var previousTargetValue = _targetValue;
            startValue = SampleValue();
            targetValue = Math.Sign(previousTargetValue - startValue) == Math.Sign(scale)
                ? GetTargetZoomLevel(previousTargetValue, scale, useFixedZoomLevels)
                : GetTargetZoomLevel(startValue, scale, useFixedZoomLevels);
        }
        else
        {
            Reset(currentZoomLevel);
            startValue = currentZoomLevel;
            targetValue = GetTargetZoomLevel(startValue, scale, useFixedZoomLevels);
        }

        BeginAnimation(startValue, targetValue);
    }

    protected override double ToAnimationValue(double value) => Math.Log(value);

    protected override double FromAnimationValue(double value) => Math.Round(Math.Exp(value), 5);

    private static double GetTargetZoomLevel(double baseZoomLevel, double scale, bool useFixedZoomLevels)
    {
        if (useFixedZoomLevels)
        {
            return scale > 0 ? _fixedZoomLevels.First(x => x > baseZoomLevel || x == 400) : _fixedZoomLevels.Last(x => x < baseZoomLevel || x == 20);
        }
        else
        {
            return ClampZoomLevel(Math.Round(baseZoomLevel + (baseZoomLevel * scale)));
        }
    }

    private static double ClampZoomLevel(double level) => Math.Max(ZoomConstants.MinZoom, Math.Min(ZoomConstants.MaxZoom, level));
}
