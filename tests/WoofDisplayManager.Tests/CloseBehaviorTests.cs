using System.Text.Json;
using WoofDisplayManager.Core.Models;
using WoofDisplayManager.Core.Services;
using Xunit;

namespace WoofDisplayManager.Tests;

public sealed class CloseBehaviorTests
{
    [Fact]
    public void FreshInstall_DefaultsToAskEveryTime_AndStartWithWindowsDisabled()
    {
        var cfg = new AppConfig();
        Assert.Equal(CloseBehavior.AskEveryTime, cfg.General.CloseBehavior);
        Assert.False(cfg.General.StartWithWindows);
    }

    [Fact]
    public void LegacyMinimizeToTrayOnClose_MigratesIntoSingleCloseBehaviorEnum()
    {
        const string legacyMinimizeJson = """{"General":{"MinimizeToTrayOnClose":true}}""";
        var cfg1 = JsonSerializer.Deserialize<AppConfig>(legacyMinimizeJson)!;
        ConfigService.MigrateLegacyCloseBehavior(legacyMinimizeJson, cfg1);
        Assert.Equal(CloseBehavior.MinimizeToTray, cfg1.General.CloseBehavior);

        const string legacyExitJson = """{"General":{"MinimizeToTrayOnClose":false}}""";
        var cfg2 = JsonSerializer.Deserialize<AppConfig>(legacyExitJson)!;
        ConfigService.MigrateLegacyCloseBehavior(legacyExitJson, cfg2);
        Assert.Equal(CloseBehavior.ExitApplication, cfg2.General.CloseBehavior);

        // Explicit CloseBehavior takes precedence and is not overwritten by legacy boolean
        const string modernJson = """{"General":{"CloseBehavior":"AskEveryTime","MinimizeToTrayOnClose":true}}""";
        var cfg3 = JsonSerializer.Deserialize<AppConfig>(modernJson)!;
        ConfigService.MigrateLegacyCloseBehavior(modernJson, cfg3);
        Assert.Equal(CloseBehavior.AskEveryTime, cfg3.General.CloseBehavior);
    }

    [Fact]
    public void EvaluateConfiguredBehavior_RespectsAllThreeModes()
    {
        var ask = CloseDecisionHandler.EvaluateConfiguredBehavior(CloseBehavior.AskEveryTime);
        Assert.True(ask.ShowConfirmationDialog);
        Assert.False(ask.MinimizeToTray);
        Assert.False(ask.ExitApplication);

        var min = CloseDecisionHandler.EvaluateConfiguredBehavior(CloseBehavior.MinimizeToTray);
        Assert.False(min.ShowConfirmationDialog);
        Assert.True(min.MinimizeToTray);
        Assert.False(min.ExitApplication);

        var exit = CloseDecisionHandler.EvaluateConfiguredBehavior(CloseBehavior.ExitApplication);
        Assert.False(exit.ShowConfirmationDialog);
        Assert.False(exit.MinimizeToTray);
        Assert.True(exit.ExitApplication);
    }

    [Fact]
    public void DialogChoice_DontAskAgainChecked_WithExit_PersistsExitAndExits()
    {
        var result = CloseDecisionHandler.ResolveDialogChoice(CloseDialogChoice.Exit, dontAskAgain: true);
        Assert.True(result.ExitApplication);
        Assert.False(result.MinimizeToTray);
        Assert.Equal(CloseBehavior.ExitApplication, result.PersistedBehaviorUpdate);
    }

    [Fact]
    public void DialogChoice_DontAskAgainChecked_WithMinimize_PersistsMinimizeAndHides()
    {
        var result = CloseDecisionHandler.ResolveDialogChoice(CloseDialogChoice.MinimizeToTray, dontAskAgain: true);
        Assert.True(result.MinimizeToTray);
        Assert.False(result.ExitApplication);
        Assert.Equal(CloseBehavior.MinimizeToTray, result.PersistedBehaviorUpdate);
    }

    [Fact]
    public void DialogChoice_Cancel_NeverPersistsPreference_EvenWhenDontAskAgainChecked()
    {
        var result = CloseDecisionHandler.ResolveDialogChoice(CloseDialogChoice.Cancel, dontAskAgain: true);
        Assert.False(result.ExitApplication);
        Assert.False(result.MinimizeToTray);
        Assert.Null(result.PersistedBehaviorUpdate);
    }

    [Fact]
    public void DialogChoice_DontAskAgainUnchecked_DoesNotPersistPreference()
    {
        var minResult = CloseDecisionHandler.ResolveDialogChoice(CloseDialogChoice.MinimizeToTray, dontAskAgain: false);
        Assert.True(minResult.MinimizeToTray);
        Assert.Null(minResult.PersistedBehaviorUpdate);

        var exitResult = CloseDecisionHandler.ResolveDialogChoice(CloseDialogChoice.Exit, dontAskAgain: false);
        Assert.True(exitResult.ExitApplication);
        Assert.Null(exitResult.PersistedBehaviorUpdate);
    }

    [Theory]
    [InlineData(CloseBehavior.AskEveryTime)]
    [InlineData(CloseBehavior.MinimizeToTray)]
    [InlineData(CloseBehavior.ExitApplication)]
    public void ExplicitExitAndSessionEnding_AlwaysBypassConfirmationDialog(CloseBehavior configured)
    {
        var explicitExit = CloseDecisionHandler.EvaluateWindowCloseRequest(configured, isExplicitExit: true, isSessionEnding: false);
        Assert.False(explicitExit.ShowConfirmationDialog);
        Assert.False(explicitExit.MinimizeToTray);
        Assert.True(explicitExit.ExitApplication);
        Assert.Null(explicitExit.PersistedBehaviorUpdate);

        var sessionEnding = CloseDecisionHandler.EvaluateWindowCloseRequest(configured, isExplicitExit: false, isSessionEnding: true);
        Assert.False(sessionEnding.ShowConfirmationDialog);
        Assert.False(sessionEnding.MinimizeToTray);
        Assert.True(sessionEnding.ExitApplication);
        Assert.Null(sessionEnding.PersistedBehaviorUpdate);
    }

    [Fact]
    public void CloseBehavior_PersistsAcrossConfigServiceSaveAndReload()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"woof_close_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "config.json");

        try
        {
            var svc1 = new ConfigService(cfgPath);
            Assert.Equal(CloseBehavior.AskEveryTime, svc1.Current.General.CloseBehavior);

            svc1.Update(c => c.General.CloseBehavior = CloseBehavior.MinimizeToTray);

            var svc2 = new ConfigService(cfgPath);
            Assert.Equal(CloseBehavior.MinimizeToTray, svc2.Current.General.CloseBehavior);

            svc2.Update(c => c.General.CloseBehavior = CloseBehavior.ExitApplication);

            var svc3 = new ConfigService(cfgPath);
            Assert.Equal(CloseBehavior.ExitApplication, svc3.Current.General.CloseBehavior);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
