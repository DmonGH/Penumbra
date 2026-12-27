namespace Umbra.Shell.Shell;

/// <summary>
/// Pairs a press on the Start button with its release, so a click on it while the Start menu is
/// open closes the menu rather than closing and reopening it.
/// </summary>
/// <remarks>
/// <para>
/// A press anywhere on the bar closes an open Start menu, the Start button included. The button
/// then acted on the release, by sending the menu's toggle: the menu it had just closed opened
/// again, 6 times in 6 measured. So the release has to know what its own press did.
/// </para>
/// <para>
/// Every press on the bar is reported, not only those on the button. A press that closed the menu
/// and slid off the button before the release is then forgotten by the next one, instead of
/// swallowing a later click.
/// </para>
/// </remarks>
internal sealed class StartPress
{
    private bool _closedTheMenu;

    /// <summary>A press on the bar.</summary>
    /// <param name="onStart">Whether it landed on the Start button.</param>
    /// <param name="closedTheMenu">Whether it closed an open Start menu.</param>
    public void Pressed(bool onStart, bool closedTheMenu) => _closedTheMenu = onStart && closedTheMenu;

    /// <summary>A release on the Start button.</summary>
    /// <returns>True when the click still has to be acted on: its press did not close the menu.</returns>
    public bool Released()
    {
        bool act = !_closedTheMenu;
        _closedTheMenu = false;
        return act;
    }
}
