using WoofDisplayManager.Core.Models;

namespace WoofDisplayManager.Core.Services;

public enum CloseDialogChoice
{
    Cancel = 0,
    MinimizeToTray = 1,
    Exit = 2
}

public readonly record struct CloseActionResult(
    bool ShowConfirmationDialog,
    bool MinimizeToTray,
    bool ExitApplication,
    CloseBehavior? PersistedBehaviorUpdate);

/// <summary>
/// Pure, testable decision logic for MainWindow close (X) behavior and the
/// custom close confirmation dialog ("Non chiedere più").
/// </summary>
public static class CloseDecisionHandler
{
    /// <summary>
    /// Evaluates a MainWindow closing event, guaranteeing that explicit app exit
    /// (Settings "esci", Tray "Esci") and Windows SessionEnding always bypass the close dialog.
    /// </summary>
    public static CloseActionResult EvaluateWindowCloseRequest(
        CloseBehavior behavior,
        bool isExplicitExit,
        bool isSessionEnding = false)
    {
        if (isExplicitExit || isSessionEnding)
        {
            return new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: false,
                ExitApplication: true,
                PersistedBehaviorUpdate: null);
        }

        return EvaluateConfiguredBehavior(behavior);
    }

    public static CloseActionResult EvaluateConfiguredBehavior(CloseBehavior behavior)
    {
        return behavior switch
        {
            CloseBehavior.MinimizeToTray => new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: true,
                ExitApplication: false,
                PersistedBehaviorUpdate: null),

            CloseBehavior.ExitApplication => new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: false,
                ExitApplication: true,
                PersistedBehaviorUpdate: null),

            _ => new CloseActionResult(
                ShowConfirmationDialog: true,
                MinimizeToTray: false,
                ExitApplication: false,
                PersistedBehaviorUpdate: null)
        };
    }

    public static CloseActionResult ResolveDialogChoice(CloseDialogChoice choice, bool dontAskAgain)
    {
        return choice switch
        {
            CloseDialogChoice.Exit => new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: false,
                ExitApplication: true,
                PersistedBehaviorUpdate: dontAskAgain ? CloseBehavior.ExitApplication : null),

            CloseDialogChoice.MinimizeToTray => new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: true,
                ExitApplication: false,
                PersistedBehaviorUpdate: dontAskAgain ? CloseBehavior.MinimizeToTray : null),

            // Cancel NEVER persists a preference, even if "Non chiedere più" was checked.
            _ => new CloseActionResult(
                ShowConfirmationDialog: false,
                MinimizeToTray: false,
                ExitApplication: false,
                PersistedBehaviorUpdate: null)
        };
    }
}
