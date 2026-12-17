using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class ConfigServiceTests
{
    [Fact]
    public void ConfigService_CreatesPersistsAndReloadsConfig()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "WoofDisplayManagerTests_" + Guid.NewGuid().ToString("N"));
        var configPath = Path.Combine(tempDir, "config.json");

        try
        {
            var svc = new ConfigService(configPath);
            Assert.True(File.Exists(configPath));
            Assert.Equal(100, svc.Current.Display.BrightnessPercent);

            svc.Update(cfg =>
            {
                cfg.Display.BrightnessPercent = 75;
                cfg.Display.Rotation = DisplayRotation.Rotate90;
                cfg.Display.InvertRgb565ByteOrder = true;
                cfg.Weather.CityName = "Milano";
            });

            var reloaded = new ConfigService(configPath);
            Assert.Equal(75, reloaded.Current.Display.BrightnessPercent);
            Assert.Equal(DisplayRotation.Rotate90, reloaded.Current.Display.Rotation);
            Assert.True(reloaded.Current.Display.InvertRgb565ByteOrder);
            Assert.Equal("Milano", reloaded.Current.Weather.CityName);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
