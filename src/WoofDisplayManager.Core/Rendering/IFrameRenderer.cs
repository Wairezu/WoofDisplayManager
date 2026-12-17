using SkiaSharp;
using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Rendering;

public interface IFrameRenderer : IDisposable
{
    /// <summary>
    /// Renders the current frame directly into the caller's reusable 320x240 BGRA8888 SKCanvas.
    /// Returns true if the active content requires high-FPS animation (e.g., animated GIF or scrolling marquee text).
    /// </summary>
    bool RenderFrame(SKCanvas canvas, int logicalWidth, int logicalHeight, AppConfig config, DisplayMode effectiveMode, TimeSpan elapsed);
}
