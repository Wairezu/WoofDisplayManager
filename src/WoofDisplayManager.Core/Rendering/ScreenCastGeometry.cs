using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

public readonly record struct ScreenCastFitResult(SKRect SourceRect, SKRect DestRect);

public readonly record struct ScreenRegionRect(int X, int Y, int Width, int Height);

/// <summary>
/// Pure geometry helpers for Screen Cast scaling (Letterbox / Crop / Stretch)
/// and interactive region selection with optional 4:3 aspect-ratio locking.
/// </summary>
public static class ScreenCastGeometry
{
    public const double Aspect4By3 = 4.0 / 3.0;

    /// <summary>
    /// Computes exact source and destination rectangles for drawing a captured frame
    /// of size (<paramref name="srcWidth"/> x <paramref name="srcHeight"/>) onto the
    /// target LCD canvas (<paramref name="dstWidth"/> x <paramref name="dstHeight"/>).
    /// </summary>
    public static ScreenCastFitResult ComputeFitRects(
        int srcWidth,
        int srcHeight,
        int dstWidth,
        int dstHeight,
        ScreenCastFitMode fitMode)
    {
        if (srcWidth <= 0 || srcHeight <= 0 || dstWidth <= 0 || dstHeight <= 0)
            return new ScreenCastFitResult(SKRect.Empty, SKRect.Empty);

        var fullSrc = new SKRect(0, 0, srcWidth, srcHeight);
        var fullDst = new SKRect(0, 0, dstWidth, dstHeight);

        if (fitMode == ScreenCastFitMode.Stretch)
            return new ScreenCastFitResult(fullSrc, fullDst);

        float srcAspect = (float)srcWidth / srcHeight;
        float dstAspect = (float)dstWidth / dstHeight;

        if (fitMode == ScreenCastFitMode.Letterbox)
        {
            if (MathF.Abs(srcAspect - dstAspect) < 0.0001f)
                return new ScreenCastFitResult(fullSrc, fullDst);

            if (srcAspect > dstAspect)
            {
                // Wider source -> horizontal black bars top & bottom
                float fittedH = dstWidth / srcAspect;
                float top = (dstHeight - fittedH) * 0.5f;
                return new ScreenCastFitResult(fullSrc, new SKRect(0, top, dstWidth, top + fittedH));
            }
            else
            {
                // Taller source -> vertical black bars left & right
                float fittedW = dstHeight * srcAspect;
                float left = (dstWidth - fittedW) * 0.5f;
                return new ScreenCastFitResult(fullSrc, new SKRect(left, 0, left + fittedW, dstHeight));
            }
        }

        // Default: ScreenCastFitMode.Crop (fill entire 320x240 without distortion)
        if (MathF.Abs(srcAspect - dstAspect) < 0.0001f)
            return new ScreenCastFitResult(fullSrc, fullDst);

        if (srcAspect > dstAspect)
        {
            // Wider source -> crop left & right evenly
            float cropW = srcHeight * dstAspect;
            float left = (srcWidth - cropW) * 0.5f;
            return new ScreenCastFitResult(new SKRect(left, 0, left + cropW, srcHeight), fullDst);
        }
        else
        {
            // Taller source -> crop top & bottom evenly
            float cropH = srcWidth / dstAspect;
            float top = (srcHeight - cropH) * 0.5f;
            return new ScreenCastFitResult(new SKRect(0, top, srcWidth, top + cropH), fullDst);
        }
    }

    /// <summary>
    /// Computes an interactive snipping rectangle from drag anchor to current cursor position,
    /// optionally enforcing an exact 4:3 aspect ratio (matching 320x240 LCD) and clamping to virtual screen bounds.
    /// </summary>
    public static ScreenRegionRect ComputeSelectionRegion(
        double anchorX,
        double anchorY,
        double currentX,
        double currentY,
        bool lockAspect4By3,
        double boundsLeft,
        double boundsTop,
        double boundsWidth,
        double boundsHeight)
    {
        double boundsRight = boundsLeft + Math.Max(0, boundsWidth);
        double boundsBottom = boundsTop + Math.Max(0, boundsHeight);

        double clampedCurX = Math.Clamp(currentX, boundsLeft, boundsRight);
        double clampedCurY = Math.Clamp(currentY, boundsTop, boundsBottom);
        double clampedAnchorX = Math.Clamp(anchorX, boundsLeft, boundsRight);
        double clampedAnchorY = Math.Clamp(anchorY, boundsTop, boundsBottom);

        double dx = clampedCurX - clampedAnchorX;
        double dy = clampedCurY - clampedAnchorY;
        double signX = dx < 0 ? -1.0 : 1.0;
        double signY = dy < 0 ? -1.0 : 1.0;

        double w = Math.Abs(dx);
        double h = Math.Abs(dy);

        if (lockAspect4By3)
        {
            // Derive the 4:3 rectangle from the dominant axis, then clamp so neither edge escapes screen bounds
            if (w >= h * Aspect4By3)
            {
                h = w / Aspect4By3;
            }
            else
            {
                w = h * Aspect4By3;
            }

            double maxAvailW = signX > 0 ? (boundsRight - clampedAnchorX) : (clampedAnchorX - boundsLeft);
            double maxAvailH = signY > 0 ? (boundsBottom - clampedAnchorY) : (clampedAnchorY - boundsTop);

            if (w > maxAvailW)
            {
                w = maxAvailW;
                h = w / Aspect4By3;
            }
            if (h > maxAvailH)
            {
                h = maxAvailH;
                w = h * Aspect4By3;
            }
        }

        double left = signX > 0 ? clampedAnchorX : clampedAnchorX - w;
        double top = signY > 0 ? clampedAnchorY : clampedAnchorY - h;

        int rx = (int)Math.Round(left);
        int ry = (int)Math.Round(top);
        int rw = Math.Max(0, (int)Math.Round(w));
        int rh = Math.Max(0, (int)Math.Round(h));

        if (lockAspect4By3 && rw > 0 && rh > 0)
        {
            // Snap integer height cleanly to exact 4:3 ratio
            rh = Math.Max(1, (int)Math.Round(rw / Aspect4By3));
            if (ry + rh > boundsBottom)
            {
                rh = Math.Max(0, (int)Math.Floor(boundsBottom - ry));
                rw = Math.Max(0, (int)Math.Round(rh * Aspect4By3));
            }
        }

        return new ScreenRegionRect(rx, ry, rw, rh);
    }
}
